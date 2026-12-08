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
    public const int CurrentVersion = 2;

    public int Version { get; set; } = CurrentVersion;
    public bool MicBlocked { get; set; }
    public bool CameraBlocked { get; set; }
    public bool TrackingBlocked { get; set; }
    public List<string> DisabledCameraInstanceIds { get; set; } = new();
    public Dictionary<string, RegistryValueBackup> OriginalRegistryValues { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public ThemePreference Theme { get; set; } = ThemePreference.Light;
    public bool MinimizeToTrayOnClose { get; set; } = true;

    [JsonIgnore]
    public bool IsAnyActive => MicBlocked || CameraBlocked || TrackingBlocked;

    [JsonIgnore]
    public bool IsFullShield => MicBlocked && CameraBlocked && TrackingBlocked;

    public ShieldState Clone()
    {
        var clone = new ShieldState
        {
            Version = Version,
            MicBlocked = MicBlocked,
            CameraBlocked = CameraBlocked,
            TrackingBlocked = TrackingBlocked,
            Theme = Theme,
            MinimizeToTrayOnClose = MinimizeToTrayOnClose,
            DisabledCameraInstanceIds = new List<string>(DisabledCameraInstanceIds),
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

public sealed record StateLoadResult(
    ShieldState State,
    string? WarningMessage);

public sealed record CameraDeviceInfo(
    string InstanceId,
    string FriendlyName,
    string Status,
    bool IsManagedDisabled);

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
    string? CameraEnumerationError);

public sealed record OperationResult(
    bool Success,
    string ActionName,
    string Summary,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors,
    DateTimeOffset Timestamp)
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
