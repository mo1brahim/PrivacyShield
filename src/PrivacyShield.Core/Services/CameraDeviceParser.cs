using System;
using System.Collections.Generic;
using System.Linq;
using PrivacyShield.Core.Models;

namespace PrivacyShield.Core.Services;

public static class CameraDeviceParser
{
    public static List<CameraDeviceInfo> ParsePnputilOutput(
        string output,
        IReadOnlyCollection<string>? managedDisabledIds = null,
        IReadOnlyCollection<ManagedCameraDeviceRecord>? managedRecords = null)
    {
        var devices = new List<CameraDeviceInfo>();
        if (string.IsNullOrWhiteSpace(output))
        {
            return devices;
        }

        var disabledSet = managedDisabledIds != null
            ? new HashSet<string>(managedDisabledIds, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var recordsById = new Dictionary<string, ManagedCameraDeviceRecord>(StringComparer.OrdinalIgnoreCase);
        if (managedRecords != null)
        {
            foreach (ManagedCameraDeviceRecord record in managedRecords)
            {
                if (!string.IsNullOrWhiteSpace(record.InstanceId))
                {
                    recordsById[record.InstanceId.Trim()] = record;
                    disabledSet.Add(record.InstanceId.Trim());
                }
            }
        }

        string? instanceId = null;
        string? friendlyName = null;
        string? status = null;
        string? problemCode = null;
        string? problemStatus = null;

        void AddDevice()
        {
            if (string.IsNullOrWhiteSpace(instanceId))
            {
                return;
            }

            string normalizedStatus = string.IsNullOrWhiteSpace(status) ? "Unknown" : status;
            bool isDisconnected = string.Equals(normalizedStatus, "Disconnected", StringComparison.OrdinalIgnoreCase);
            bool isManaged = disabledSet.Contains(instanceId);
            recordsById.TryGetValue(instanceId, out ManagedCameraDeviceRecord? record);

            devices.Add(new CameraDeviceInfo(
                instanceId,
                string.IsNullOrWhiteSpace(friendlyName) ? instanceId : friendlyName,
                normalizedStatus,
                isManaged,
                problemCode,
                problemStatus,
                isDisconnected,
                IsMissingFromSystem: false,
                LastRestoreExitCode: record?.LastRestoreExitCode,
                LastRestoreError: record?.LastRestoreError));

            instanceId = null;
            friendlyName = null;
            status = null;
            problemCode = null;
            problemStatus = null;
        }

        foreach (string rawLine in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (TryExtractField(line, "Instance ID:", out string value))
            {
                AddDevice();
                // Preserve exact Instance ID characters such as &, \, and MI_00.
                instanceId = value;
                continue;
            }

            if (instanceId == null)
            {
                continue;
            }

            if (TryExtractField(line, "Device Description:", out value) ||
                TryExtractField(line, "Friendly Name:", out value))
            {
                friendlyName = value;
            }
            else if (TryExtractField(line, "Status:", out value))
            {
                status = value;
            }
            else if (TryExtractField(line, "Problem Code:", out value))
            {
                problemCode = value;
            }
            else if (TryExtractField(line, "Problem Status:", out value))
            {
                problemStatus = value;
            }
        }

        AddDevice();
        return devices;
    }

    public static string FormatPnputilOutput(CommandResult result)
    {
        var lines = new List<string>();

        void CollectLines(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            foreach (string raw in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = raw.Trim();
                if (string.IsNullOrWhiteSpace(trimmed))
                {
                    continue;
                }

                if (string.Equals(trimmed, "Microsoft PnP Utility", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!lines.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                {
                    lines.Add(trimmed);
                }
            }
        }

        CollectLines(result.Error);
        CollectLines(result.Output);

        return lines.Count > 0 ? string.Join(" ", lines) : string.Empty;
    }

    public static string DescribePnputilExitCode(int exitCode) => exitCode switch
    {
        0 => "Success",
        5 => "Access denied (Administrator privileges required)",
        50 => "The request is not supported by Windows or the device driver (ERROR_NOT_SUPPORTED)",
        259 => "No matching device was found (ERROR_NO_MORE_ITEMS)",
        3010 => "A system restart is required to complete the operation (ERROR_SUCCESS_REBOOT_REQUIRED)",
        _ => $"Windows PnP Utility returned exit code {exitCode}"
    };

    private static bool TryExtractField(string line, string prefix, out string value)
    {
        if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = line[prefix.Length..].Trim();
            return value.Length > 0;
        }

        value = string.Empty;
        return false;
    }
}

