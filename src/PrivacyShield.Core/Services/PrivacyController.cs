using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PrivacyShield.Core.Models;

namespace PrivacyShield.Core.Services;

public sealed class PrivacyController : IDisposable
{
    private const string ConsentBase = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    private const int CommandTimeoutMilliseconds = 10000;

    private sealed record ManagedRegistrySetting(
        string Name,
        string Category,
        RegistryHiveKind Hive,
        string SubKeyPath,
        string ValueName,
        RegistryValueType ValueType,
        object BlockedValue,
        object DefaultAllowedValue,
        string Description)
    {
        public string BackupKey => $"{Hive}\\{SubKeyPath}\\{ValueName}";
        public string DisplayPath => $"{(Hive == RegistryHiveKind.LocalMachine ? "HKLM" : "HKCU")}\\{SubKeyPath}";
    }

    private static readonly ManagedRegistrySetting[] MicrophoneSettings =
    {
        new(
            "Microphone (System-wide)",
            "Microphone",
            RegistryHiveKind.LocalMachine,
            $@"{ConsentBase}\microphone",
            "Value",
            RegistryValueType.String,
            "Deny",
            "Allow",
            "Controls system-wide Windows app access to microphones (does not change volume or mute state)."),
        new(
            "Microphone (Current User)",
            "Microphone",
            RegistryHiveKind.CurrentUser,
            $@"{ConsentBase}\microphone",
            "Value",
            RegistryValueType.String,
            "Deny",
            "Allow",
            "Controls per-user Windows app access to microphones.")
    };

    private static readonly ManagedRegistrySetting[] CameraSettings =
    {
        new(
            "Camera (System-wide)",
            "Camera",
            RegistryHiveKind.LocalMachine,
            $@"{ConsentBase}\webcam",
            "Value",
            RegistryValueType.String,
            "Deny",
            "Allow",
            "Controls system-wide Windows app access to cameras."),
        new(
            "Camera (Current User)",
            "Camera",
            RegistryHiveKind.CurrentUser,
            $@"{ConsentBase}\webcam",
            "Value",
            RegistryValueType.String,
            "Deny",
            "Allow",
            "Controls per-user Windows app access to cameras.")
    };

    private static readonly ManagedRegistrySetting[] TrackingSettings =
    {
        new(
            "Location Access (System-wide)",
            "Windows Privacy",
            RegistryHiveKind.LocalMachine,
            $@"{ConsentBase}\location",
            "Value",
            RegistryValueType.String,
            "Deny",
            "Allow",
            "Controls system-wide Windows app access to device location."),
        new(
            "Location Access (Current User)",
            "Windows Privacy",
            RegistryHiveKind.CurrentUser,
            $@"{ConsentBase}\location",
            "Value",
            RegistryValueType.String,
            "Deny",
            "Allow",
            "Controls per-user Windows app access to device location."),
        new(
            "Advertising ID",
            "Windows Privacy",
            RegistryHiveKind.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo",
            "Enabled",
            RegistryValueType.DWord,
            0,
            1,
            "Disables the Windows advertising ID used by apps for personalized ads."),
        new(
            "Diagnostic Data Policy",
            "Windows Privacy",
            RegistryHiveKind.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\DataCollection",
            "AllowTelemetry",
            RegistryValueType.DWord,
            0,
            1,
            "Sets AllowTelemetry policy to 0 (Security/Off where supported by Windows edition)."),
        new(
            "Activity History Publishing",
            "Windows Privacy",
            RegistryHiveKind.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\System",
            "PublishUserActivities",
            RegistryValueType.DWord,
            0,
            1,
            "Prevents Windows from publishing user activities to the Activity History feed.")
    };

    private readonly IRegistryService _registry;
    private readonly IProcessRunner _processRunner;
    private readonly IStateStore _stateStore;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public PrivacyController(
        IRegistryService registry,
        IProcessRunner processRunner,
        IStateStore stateStore)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
        _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
    }

    public StateLoadResult LoadState() => _stateStore.Load();

    public void SavePreferences(ShieldState state)
    {
        _gate.Wait();
        try
        {
            _stateStore.Save(state);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OperationResult> SetAllAsync(ShieldState state, bool block)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            string action = block ? "Turn On Privacy Shield" : "Turn Off & Restore Privacy Shield";
            var warnings = new List<string>();
            var errors = new List<string>();

            var micResult = ApplyRegistryGroup(state, MicrophoneSettings, block);
            warnings.AddRange(micResult.Warnings);
            errors.AddRange(micResult.Errors);
            if (micResult.Errors.Count == 0)
            {
                state.MicBlocked = block;
            }

            var camResult = SetCameraInternal(state, block);
            warnings.AddRange(camResult.Warnings);
            errors.AddRange(camResult.Errors);
            if (camResult.Errors.Count == 0)
            {
                state.CameraBlocked = block;
            }

            var trackResult = ApplyRegistryGroup(state, TrackingSettings, block);
            warnings.AddRange(trackResult.Warnings);
            errors.AddRange(trackResult.Errors);
            if (trackResult.Errors.Count == 0)
            {
                state.TrackingBlocked = block;
            }

            _stateStore.Save(state);

            bool success = errors.Count == 0;
            string summary = success
                ? (block
                    ? "All managed privacy protections were applied."
                    : "Managed privacy settings were restored.")
                : "Some protections could not be updated. Check the error details.";

            return new OperationResult(success, action, summary, warnings, errors, DateTimeOffset.Now);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OperationResult> SetMicrophoneAsync(ShieldState state, bool block)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            string action = block ? "Block Microphone" : "Restore Microphone";
            var result = ApplyRegistryGroup(state, MicrophoneSettings, block);
            if (result.Errors.Count == 0)
            {
                state.MicBlocked = block;
            }

            _stateStore.Save(state);

            bool success = result.Errors.Count == 0;
            string summary = success
                ? (block ? "Microphone app access blocked." : "Microphone app access restored.")
                : "Microphone update encountered errors.";

            return new OperationResult(success, action, summary, result.Warnings, result.Errors, DateTimeOffset.Now);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OperationResult> SetCameraAsync(ShieldState state, bool block)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            string action = block ? "Disable Camera" : "Restore Camera";
            var result = SetCameraInternal(state, block);
            if (result.Errors.Count == 0)
            {
                state.CameraBlocked = block;
            }

            _stateStore.Save(state);

            bool success = result.Errors.Count == 0;
            string summary = success
                ? (block ? "Camera access blocked and connected devices disabled." : "Camera access and managed devices restored.")
                : "Camera update encountered errors.";

            return new OperationResult(success, action, summary, result.Warnings, result.Errors, DateTimeOffset.Now);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OperationResult> SetTrackingAsync(ShieldState state, bool block)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            string action = block ? "Block Tracking & Telemetry" : "Restore Windows Privacy";
            var result = ApplyRegistryGroup(state, TrackingSettings, block);
            if (result.Errors.Count == 0)
            {
                state.TrackingBlocked = block;
            }

            _stateStore.Save(state);

            bool success = result.Errors.Count == 0;
            string summary = success
                ? (block ? "Tracking and telemetry settings blocked." : "Windows privacy settings restored.")
                : "Windows privacy update encountered errors.";

            return new OperationResult(success, action, summary, result.Warnings, result.Errors, DateTimeOffset.Now);
        }
        finally
        {
            _gate.Release();
        }
    }

    public SystemPrivacySnapshot ReadSystemSnapshot(ShieldState state)
    {
        bool isAdmin = _registry.IsAdministrator();
        var settings = new List<SystemSettingStatus>();

        foreach (var setting in MicrophoneSettings.Concat(CameraSettings).Concat(TrackingSettings))
        {
            string currentDisplay;
            bool isProtected = false;
            try
            {
                RegistrySnapshotValue current = _registry.ReadValue(
                    setting.Hive,
                    setting.SubKeyPath,
                    setting.ValueName,
                    setting.ValueType);

                currentDisplay = current.Existed
                    ? FormatValue(current.Value)
                    : "(Not set)";

                isProtected = current.Existed && ValuesEqual(current.Value, setting.BlockedValue, setting.ValueType);
            }
            catch (Exception ex)
            {
                currentDisplay = $"Unreadable ({ex.Message})";
            }

            string? originalDisplay = null;
            if (state.OriginalRegistryValues.TryGetValue(setting.BackupKey, out var backup))
            {
                originalDisplay = backup.Existed
                    ? FormatValue(backup.GetTypedValue())
                    : "(Did not exist)";
            }

            settings.Add(new SystemSettingStatus(
                setting.Name,
                setting.Category,
                setting.DisplayPath,
                setting.ValueName,
                currentDisplay,
                originalDisplay,
                isProtected,
                setting.Description));
        }

        IReadOnlyList<CameraDeviceInfo> cameras = Array.Empty<CameraDeviceInfo>();
        string? cameraError = null;
        try
        {
            cameras = EnumerateConnectedCameras(state.DisabledCameraInstanceIds);
        }
        catch (Exception ex)
        {
            cameraError = ex.Message;
        }

        return new SystemPrivacySnapshot(isAdmin, settings, cameras, cameraError);
    }

    private (List<string> Warnings, List<string> Errors) SetCameraInternal(ShieldState state, bool block)
    {
        var regResult = ApplyRegistryGroup(state, CameraSettings, block);
        var warnings = new List<string>(regResult.Warnings);
        var errors = new List<string>(regResult.Errors);

        if (block)
        {
            List<CameraDeviceInfo> cameras;
            try
            {
                cameras = EnumerateConnectedCameras(state.DisabledCameraInstanceIds);
            }
            catch (Exception ex)
            {
                errors.Add($"Could not enumerate camera devices: {ex.Message}");
                return (warnings, errors);
            }

            if (cameras.Count == 0)
            {
                warnings.Add("No connected camera devices were detected by Windows; registry camera access was still blocked.");
                return (warnings, errors);
            }

            foreach (CameraDeviceInfo camera in cameras)
            {
                if (state.DisabledCameraInstanceIds.Contains(camera.InstanceId, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    CommandResult result = _processRunner.Run(
                        "pnputil.exe",
                        CommandTimeoutMilliseconds,
                        "/disable-device",
                        camera.InstanceId);

                    if (result.ExitCode != 0)
                    {
                        string detail = string.IsNullOrWhiteSpace(result.Error) ? result.Output.Trim() : result.Error;
                        errors.Add($"Could not disable camera '{camera.FriendlyName}' ({camera.InstanceId}). Exit code: {result.ExitCode}. {detail}".Trim());
                        continue;
                    }

                    state.DisabledCameraInstanceIds.Add(camera.InstanceId);
                    _stateStore.Save(state);
                }
                catch (Exception ex)
                {
                    errors.Add($"Failed disabling camera '{camera.FriendlyName}' ({camera.InstanceId}): {ex.Message}");
                }
            }
        }
        else
        {
            var remainingIds = new List<string>();
            foreach (string id in state.DisabledCameraInstanceIds)
            {
                try
                {
                    CommandResult result = _processRunner.Run(
                        "pnputil.exe",
                        CommandTimeoutMilliseconds,
                        "/enable-device",
                        id);

                    if (result.ExitCode != 0)
                    {
                        string detail = string.IsNullOrWhiteSpace(result.Error) ? result.Output.Trim() : result.Error;
                        errors.Add($"Could not re-enable camera '{id}'. Exit code: {result.ExitCode}. {detail}".Trim());
                        remainingIds.Add(id);
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"Failed re-enabling camera '{id}': {ex.Message}");
                    remainingIds.Add(id);
                }
            }

            state.DisabledCameraInstanceIds = remainingIds;
            _stateStore.Save(state);
        }

        return (warnings, errors);
    }

    private (List<string> Warnings, List<string> Errors) ApplyRegistryGroup(
        ShieldState state,
        IReadOnlyList<ManagedRegistrySetting> settings,
        bool block)
    {
        var warnings = new List<string>();
        var errors = new List<string>();
        var backupFailures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (block)
        {
            foreach (var setting in settings)
            {
                if (!state.OriginalRegistryValues.ContainsKey(setting.BackupKey))
                {
                    try
                    {
                        RegistrySnapshotValue current = _registry.ReadValue(
                            setting.Hive,
                            setting.SubKeyPath,
                            setting.ValueName,
                            setting.ValueType);

                        state.OriginalRegistryValues[setting.BackupKey] =
                            RegistryValueBackup.FromSnapshot(current);
                    }
                    catch (Exception ex)
                    {
                        backupFailures.Add(setting.BackupKey);
                        errors.Add($"Could not back up original value for '{setting.Name}'; the setting was not changed: {ex.Message}");
                    }
                }
            }

            _stateStore.Save(state);

            foreach (var setting in settings)
            {
                if (backupFailures.Contains(setting.BackupKey))
                {
                    continue;
                }

                try
                {
                    _registry.SetValue(
                        setting.Hive,
                        setting.SubKeyPath,
                        setting.ValueName,
                        setting.BlockedValue,
                        setting.ValueType);
                }
                catch (Exception ex)
                {
                    errors.Add($"Could not apply '{setting.Name}': {ex.Message}");
                }
            }
        }
        else
        {
            foreach (var setting in settings)
            {
                if (state.OriginalRegistryValues.TryGetValue(setting.BackupKey, out var backup))
                {
                    try
                    {
                        RegistrySnapshotValue current = _registry.ReadValue(
                            setting.Hive,
                            setting.SubKeyPath,
                            setting.ValueName,
                            setting.ValueType);

                        if (!current.Existed || !ValuesEqual(current.Value, setting.BlockedValue, setting.ValueType))
                        {
                            warnings.Add($"Skipped restoring '{setting.Name}' because its Windows value was modified outside PrivacyShield.");
                            state.OriginalRegistryValues.Remove(setting.BackupKey);
                            continue;
                        }

                        if (backup.Existed)
                        {
                            _registry.SetValue(
                                setting.Hive,
                                setting.SubKeyPath,
                                setting.ValueName,
                                backup.GetTypedValue()!,
                                backup.Kind);
                        }
                        else
                        {
                            _registry.DeleteValue(
                                setting.Hive,
                                setting.SubKeyPath,
                                setting.ValueName);
                        }

                        state.OriginalRegistryValues.Remove(setting.BackupKey);
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Could not restore '{setting.Name}': {ex.Message}");
                    }
                }
                else
                {
                    try
                    {
                        _registry.SetValue(
                            setting.Hive,
                            setting.SubKeyPath,
                            setting.ValueName,
                            setting.DefaultAllowedValue,
                            setting.ValueType);

                        warnings.Add($"No saved original value for '{setting.Name}'; set to default ({setting.DefaultAllowedValue}).");
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Could not set default for '{setting.Name}': {ex.Message}");
                    }
                }
            }

            _stateStore.Save(state);
        }

        return (warnings, errors);
    }

    private List<CameraDeviceInfo> EnumerateConnectedCameras(IReadOnlyCollection<string> managedDisabledIds)
    {
        CommandResult result = _processRunner.Run(
            "pnputil.exe",
            CommandTimeoutMilliseconds,
            "/enum-devices",
            "/class",
            "Camera",
            "/connected");

        if (result.ExitCode != 0)
        {
            string detail = string.IsNullOrWhiteSpace(result.Error) ? result.Output.Trim() : result.Error;
            throw new InvalidOperationException($"pnputil exited with code {result.ExitCode}. {detail}".Trim());
        }

        return CameraDeviceParser.ParsePnputilOutput(result.Output, managedDisabledIds);
    }

    private static bool ValuesEqual(object? actual, object expected, RegistryValueType kind)
    {
        if (actual == null)
        {
            return false;
        }

        return kind switch
        {
            RegistryValueType.DWord => Convert.ToInt32(actual) == Convert.ToInt32(expected),
            _ => string.Equals(actual.ToString(), expected.ToString(), StringComparison.OrdinalIgnoreCase)
        };
    }

    private static string FormatValue(object? value) => value?.ToString() ?? "(Null)";

    public void Dispose()
    {
        _gate.Dispose();
    }
}
