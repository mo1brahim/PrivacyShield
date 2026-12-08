using System;
using System.Collections.Generic;
using PrivacyShield.Core.Models;

namespace PrivacyShield.Core.Services;

public static class CameraDeviceParser
{
    public static List<CameraDeviceInfo> ParsePnputilOutput(
        string output,
        IReadOnlyCollection<string>? managedDisabledIds = null)
    {
        var devices = new List<CameraDeviceInfo>();
        if (string.IsNullOrWhiteSpace(output))
        {
            return devices;
        }

        var disabledSet = managedDisabledIds != null
            ? new HashSet<string>(managedDisabledIds, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string? currentId = null;
        string? currentName = null;
        string? currentStatus = null;

        void FlushCurrent()
        {
            if (string.IsNullOrWhiteSpace(currentId))
            {
                return;
            }

            string friendly = !string.IsNullOrWhiteSpace(currentName)
                ? currentName
                : currentId;
            string status = !string.IsNullOrWhiteSpace(currentStatus)
                ? currentStatus
                : "Unknown";

            devices.Add(new CameraDeviceInfo(
                currentId,
                friendly,
                status,
                disabledSet.Contains(currentId)));

            currentId = null;
            currentName = null;
            currentStatus = null;
        }

        string[] lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.None);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line))
            {
                FlushCurrent();
                continue;
            }

            if (TryExtractField(line, "Instance ID:", out string? instanceId))
            {
                if (!string.IsNullOrWhiteSpace(currentId))
                {
                    FlushCurrent();
                }

                currentId = instanceId;
            }
            else if (TryExtractField(line, "Device Description:", out string? description) ||
                     TryExtractField(line, "Friendly Name:", out description))
            {
                currentName = description;
            }
            else if (TryExtractField(line, "Status:", out string? status))
            {
                currentStatus = status;
            }
        }

        FlushCurrent();
        return devices;
    }

    private static bool TryExtractField(string line, string prefix, out string? value)
    {
        if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = line[prefix.Length..].Trim();
            return !string.IsNullOrWhiteSpace(value);
        }

        value = null;
        return false;
    }
}
