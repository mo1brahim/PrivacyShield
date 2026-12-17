using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace PrivacyShield.Core.Models;

public enum RegistryHiveKind
{
    LocalMachine,
    CurrentUser
}

public enum RegistryValueType
{
    String,
    DWord
}

public enum ThemePreference
{
    Light,
    Dark
}

public enum ActivityLevel
{
    Info,
    Success,
    Warning,
    Error
}

public sealed record RegistrySnapshotValue(
    bool Existed,
    RegistryValueType Kind,
    object? Value);

public sealed class RegistryValueBackup
{
    public bool Existed { get; set; }
    public RegistryValueType Kind { get; set; }
    public string? StringValue { get; set; }
    public int? DWordValue { get; set; }

    public static RegistryValueBackup FromSnapshot(RegistrySnapshotValue snapshot)
    {
        if (!snapshot.Existed)
        {
            return new RegistryValueBackup
            {
                Existed = false,
                Kind = snapshot.Kind
            };
        }

        return snapshot.Kind switch
        {
            RegistryValueType.DWord => new RegistryValueBackup
            {
                Existed = true,
                Kind = RegistryValueType.DWord,
                DWordValue = snapshot.Value is int intVal
                    ? intVal
                    : Convert.ToInt32(snapshot.Value)
            },
            _ => new RegistryValueBackup
            {
                Existed = true,
                Kind = RegistryValueType.String,
                StringValue = snapshot.Value?.ToString()
            }
        };
    }

    public object? GetTypedValue() => Kind switch
    {
        RegistryValueType.DWord => DWordValue ?? 0,
        _ => StringValue ?? string.Empty
    };
}

public sealed class ShieldState
{
    public const int CurrentVersion = 3;

    public int Version { get; set; } = CurrentVersion;
    public bool MicBlocked { get; set; }
    public bool CameraAppAccessBlocked { get; set; }
    public bool CameraBlocked { get; set; }
    public bool TrackingBlocked { get; set; }
    public List<string> DisabledCameraInstanceIds { get; set; } = new();
    public List<ManagedCameraDeviceRecord> DisabledCameraDevices { get; set; } = new();
    public Dictionary<string, RegistryValueBackup> OriginalRegistryValues { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public ThemePreference Theme { get; set; } = ThemePreference.Light;
    public bool MinimizeToTrayOnClose { get; set; } = true;

    [JsonIgnore]
    public bool HasPendingCameraDevices => DisabledCameraInstanceIds.Count > 0;

    [JsonIgnore]
    public bool IsAnyActive => MicBlocked || CameraAppAccessBlocked || HasPendingCameraDevices || TrackingBlocked || OriginalRegistryValues.Count > 0;

    [JsonIgnore]
    public bool IsFullShield => MicBlocked && CameraAppAccessBlocked && TrackingBlocked;

    public ShieldState Clone()
    {
        var clone = new ShieldState
        {
            Version = Version,
            MicBlocked = MicBlocked,
            CameraAppAccessBlocked = CameraAppAccessBlocked,
            CameraBlocked = CameraBlocked,
            TrackingBlocked = TrackingBlocked,
            Theme = Theme,
            MinimizeToTrayOnClose = MinimizeToTrayOnClose,
            DisabledCameraInstanceIds = new List<string>(DisabledCameraInstanceIds),
            DisabledCameraDevices = DisabledCameraDevices.ConvertAll(d => d.Clone()),
            OriginalRegistryValues = new Dictionary<string, RegistryValueBackup>(StringComparer.OrdinalIgnoreCase)
        };

        foreach (var pair in OriginalRegistryValues)
        {
            clone.OriginalRegistryValues[pair.Key] = new RegistryValueBackup
            {
                Existed = pair.Value.Existed,
                Kind = pair.Value.Kind,
                StringValue = pair.Value.StringValue,
                DWordValue = pair.Value.DWordValue
            };
        }

        return clone;
    }
}

public sealed class ManagedCameraDeviceRecord
{
    public string InstanceId { get; set; } = string.Empty;
    public string FriendlyName { get; set; } = string.Empty;
    public string? LastKnownStatus { get; set; }
    public int? LastRestoreExitCode { get; set; }
    public string? LastRestoreError { get; set; }
    public DateTimeOffset? DisabledAtUtc { get; set; }

    public ManagedCameraDeviceRecord Clone() => new()
    {
        InstanceId = InstanceId,
        FriendlyName = FriendlyName,
        LastKnownStatus = LastKnownStatus,
        LastRestoreExitCode = LastRestoreExitCode,
        LastRestoreError = LastRestoreError,
        DisabledAtUtc = DisabledAtUtc
    };
}

public sealed record StateLoadResult(
    ShieldState State,
    string? WarningMessage);

public sealed record CameraDeviceInfo(
    string InstanceId,
    string FriendlyName,
    string Status,
    bool IsManagedDisabled,
    string? ProblemCode = null,
    string? ProblemStatus = null,
    bool IsDisconnected = false,
    bool IsMissingFromSystem = false,
    int? LastRestoreExitCode = null,
    string? LastRestoreError = null);

public sealed record SystemSettingStatus(
    string Name,
    string Category,
    string RegistryPath,
    string ValueName,
    string CurrentValueDisplay,
    string? OriginalValueDisplay,
    bool IsProtected,
    string Description);

public sealed record SystemPrivacySnapshot(
    bool IsAdministrator,
    IReadOnlyList<SystemSettingStatus> Settings,
    IReadOnlyList<CameraDeviceInfo> ConnectedCameras,
    string? CameraEnumerationError,
    IReadOnlyList<CameraDeviceInfo>? MissingManagedCameras = null);

public sealed record OperationResult(
    bool Success,
    string ActionName,
    string Summary,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors,
    DateTimeOffset Timestamp,
    string? NextStep = null)
{
    public ActivityLevel Level =>
        !Success ? ActivityLevel.Error :
        Warnings.Count > 0 ? ActivityLevel.Warning :
        ActivityLevel.Success;
}

public sealed record ActivityEntry(
    DateTimeOffset Timestamp,
    ActivityLevel Level,
    string Action,
    string Details);

public sealed record CommandResult(int ExitCode, string Output, string Error);

