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

        string? instanceId = null;
        string? friendlyName = null;
        string? status = null;

        void AddDevice()
        {
            if (string.IsNullOrWhiteSpace(instanceId))
            {
                return;
            }

            devices.Add(new CameraDeviceInfo(
                instanceId,
                string.IsNullOrWhiteSpace(friendlyName) ? instanceId : friendlyName,
                string.IsNullOrWhiteSpace(status) ? "Unknown" : status,
                disabledSet.Contains(instanceId)));

            instanceId = null;
            friendlyName = null;
            status = null;
        }

        foreach (string rawLine in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (TryExtractField(line, "Instance ID:", out string value))
            {
                AddDevice();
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
        }

        AddDevice();
        return devices;
    }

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
