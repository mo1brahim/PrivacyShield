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

            var trackResult = ApplyRegistryGroup(state, TrackingSettings, block);
            warnings.AddRange(trackResult.Warnings);
            errors.AddRange(trackResult.Errors);
            if (trackResult.Errors.Count == 0)
            {
                state.TrackingBlocked = block;
            }

            SyncLegacyCameraFlag(state);
            try
            {
                _stateStore.Save(state);
            }
            catch (Exception ex)
            {
                errors.Add($"Could not save PrivacyShield state after the operation: {ex.Message}");
            }

            bool success = errors.Count == 0;
            string summary;
            string? nextStep = null;

            if (success)
            {
                summary = block
                    ? "All managed privacy protections were applied."
                    : "All managed privacy settings and camera devices were restored.";
            }
            else if (!block && state.HasPendingCameraDevices)
            {
                summary = $"Partial restore: {state.DisabledCameraInstanceIds.Count} camera device(s) could not be re-enabled.";
                nextStep = "Open the Camera tab to inspect the device error, then click 'Retry Restore Camera' or enable the device in Windows Device Manager.";
            }
            else
            {
                summary = "Some protections could not be updated. Check the error details.";
                nextStep = "Review the errors in Activity Log, confirm PrivacyShield is running as Administrator, and retry.";
            }

            return new OperationResult(success, action, summary, warnings, errors, DateTimeOffset.Now, nextStep);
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

            try
            {
                _stateStore.Save(state);
            }
            catch (Exception ex)
            {
                result.Errors.Add($"Could not save PrivacyShield state after the operation: {ex.Message}");
            }

            bool success = result.Errors.Count == 0;
            string summary = success
                ? (block ? "Microphone app access blocked." : "Microphone app access restored.")
                : "Microphone update encountered errors.";
            string? nextStep = success
                ? null
                : "Confirm PrivacyShield is running as Administrator and retry.";

            return new OperationResult(success, action, summary, result.Warnings, result.Errors, DateTimeOffset.Now, nextStep);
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
            string action = block
                ? "Disable Camera"
                : (!state.CameraAppAccessBlocked && state.HasPendingCameraDevices
                    ? "Retry Restore Camera"
                    : "Restore Camera");

            var result = SetCameraInternal(state, block);
            SyncLegacyCameraFlag(state);
            try
            {
                _stateStore.Save(state);
            }
            catch (Exception ex)
            {
                result.Errors.Add($"Could not save PrivacyShield state after the operation: {ex.Message}");
            }

            bool success = result.Errors.Count == 0;
            string summary;
            string? nextStep = null;

            if (success)
            {
                if (block)
                {
                    summary = state.DisabledCameraInstanceIds.Count > 0
                        ? $"Camera app access blocked and {state.DisabledCameraInstanceIds.Count} camera device(s) disabled."
                        : "Camera app access blocked (no connected physical camera devices were disabled).";
                }
                else
                {
                    summary = "Camera app access and all managed camera devices were restored.";
                }
            }
            else if (!block && !state.CameraAppAccessBlocked && state.HasPendingCameraDevices)
            {
                summary = $"Camera app access is restored, but {state.DisabledCameraInstanceIds.Count} camera device(s) remain disabled or pending restore.";
                nextStep = "Click 'Retry Restore Camera' after reconnecting or resolving the driver issue, or enable the camera manually in Windows Device Manager -> Cameras and click 'Refresh Devices'.";
            }
            else if (block && state.CameraAppAccessBlocked)
            {
                summary = $"Camera app access was blocked, but disabling hardware devices encountered {result.Errors.Count} error(s).";
                nextStep = "Review the device error in Activity Log. You can retry disabling or restore camera state.";
            }
            else
            {
                summary = "Camera update encountered errors.";
                nextStep = "Ensure PrivacyShield is running as Administrator, inspect the Camera tab, and retry.";
            }

            return new OperationResult(success, action, summary, result.Warnings, result.Errors, DateTimeOffset.Now, nextStep);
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

            try
            {
                _stateStore.Save(state);
            }
            catch (Exception ex)
            {
                result.Errors.Add($"Could not save PrivacyShield state after the operation: {ex.Message}");
            }

            bool success = result.Errors.Count == 0;
            string summary = success
                ? (block ? "Tracking and telemetry settings blocked." : "Windows privacy settings restored.")
                : "Windows privacy update encountered errors.";
            string? nextStep = success
                ? null
                : "Confirm PrivacyShield is running as Administrator and retry.";

            return new OperationResult(success, action, summary, result.Warnings, result.Errors, DateTimeOffset.Now, nextStep);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OperationResult> DismissPendingCameraDeviceAsync(ShieldState state, string instanceId)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            string trimmed = instanceId?.Trim() ?? string.Empty;
            ManagedCameraDeviceRecord? removed = state.DisabledCameraDevices
                .FirstOrDefault(d => string.Equals(d.InstanceId, trimmed, StringComparison.OrdinalIgnoreCase));

            string displayName = !string.IsNullOrWhiteSpace(removed?.FriendlyName)
                ? removed!.FriendlyName
                : trimmed;

            state.DisabledCameraInstanceIds.RemoveAll(id => string.Equals(id, trimmed, StringComparison.OrdinalIgnoreCase));
            state.DisabledCameraDevices.RemoveAll(d => string.Equals(d.InstanceId, trimmed, StringComparison.OrdinalIgnoreCase));
            SyncLegacyCameraFlag(state);
            _stateStore.Save(state);

            return new OperationResult(
                true,
                "Dismiss Pending Camera",
                $"Removed '{displayName}' ({trimmed}) from pending camera restore tracking.",
                new[] { $"Note: PrivacyShield did not enable '{displayName}' ({trimmed}) in Windows; if you reconnect it later, enable it via Device Manager if needed." },
                Array.Empty<string>(),
                DateTimeOffset.Now);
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
        IReadOnlyList<CameraDeviceInfo> missingManaged = Array.Empty<CameraDeviceInfo>();
        string? cameraError = null;
        try
        {
            List<CameraDeviceInfo> enumerated = EnumerateCameras(
                includeDisconnected: true,
                state.DisabledCameraInstanceIds,
                state.DisabledCameraDevices);
            cameras = enumerated;

            var seenIds = new HashSet<string>(
                enumerated.Select(c => c.InstanceId),
                StringComparer.OrdinalIgnoreCase);

            var missing = new List<CameraDeviceInfo>();
            foreach (ManagedCameraDeviceRecord record in state.DisabledCameraDevices)
            {
                if (!seenIds.Contains(record.InstanceId))
                {
                    missing.Add(new CameraDeviceInfo(
                        record.InstanceId,
                        string.IsNullOrWhiteSpace(record.FriendlyName) ? record.InstanceId : record.FriendlyName,
                        record.LastKnownStatus ?? "Not Found",
                        IsManagedDisabled: true,
                        IsDisconnected: string.Equals(record.LastKnownStatus, "Disconnected", StringComparison.OrdinalIgnoreCase),
                        IsMissingFromSystem: true,
                        LastRestoreExitCode: record.LastRestoreExitCode,
                        LastRestoreError: record.LastRestoreError));
                }
            }

            missingManaged = missing;
        }
        catch (Exception ex)
        {
            cameraError = ex.Message;
        }

        return new SystemPrivacySnapshot(isAdmin, settings, cameras, cameraError, missingManaged);
    }

    public static bool HasCategoryBackups(ShieldState state, string category)
    {
        IEnumerable<ManagedRegistrySetting> target = category switch
        {
            "Microphone" => MicrophoneSettings,
            "Camera" => CameraSettings,
            "Windows Privacy" => TrackingSettings,
            _ => Array.Empty<ManagedRegistrySetting>()
        };

        return target.Any(s => state.OriginalRegistryValues.ContainsKey(s.BackupKey));
    }

    private (List<string> Warnings, List<string> Errors) SetCameraInternal(ShieldState state, bool block)
    {
        var warnings = new List<string>();
        var errors = new List<string>();

        bool shouldApplyCameraRegistry = block
            || state.CameraAppAccessBlocked
            || HasCategoryBackups(state, "Camera");

        if (shouldApplyCameraRegistry)
        {
            var regResult = ApplyRegistryGroup(state, CameraSettings, block);
            warnings.AddRange(regResult.Warnings);
            errors.AddRange(regResult.Errors);
            if (block && regResult.Errors.Any(error =>
                error.StartsWith("Could not persist original Windows values before applying changes", StringComparison.Ordinal)))
            {
                return (warnings, errors);
            }

            if (regResult.Errors.Count == 0)
            {
                state.CameraAppAccessBlocked = block;
                SyncLegacyCameraFlag(state);
                _stateStore.Save(state);
            }
        }

        if (block)
        {
            List<CameraDeviceInfo> cameras;
            try
            {
                cameras = EnumerateCameras(
                    includeDisconnected: false,
                    state.DisabledCameraInstanceIds,
                    state.DisabledCameraDevices);
            }
            catch (Exception ex)
            {
                errors.Add($"Could not enumerate camera devices: {ex.Message}");
                return (warnings, errors);
            }

            if (cameras.Count == 0)
            {
                warnings.Add("No connected camera devices were detected by Windows; camera app access was still blocked.");
                return (warnings, errors);
            }

            foreach (CameraDeviceInfo camera in cameras)
            {
                if (state.DisabledCameraInstanceIds.Contains(camera.InstanceId, StringComparer.OrdinalIgnoreCase))
                {
                    UpsertManagedCameraRecord(state, camera.InstanceId, camera.FriendlyName, camera.Status, null, null);
                    continue;
                }

                if (string.Equals(camera.Status, "Disabled", StringComparison.OrdinalIgnoreCase))
                {
                    warnings.Add($"Skipped disabling '{camera.FriendlyName}' ({camera.InstanceId}) because it was already disabled in Windows outside PrivacyShield.");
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
                        errors.Add(BuildPnputilFailureMessage(
                            "disable",
                            camera.FriendlyName,
                            camera.InstanceId,
                            result));
                        continue;
                    }

                    state.DisabledCameraInstanceIds.Add(camera.InstanceId);
                    UpsertManagedCameraRecord(
                        state,
                        camera.InstanceId,
                        camera.FriendlyName,
                        "Disabled",
                        lastRestoreExitCode: null,
                        lastRestoreError: null,
                        setDisabledTimestamp: true);
                    SyncLegacyCameraFlag(state);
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
            var remainingRecords = new List<ManagedCameraDeviceRecord>();

            // Build lookup from saved metadata + best-effort class enumeration
            var knownById = BuildKnownCameraLookup(state);

            foreach (string id in state.DisabledCameraInstanceIds)
            {
                string friendlyName = GetBestFriendlyName(id, state, knownById);

                // Inspect live device state before running /enable-device
                DeviceQueryOutcome query = QuerySingleDevice(id);
                if (query.QuerySucceeded)
                {
                    if (query.Device == null)
                    {
                        warnings.Add($"Camera '{friendlyName}' ({id}) is no longer present in Windows Device Manager (uninstalled or removed) and was cleared from pending restore.");
                        continue;
                    }

                    friendlyName = string.IsNullOrWhiteSpace(query.Device.FriendlyName) ||
                                   string.Equals(query.Device.FriendlyName, id, StringComparison.OrdinalIgnoreCase)
                        ? friendlyName
                        : query.Device.FriendlyName;

                    if (string.Equals(query.Device.Status, "Started", StringComparison.OrdinalIgnoreCase))
                    {
                        warnings.Add($"Camera '{friendlyName}' ({id}) was already enabled (Started) in Windows; cleared from pending restore list.");
                        continue;
                    }

                    if (query.Device.IsDisconnected)
                    {
                        string disconnectedMsg = $"Could not re-enable camera '{friendlyName}' ({id}): device is currently Disconnected (unplugged). Reconnect the camera and click 'Retry Restore Camera', or dismiss it from the Camera tab if permanently removed.";
                        errors.Add(disconnectedMsg);
                        remainingIds.Add(id);
                        remainingRecords.Add(CreateOrUpdateRecord(
                            state,
                            id,
                            friendlyName,
                            query.Device.Status,
                            lastRestoreExitCode: null,
                            lastRestoreError: disconnectedMsg));
                        continue;
                    }
                }

                try
                {
                    CommandResult result = _processRunner.Run(
                        "pnputil.exe",
                        CommandTimeoutMilliseconds,
                        "/enable-device",
                        id);

                    if (result.ExitCode != 0)
                    {
                        string errMsg = BuildPnputilFailureMessage("re-enable", friendlyName, id, result);
                        errors.Add(errMsg);
                        remainingIds.Add(id);
                        remainingRecords.Add(CreateOrUpdateRecord(
                            state,
                            id,
                            friendlyName,
                            query.Device?.Status ?? "Disabled",
                            result.ExitCode,
                            errMsg));
                        continue;
                    }

                    // Re-verify live status after pnputil /enable-device returns 0
                    DeviceQueryOutcome postQuery = QuerySingleDevice(id);
                    if (postQuery.QuerySucceeded && postQuery.Device != null &&
                        string.Equals(postQuery.Device.Status, "Disabled", StringComparison.OrdinalIgnoreCase))
                    {
                        string verifyErr = $"pnputil /enable-device returned exit code 0 for '{friendlyName}' ({id}), but Windows still reports the device status as Disabled.";
                        errors.Add(verifyErr);
                        remainingIds.Add(id);
                        remainingRecords.Add(CreateOrUpdateRecord(
                            state,
                            id,
                            friendlyName,
                            postQuery.Device.Status,
                            0,
                            verifyErr));
                    }
                }
                catch (Exception ex)
                {
                    string exErr = $"Failed re-enabling camera '{friendlyName}' ({id}): {ex.Message}";
                    errors.Add(exErr);
                    remainingIds.Add(id);
                    remainingRecords.Add(CreateOrUpdateRecord(
                        state,
                        id,
                        friendlyName,
                        query.Device?.Status ?? "Unknown",
                        lastRestoreExitCode: null,
                        lastRestoreError: exErr));
                }
            }

            state.DisabledCameraInstanceIds = remainingIds;
            state.DisabledCameraDevices = remainingRecords;
            SyncLegacyCameraFlag(state);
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
        var newlyBackedUpKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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
                        newlyBackedUpKeys.Add(setting.BackupKey);
                    }
                    catch (Exception ex)
                    {
                        backupFailures.Add(setting.BackupKey);
                        errors.Add($"Could not back up original value for '{setting.Name}'; the setting was not changed: {ex.Message}");
                    }
                }
            }

            try
            {
                _stateStore.Save(state);
            }
            catch (Exception ex)
            {
                foreach (string key in newlyBackedUpKeys)
                {
                    state.OriginalRegistryValues.Remove(key);
                }

                errors.Add($"Could not persist original Windows values before applying changes; no settings were modified: {ex.Message}");
                return (warnings, errors);
            }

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
                    if (newlyBackedUpKeys.Contains(setting.BackupKey))
                    {
                        state.OriginalRegistryValues.Remove(setting.BackupKey);
                    }

                    errors.Add($"Could not apply '{setting.Name}': {ex.Message}");
                }
            }

            _stateStore.Save(state);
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
                        RegistrySnapshotValue current = _registry.ReadValue(
                            setting.Hive,
                            setting.SubKeyPath,
                            setting.ValueName,
                            setting.ValueType);

                        if (!current.Existed || !ValuesEqual(current.Value, setting.BlockedValue, setting.ValueType))
                        {
                            // Already restored or modified outside PrivacyShield; preserve current value.
                            continue;
                        }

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

    private List<CameraDeviceInfo> EnumerateCameras(
        bool includeDisconnected,
        IReadOnlyCollection<string> managedDisabledIds,
        IReadOnlyCollection<ManagedCameraDeviceRecord> managedRecords)
    {
        string[] args = includeDisconnected
            ? new[] { "/enum-devices", "/class", "Camera" }
            : new[] { "/enum-devices", "/class", "Camera", "/connected" };

        CommandResult result = _processRunner.Run(
            "pnputil.exe",
            CommandTimeoutMilliseconds,
            args);

        if (result.ExitCode != 0)
        {
            string detail = CameraDeviceParser.FormatPnputilOutput(result);
            throw new InvalidOperationException($"pnputil exited with code {result.ExitCode}. {detail}".Trim());
        }

        return CameraDeviceParser.ParsePnputilOutput(result.Output, managedDisabledIds, managedRecords);
    }

    private Dictionary<string, CameraDeviceInfo> BuildKnownCameraLookup(ShieldState state)
    {
        var map = new Dictionary<string, CameraDeviceInfo>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (CameraDeviceInfo cam in EnumerateCameras(
                includeDisconnected: true,
                state.DisabledCameraInstanceIds,
                state.DisabledCameraDevices))
            {
                map[cam.InstanceId] = cam;
            }
        }
        catch
        {
            // Best-effort lookup only
        }

        return map;
    }

    private static string GetBestFriendlyName(
        string id,
        ShieldState state,
        IReadOnlyDictionary<string, CameraDeviceInfo> knownById)
    {
        if (knownById.TryGetValue(id, out var live) && !string.IsNullOrWhiteSpace(live.FriendlyName))
        {
            return live.FriendlyName;
        }

        ManagedCameraDeviceRecord? saved = state.DisabledCameraDevices
            .FirstOrDefault(d => string.Equals(d.InstanceId, id, StringComparison.OrdinalIgnoreCase));
        if (saved != null && !string.IsNullOrWhiteSpace(saved.FriendlyName))
        {
            return saved.FriendlyName;
        }

        return id;
    }

    private readonly record struct DeviceQueryOutcome(bool QuerySucceeded, CameraDeviceInfo? Device);

    private DeviceQueryOutcome QuerySingleDevice(string instanceId)
    {
        try
        {
            CommandResult result = _processRunner.Run(
                "pnputil.exe",
                CommandTimeoutMilliseconds,
                "/enum-devices",
                "/instanceid",
                instanceId);

            if (result.ExitCode != 0)
            {
                return new DeviceQueryOutcome(false, null);
            }

            List<CameraDeviceInfo> parsed = CameraDeviceParser.ParsePnputilOutput(result.Output);
            CameraDeviceInfo? exact = parsed.FirstOrDefault(d =>
                string.Equals(d.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));

            return new DeviceQueryOutcome(true, exact);
        }
        catch
        {
            return new DeviceQueryOutcome(false, null);
        }
    }

    private static string BuildPnputilFailureMessage(
        string verb,
        string friendlyName,
        string instanceId,
        CommandResult result)
    {
        string codeMeaning = CameraDeviceParser.DescribePnputilExitCode(result.ExitCode);
        string detail = CameraDeviceParser.FormatPnputilOutput(result);
        string namePart = string.Equals(friendlyName, instanceId, StringComparison.OrdinalIgnoreCase)
            ? $"'{instanceId}'"
            : $"'{friendlyName}' ({instanceId})";

        return string.IsNullOrWhiteSpace(detail)
            ? $"Could not {verb} camera {namePart}. Exit code: {result.ExitCode} ({codeMeaning})."
            : $"Could not {verb} camera {namePart}. Exit code: {result.ExitCode} ({codeMeaning}). Windows output: {detail}";
    }

    private static void UpsertManagedCameraRecord(
        ShieldState state,
        string instanceId,
        string friendlyName,
        string? lastKnownStatus,
        int? lastRestoreExitCode,
        string? lastRestoreError,
        bool setDisabledTimestamp = false)
    {
        ManagedCameraDeviceRecord? existing = state.DisabledCameraDevices
            .FirstOrDefault(d => string.Equals(d.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));

        if (existing == null)
        {
            existing = new ManagedCameraDeviceRecord
            {
                InstanceId = instanceId,
                DisabledAtUtc = setDisabledTimestamp ? DateTimeOffset.UtcNow : null
            };
            state.DisabledCameraDevices.Add(existing);
        }

        existing.FriendlyName = string.IsNullOrWhiteSpace(friendlyName) ? instanceId : friendlyName;
        existing.LastKnownStatus = lastKnownStatus;
        existing.LastRestoreExitCode = lastRestoreExitCode;
        existing.LastRestoreError = lastRestoreError;
        if (setDisabledTimestamp && existing.DisabledAtUtc == null)
        {
            existing.DisabledAtUtc = DateTimeOffset.UtcNow;
        }
    }

    private static ManagedCameraDeviceRecord CreateOrUpdateRecord(
        ShieldState state,
        string instanceId,
        string friendlyName,
        string? lastKnownStatus,
        int? lastRestoreExitCode,
        string? lastRestoreError)
    {
        ManagedCameraDeviceRecord? existing = state.DisabledCameraDevices
            .FirstOrDefault(d => string.Equals(d.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));

        return new ManagedCameraDeviceRecord
        {
            InstanceId = instanceId,
            FriendlyName = string.IsNullOrWhiteSpace(friendlyName) ? instanceId : friendlyName,
            LastKnownStatus = lastKnownStatus,
            LastRestoreExitCode = lastRestoreExitCode,
            LastRestoreError = lastRestoreError,
            DisabledAtUtc = existing?.DisabledAtUtc
        };
    }

    private static void SyncLegacyCameraFlag(ShieldState state)
    {
        state.CameraBlocked = state.CameraAppAccessBlocked || state.DisabledCameraInstanceIds.Count > 0;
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

