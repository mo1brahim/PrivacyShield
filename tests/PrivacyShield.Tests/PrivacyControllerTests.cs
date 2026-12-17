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
            $@"{ConsentBase}\microphone",
            "Value");
        registry.Seed(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\microphone", "Value", "Prompt", RegistryValueType.String);
        registry.FailOnReadKeys.Add(machineKey);

        var controller = new PrivacyController(registry, new FakeProcessRunner(), new JsonStateStore(_statePath));
        var state = new ShieldState();

        OperationResult result = await controller.SetMicrophoneAsync(state, block: true);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, error => error.Contains("Could not back up original value"));
        Assert.False(state.MicBlocked);
        Assert.True(registry.TryGetRaw(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\microphone", "Value", out object? value, out _));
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
    public async Task SetCamera_UsbIdAndEnableExitCode50_PreservesIdMetadataAndSupportsRetryWithoutOverwritingAppAccess()
    {
        const string usbId = @"USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000";
        var registry = new FakeRegistryService();
        registry.Seed(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\webcam", "Value", "Prompt", RegistryValueType.String);

        string deviceStatus = "Started";
        bool failEnableWith50 = true;

        var processRunner = new FakeProcessRunner
        {
            Handler = (_, _, args) =>
            {
                if (args.Length >= 3 && args[0] == "/enum-devices" && args[1] == "/class")
                {
                    return new CommandResult(0, $"""
                        Microsoft PnP Utility

                        Instance ID:                {usbId}
                        Device Description:         Integrated Webcam
                        Class Name:                 Camera
                        Status:                     {deviceStatus}
                        """, string.Empty);
                }

                if (args.Length >= 3 && args[0] == "/enum-devices" && args[1] == "/instanceid" && args[2] == usbId)
                {
                    return new CommandResult(0, $"""
                        Microsoft PnP Utility

                        Instance ID:                {usbId}
                        Device Description:         Integrated Webcam
                        Status:                     {deviceStatus}
                        """, string.Empty);
                }

                if (args.Length >= 2 && args[0] == "/disable-device" && args[1] == usbId)
                {
                    deviceStatus = "Disabled";
                    return new CommandResult(0, "Microsoft PnP Utility\r\nDisabling device...", string.Empty);
                }

                if (args.Length >= 2 && args[0] == "/enable-device" && args[1] == usbId)
                {
                    if (failEnableWith50)
                    {
                        return new CommandResult(
                            50,
                            """
                            Microsoft PnP Utility

                            Failed to enable device:  USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000
                            This command is not supported on this OS product.
                            """,
                            string.Empty);
                    }

                    deviceStatus = "Started";
                    return new CommandResult(0, "Microsoft PnP Utility\r\nDevice enabled.", string.Empty);
                }

                return new CommandResult(0, string.Empty, string.Empty);
            }
        };

        var store = new JsonStateStore(_statePath);
        var controller = new PrivacyController(registry, processRunner, store);
        var state = new ShieldState();

        // 1. Block camera
        OperationResult disableResult = await controller.SetCameraAsync(state, block: true);
        Assert.True(disableResult.Success);
        Assert.True(state.CameraAppAccessBlocked);
        Assert.Single(state.DisabledCameraInstanceIds);
        Assert.Equal(usbId, state.DisabledCameraInstanceIds[0]);

        // 2. Restore camera -> registry restores, pnputil returns Exit code 50
        OperationResult restoreFailResult = await controller.SetCameraAsync(state, block: false);
        Assert.False(restoreFailResult.Success);
        Assert.False(state.CameraAppAccessBlocked);
        Assert.True(state.HasPendingCameraDevices);
        Assert.True(state.IsAnyActive);
        Assert.False(state.IsFullShield);

        // App permission restored cleanly to "Prompt" and HKCU deleted
        Assert.True(registry.TryGetRaw(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\webcam", "Value", out object? restoredCamHklm, out _));
        Assert.Equal("Prompt", restoredCamHklm);
        Assert.False(registry.TryGetRaw(RegistryHiveKind.CurrentUser, $@"{ConsentBase}\webcam", "Value", out _, out _));

        // Error message includes friendly name, exact ID, Exit code 50, and Windows text (not truncated at "Microsoft PnP Utility")
        Assert.Contains(restoreFailResult.Errors, e =>
            e.Contains("Integrated Webcam") &&
            e.Contains(usbId) &&
            e.Contains("Exit code: 50") &&
            e.Contains("This command is not supported on this OS product."));
        Assert.False(string.IsNullOrWhiteSpace(restoreFailResult.NextStep));

        // Reload state from disk to verify persistence across restart
        ShieldState reloaded = store.Load().State;
        Assert.False(reloaded.CameraAppAccessBlocked);
        Assert.Single(reloaded.DisabledCameraInstanceIds);
        Assert.Equal(usbId, reloaded.DisabledCameraInstanceIds[0]);
        Assert.Single(reloaded.DisabledCameraDevices);
        Assert.Equal("Integrated Webcam", reloaded.DisabledCameraDevices[0].FriendlyName);
        Assert.Equal(50, reloaded.DisabledCameraDevices[0].LastRestoreExitCode);

        // Simulate user changing Windows webcam setting manually before retry
        registry.SetValue(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\webcam", "Value", "Allow", RegistryValueType.String);

        // 3. Retry restore when pnputil succeeds
        failEnableWith50 = false;
        OperationResult retryResult = await controller.SetCameraAsync(reloaded, block: false);
        Assert.True(retryResult.Success);
        Assert.Equal("Retry Restore Camera", retryResult.ActionName);
        Assert.Empty(retryResult.Warnings);
        Assert.Empty(reloaded.DisabledCameraInstanceIds);
        Assert.Empty(reloaded.DisabledCameraDevices);
        Assert.False(reloaded.IsAnyActive);

        // User's manual change ("Allow") was NOT overwritten on retry
        Assert.True(registry.TryGetRaw(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\webcam", "Value", out object? afterRetryVal, out _));
        Assert.Equal("Allow", afterRetryVal);
    }

    [Fact]
    public async Task SetCamera_EnableReturnsZeroButDeviceRemainsDisabled_FailsAndPreservesId()
    {
        const string usbId = @"USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000";
        var registry = new FakeRegistryService();
        var processRunner = new FakeProcessRunner
        {
            Handler = (_, _, args) =>
            {
                if (args[0] == "/enum-devices")
                {
                    return new CommandResult(0, $"""
                        Instance ID: {usbId}
                        Device Description: Integrated Webcam
                        Status: Disabled
                        """, string.Empty);
                }

                return new CommandResult(0, "Microsoft PnP Utility", string.Empty);
            }
        };

        var controller = new PrivacyController(registry, processRunner, new JsonStateStore(_statePath));
        var state = new ShieldState
        {
            CameraAppAccessBlocked = false,
            DisabledCameraInstanceIds = { usbId },
            DisabledCameraDevices =
            {
                new ManagedCameraDeviceRecord { InstanceId = usbId, FriendlyName = "Integrated Webcam" }
            }
        };

        OperationResult result = await controller.SetCameraAsync(state, block: false);

        Assert.False(result.Success);
        Assert.Single(state.DisabledCameraInstanceIds);
        Assert.Contains(result.Errors, e => e.Contains("Integrated Webcam") && e.Contains("still reports the device status as Disabled"));
    }

    [Fact]
    public async Task SetCamera_AlreadyStartedExternally_ClearsPendingWithoutCallingEnable()
    {
        const string usbId = @"USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000";
        var registry = new FakeRegistryService();
        var processRunner = new FakeProcessRunner
        {
            Handler = (_, _, args) =>
            {
                if (args[0] == "/enum-devices")
                {
                    return new CommandResult(0, $"""
                        Instance ID: {usbId}
                        Device Description: Integrated Webcam
                        Status: Started
                        """, string.Empty);
                }

                throw new InvalidOperationException("Should not call /enable-device when already Started.");
            }
        };

        var controller = new PrivacyController(registry, processRunner, new JsonStateStore(_statePath));
        var state = new ShieldState
        {
            CameraAppAccessBlocked = false,
            DisabledCameraInstanceIds = { usbId },
            DisabledCameraDevices =
            {
                new ManagedCameraDeviceRecord { InstanceId = usbId, FriendlyName = "Integrated Webcam" }
            }
        };

        OperationResult result = await controller.SetCameraAsync(state, block: false);

        Assert.True(result.Success);
        Assert.Empty(state.DisabledCameraInstanceIds);
        Assert.Contains(result.Warnings, w => w.Contains("already enabled (Started)"));
        Assert.DoesNotContain(processRunner.Invocations, inv => inv.Args.Contains("/enable-device"));
    }

    [Fact]
    public async Task SetCamera_DisconnectedDevice_PreservesIdAndCanBeDismissedExplicitly()
    {
        const string usbId = @"USB\VID_046D&PID_082D&MI_00\6&12345&0&0000";
        var registry = new FakeRegistryService();
        var processRunner = new FakeProcessRunner
        {
            Handler = (_, _, args) =>
            {
                if (args[0] == "/enum-devices")
                {
                    return new CommandResult(0, $"""
                        Instance ID: {usbId}
                        Device Description: USB Webcam
                        Status: Disconnected
                        """, string.Empty);
                }

                return new CommandResult(50, string.Empty, string.Empty);
            }
        };

        var controller = new PrivacyController(registry, processRunner, new JsonStateStore(_statePath));
        var state = new ShieldState
        {
            CameraAppAccessBlocked = false,
            DisabledCameraInstanceIds = { usbId },
            DisabledCameraDevices =
            {
                new ManagedCameraDeviceRecord { InstanceId = usbId, FriendlyName = "USB Webcam" }
            }
        };

        OperationResult restoreResult = await controller.SetCameraAsync(state, block: false);
        Assert.False(restoreResult.Success);
        Assert.Single(state.DisabledCameraInstanceIds);
        Assert.Contains(restoreResult.Errors, e => e.Contains("USB Webcam") && e.Contains("Disconnected"));

        SystemPrivacySnapshot snapshot = controller.ReadSystemSnapshot(state);
        Assert.Single(snapshot.ConnectedCameras);
        Assert.True(snapshot.ConnectedCameras[0].IsDisconnected);
        Assert.True(snapshot.ConnectedCameras[0].IsManagedDisabled);

        OperationResult dismissResult = await controller.DismissPendingCameraDeviceAsync(state, usbId);
        Assert.True(dismissResult.Success);
        Assert.Empty(state.DisabledCameraInstanceIds);
        Assert.Empty(state.DisabledCameraDevices);
    }

    [Fact]
    public async Task SetCamera_StaleMissingDevice_ClearsPendingWithWarning()
    {
        const string usbId = @"USB\VID_046D&PID_082D&MI_00\6&12345&0&0000";
        var registry = new FakeRegistryService();
        var processRunner = new FakeProcessRunner
        {
            Handler = (_, _, args) =>
            {
                if (args[0] == "/enum-devices")
                {
                    return new CommandResult(0, "Microsoft PnP Utility\r\n\r\nNo devices were found on the system.", string.Empty);
                }

                throw new InvalidOperationException("Should not call /enable-device for missing device.");
            }
        };

        var controller = new PrivacyController(registry, processRunner, new JsonStateStore(_statePath));
        var state = new ShieldState
        {
            CameraAppAccessBlocked = false,
            DisabledCameraInstanceIds = { usbId },
            DisabledCameraDevices =
            {
                new ManagedCameraDeviceRecord { InstanceId = usbId, FriendlyName = "Old Webcam" }
            }
        };

        OperationResult result = await controller.SetCameraAsync(state, block: false);

        Assert.True(result.Success);
        Assert.Empty(state.DisabledCameraInstanceIds);
        Assert.Contains(result.Warnings, w => w.Contains("Old Webcam") && w.Contains("no longer present"));
    }

    [Fact]
    public async Task SetCamera_ExternallyDisabledBeforeBlock_IsSkippedAndNotManaged()
    {
        const string usbId = @"USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000";
        var registry = new FakeRegistryService();
        var processRunner = new FakeProcessRunner
        {
            Handler = (_, _, args) =>
            {
                if (args[0] == "/enum-devices")
                {
                    return new CommandResult(0, $"""
                        Instance ID: {usbId}
                        Device Description: Integrated Webcam
                        Status: Disabled
                        """, string.Empty);
                }

                throw new InvalidOperationException("Should not disable an externally disabled device.");
            }
        };

        var controller = new PrivacyController(registry, processRunner, new JsonStateStore(_statePath));
        var state = new ShieldState();

        OperationResult result = await controller.SetCameraAsync(state, block: true);

        Assert.True(result.Success);
        Assert.True(state.CameraAppAccessBlocked);
        Assert.Empty(state.DisabledCameraInstanceIds);
        Assert.Contains(result.Warnings, w => w.Contains("already disabled in Windows outside PrivacyShield"));
    }

    [Fact]
    public async Task StateSaveFailure_BeforeApplyingChanges_DoesNotModifyAnyWindowsRegistrySetting()
    {
        var registry = new FakeRegistryService();
        registry.Seed(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\microphone", "Value", "Allow", RegistryValueType.String);
        registry.Seed(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\webcam", "Value", "Prompt", RegistryValueType.String);
        registry.Seed(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 1, RegistryValueType.DWord);

        var store = new ConfigurableStateStore(new JsonStateStore(_statePath)) { FailOnSave = true };
        var controller = new PrivacyController(registry, new FakeProcessRunner(), store);
        var state = new ShieldState();

        OperationResult result = await controller.SetAllAsync(state, block: true);

        Assert.False(result.Success);
        Assert.False(state.IsAnyActive);
        Assert.Empty(state.OriginalRegistryValues);

        Assert.True(registry.TryGetRaw(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\microphone", "Value", out object? micVal, out _));
        Assert.Equal("Allow", micVal);
        Assert.True(registry.TryGetRaw(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\webcam", "Value", out object? camVal, out _));
        Assert.Equal("Prompt", camVal);
        Assert.True(registry.TryGetRaw(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", out object? adVal, out _));
        Assert.Equal(1, adVal);
    }

    [Fact]
    public async Task SetAll_PartialRestoreWithCameraExitCode50_UpdatesSucceededCategoriesAndPreservesCameraPending()
    {
        const string usbId = @"USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000";
        var registry = new FakeRegistryService();
        registry.Seed(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\microphone", "Value", "Allow", RegistryValueType.String);
        registry.Seed(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\webcam", "Value", "Allow", RegistryValueType.String);
        registry.Seed(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 1, RegistryValueType.DWord);

        string camStatus = "Started";
        var processRunner = new FakeProcessRunner
        {
            Handler = (_, _, args) =>
            {
                if (args[0] == "/enum-devices")
                {
                    return new CommandResult(0, $"""
                        Instance ID: {usbId}
                        Device Description: Integrated Webcam
                        Status: {camStatus}
                        """, string.Empty);
                }

                if (args[0] == "/disable-device")
                {
                    camStatus = "Disabled";
                    return new CommandResult(0, string.Empty, string.Empty);
                }

                if (args[0] == "/enable-device")
                {
                    return new CommandResult(50, "Microsoft PnP Utility\r\nThe request is not supported.", string.Empty);
                }

                return new CommandResult(0, string.Empty, string.Empty);
            }
        };

        var controller = new PrivacyController(registry, processRunner, new JsonStateStore(_statePath));
        var state = new ShieldState();

        OperationResult blockAll = await controller.SetAllAsync(state, block: true);
        Assert.True(blockAll.Success);
        Assert.True(state.IsFullShield);

        OperationResult restoreAll = await controller.SetAllAsync(state, block: false);
        Assert.False(restoreAll.Success);
        Assert.False(state.MicBlocked);
        Assert.False(state.TrackingBlocked);
        Assert.False(state.CameraAppAccessBlocked);
        Assert.True(state.HasPendingCameraDevices);
        Assert.True(state.IsAnyActive);
        Assert.False(state.IsFullShield);
    }

    [Fact]
    public async Task SetTracking_RestoreFailure_PreservesBackupAndSucceedsOnRetry()
    {
        var registry = new FakeRegistryService();
        registry.Seed(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 1, RegistryValueType.DWord);

        var controller = new PrivacyController(registry, new FakeProcessRunner(), new JsonStateStore(_statePath));
        var state = new ShieldState();

        OperationResult blockRes = await controller.SetTrackingAsync(state, block: true);
        Assert.True(blockRes.Success);

        string adKey = FakeRegistryService.KeyOf(
            RegistryHiveKind.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo",
            "Enabled");
        registry.FailOnSetKeys.Add(adKey);

        OperationResult failRestore = await controller.SetTrackingAsync(state, block: false);
        Assert.False(failRestore.Success);
        Assert.True(state.TrackingBlocked);
        Assert.True(state.OriginalRegistryValues.ContainsKey(adKey));

        registry.FailOnSetKeys.Remove(adKey);
        OperationResult retryRestore = await controller.SetTrackingAsync(state, block: false);
        Assert.True(retryRestore.Success);
        Assert.False(state.TrackingBlocked);
        Assert.Empty(state.OriginalRegistryValues);
        Assert.True(registry.TryGetRaw(RegistryHiveKind.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", out object? restoredAd, out _));
        Assert.Equal(1, restoredAd);
    }

    [Fact]
    public async Task SetMicrophone_PartialWriteFailure_PreservesSucceededSettingBackupForRestore()
    {
        var registry = new FakeRegistryService();
        registry.Seed(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\microphone", "Value", "Prompt", RegistryValueType.String);

        string hkcuKey = FakeRegistryService.KeyOf(RegistryHiveKind.CurrentUser, $@"{ConsentBase}\microphone", "Value");
        string hklmKey = FakeRegistryService.KeyOf(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\microphone", "Value");
        registry.FailOnSetKeys.Add(hkcuKey);

        var controller = new PrivacyController(registry, new FakeProcessRunner(), new JsonStateStore(_statePath));
        var state = new ShieldState();

        OperationResult partialBlock = await controller.SetMicrophoneAsync(state, block: true);
        Assert.False(partialBlock.Success);
        Assert.False(state.MicBlocked);
        Assert.True(state.OriginalRegistryValues.ContainsKey(hklmKey));
        Assert.False(state.OriginalRegistryValues.ContainsKey(hkcuKey));

        OperationResult restoreRes = await controller.SetMicrophoneAsync(state, block: false);
        Assert.True(restoreRes.Success);
        Assert.True(registry.TryGetRaw(RegistryHiveKind.LocalMachine, $@"{ConsentBase}\microphone", "Value", out object? restoredMic, out _));
        Assert.Equal("Prompt", restoredMic);
        Assert.Empty(state.OriginalRegistryValues);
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

