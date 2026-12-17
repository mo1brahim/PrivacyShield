using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PrivacyShield.Core.Models;
using PrivacyShield.Core.Services;
using Xunit;

namespace PrivacyShield.Tests;

public sealed class PrivacyControllerTests : IDisposable
{
    private const string ConsentBase = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    private readonly string _tempDir;
    private readonly string _statePath;

    public PrivacyControllerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "PrivacyShieldCtrlTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _statePath = Path.Combine(_tempDir, "state.json");
    }

    [Fact]
    public async Task SetMicrophone_CapturesAndRestoresExactOriginalValuesAndDeletesAbsentKeys()
    {
        var registry = new FakeRegistryService();
        // Seed HKLM as "Prompt" (non-standard), leave HKCU absent!
        registry.Seed(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\microphone", "Value", "Prompt", RegistryValueType.String);

        var controller = new PrivacyController(registry, new FakeProcessRunner(), new JsonStateStore(_statePath));
        var state = new ShieldState();

        OperationResult blockResult = await controller.SetMicrophoneAsync(state, block: true);
        Assert.True(blockResult.Success);
        Assert.True(state.MicBlocked);

        Assert.True(registry.TryGetRaw(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\microphone", "Value", out object? hklmVal, out _));
        Assert.Equal("Deny", hklmVal);
        Assert.True(registry.TryGetRaw(RegistryHiveKind.CurrentUser, $@"{ConsentBase}\microphone", "Value", out object? hkcuVal, out _));
        Assert.Equal("Deny", hkcuVal);

        // Now restore
        OperationResult restoreResult = await controller.SetMicrophoneAsync(state, block: false);
        Assert.True(restoreResult.Success);
        Assert.False(state.MicBlocked);

        // HKLM must be restored to "Prompt", HKCU must be deleted because it originally did not exist!
        Assert.True(registry.TryGetRaw(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\microphone", "Value", out object? restoredHklm, out _));
        Assert.Equal("Prompt", restoredHklm);
        Assert.False(registry.TryGetRaw(RegistryHiveKind.CurrentUser, $@"{ConsentBase}\microphone", "Value", out _, out _));
        Assert.Empty(state.OriginalRegistryValues);
    }

    [Fact]
    public async Task SetTracking_DoesNotOverwriteManualUserChangeDuringRestore()
    {
        var registry = new FakeRegistryService();
        registry.Seed(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 1, RegistryValueType.DWord);
        registry.Seed(RegistryHiveKind.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 3, RegistryValueType.DWord);

        var controller = new PrivacyController(registry, new FakeProcessRunner(), new JsonStateStore(_statePath));
        var state = new ShieldState();

        await controller.SetTrackingAsync(state, block: true);

        // User manually changes AllowTelemetry to 2 outside PrivacyShield
        registry.SetValue(RegistryHiveKind.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 2, RegistryValueType.DWord);

        OperationResult restoreResult = await controller.SetTrackingAsync(state, block: false);

        Assert.True(restoreResult.Success);
        Assert.Contains(restoreResult.Warnings, w => w.Contains("modified outside PrivacyShield"));

        // Manual value 2 must be preserved!
        Assert.True(registry.TryGetRaw(RegistryHiveKind.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", out object? telemetry, out _));
        Assert.Equal(2, telemetry);

        // AdvertisingInfo was untouched externally, so it restores to 1
        Assert.True(registry.TryGetRaw(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", out object? adId, out _));
        Assert.Equal(1, adId);
    }

    [Fact]
    public async Task SetMicrophone_BackupReadFailure_DoesNotModifyUnbackedRegistryValue()
    {
        var registry = new FakeRegistryService();
        string machineKey = FakeRegistryService.KeyOf(
            RegistryHiveKind.LocalMachine,
            $@"{ConsentBase}\\microphone",
            "Value");
        registry.Seed(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\\microphone", "Value", "Prompt", RegistryValueType.String);
        registry.FailOnReadKeys.Add(machineKey);

        var controller = new PrivacyController(registry, new FakeProcessRunner(), new JsonStateStore(_statePath));
        var state = new ShieldState();

        OperationResult result = await controller.SetMicrophoneAsync(state, block: true);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, error => error.Contains("Could not back up original value"));
        Assert.False(state.MicBlocked);
        Assert.True(registry.TryGetRaw(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\\microphone", "Value", out object? value, out _));
        Assert.Equal("Prompt", value);
    }

    [Fact]
    public async Task SetMicrophone_RegistryWriteFailure_ReportsErrorAndKeepsUnblockedState()
    {
        var registry = new FakeRegistryService();
        registry.FailOnSetKeys.Add(FakeRegistryService.KeyOf(RegistryHiveKind.CurrentUser, $@"{ConsentBase}\microphone", "Value"));

        var controller = new PrivacyController(registry, new FakeProcessRunner(), new JsonStateStore(_statePath));
        var state = new ShieldState();

        OperationResult result = await controller.SetMicrophoneAsync(state, block: true);

        Assert.False(result.Success);
        Assert.NotEmpty(result.Errors);
        Assert.False(state.MicBlocked);
    }

    [Fact]
    public async Task SetCamera_MultipleDevices_PartialDisableAndPartialRestoreHandledSafely()
    {
        var registry = new FakeRegistryService();
        var processRunner = new FakeProcessRunner
        {
            Handler = (_, _, args) =>
            {
                if (args.Length >= 1 && args[0] == "/enum-devices")
                {
                    return new CommandResult(0, """
                        Instance ID: CAM_1
                        Device Description: Front Camera
                        Status: Started

                        Instance ID: CAM_2
                        Device Description: External Webcam
                        Status: Started
                        """, string.Empty);
                }

                if (args.Length >= 2 && args[0] == "/disable-device" && args[1] == "CAM_2")
                {
                    return new CommandResult(5, string.Empty, "Access denied");
                }

                if (args.Length >= 2 && args[0] == "/enable-device" && args[1] == "CAM_1")
                {
                    return new CommandResult(0, string.Empty, string.Empty);
                }

                return new CommandResult(0, string.Empty, string.Empty);
            }
        };

        var controller = new PrivacyController(registry, processRunner, new JsonStateStore(_statePath));
        var state = new ShieldState();

        // CAM_1 disables, CAM_2 fails -> CAM_1 must still be saved in DisabledCameraInstanceIds
        OperationResult disableResult = await controller.SetCameraAsync(state, block: true);
        Assert.False(disableResult.Success);
        Assert.False(state.CameraBlocked);
        Assert.Single(state.DisabledCameraInstanceIds);
        Assert.Equal("CAM_1", state.DisabledCameraInstanceIds[0]);

        // Restore should re-enable CAM_1 and clear DisabledCameraInstanceIds
        OperationResult restoreResult = await controller.SetCameraAsync(state, block: false);
        Assert.True(restoreResult.Success);
        Assert.Empty(state.DisabledCameraInstanceIds);
    }

    [Fact]
    public async Task ConcurrentOperations_AreSerializedWithoutCorruption()
    {
        var registry = new FakeRegistryService();
        var controller = new PrivacyController(registry, new FakeProcessRunner(), new JsonStateStore(_statePath));
        var state = new ShieldState();

        Task<OperationResult> t1 = controller.SetMicrophoneAsync(state, block: true);
        Task<OperationResult> t2 = controller.SetTrackingAsync(state, block: true);

        OperationResult[] results = await Task.WhenAll(t1, t2);

        Assert.All(results, r => Assert.True(r.Success));
        Assert.True(state.MicBlocked);
        Assert.True(state.TrackingBlocked);
    }

    [Fact]
    public void ReadSystemSnapshot_HandlesCameraEnumerationFailureGracefully()
    {
        var registry = new FakeRegistryService { IsAdmin = false };
        var processRunner = new FakeProcessRunner
        {
            Handler = (_, _, _) => new CommandResult(1, string.Empty, "pnputil unavailable")
        };

        var controller = new PrivacyController(registry, processRunner, new JsonStateStore(_statePath));
        SystemPrivacySnapshot snapshot = controller.ReadSystemSnapshot(new ShieldState());

        Assert.False(snapshot.IsAdministrator);
        Assert.Equal(9, snapshot.Settings.Count);
        Assert.NotNull(snapshot.CameraEnumerationError);
        Assert.Empty(snapshot.ConnectedCameras);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }
}
