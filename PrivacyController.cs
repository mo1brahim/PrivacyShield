using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace PrivacyShield;

internal sealed class ShieldState
{
    public bool MicBlocked { get; set; }
    public bool CameraBlocked { get; set; }
    public bool TrackingBlocked { get; set; }
    public List<string> DisabledCameraInstanceIds { get; set; } = new();

    public bool IsAnyActive => MicBlocked || CameraBlocked || TrackingBlocked;
    public bool IsFullShield => MicBlocked && CameraBlocked && TrackingBlocked;
}

internal static class PrivacyController
{
    private static readonly string StateDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PrivacyShield");

    private static readonly string StateFile = Path.Combine(StateDir, "state.json");

    private const string ConsentBase = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";

    public static ShieldState LoadState()
    {
        try
        {
            if (File.Exists(StateFile))
            {
                string json = File.ReadAllText(StateFile);
                return JsonSerializer.Deserialize<ShieldState>(json) ?? new ShieldState();
            }
        }
        catch
        {
            // Return default state if corrupted
        }
        return new ShieldState();
    }

    public static void SaveState(ShieldState state)
    {
        try
        {
            Directory.CreateDirectory(StateDir);
            string json = JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(StateFile, json);
        }
        catch
        {
            // Ignore persistence errors
        }
    }

    public static void SetAll(ShieldState state, bool block)
    {
        SetMicrophone(state, block);
        SetCamera(state, block);
        SetTracking(state, block);
        SaveState(state);
    }

    public static void SetMicrophone(ShieldState state, bool block)
    {
        string value = block ? "Deny" : "Allow";
        SetRegistryValue(RegistryHive.LocalMachine, $@"{ConsentBase}\microphone", "Value", value, RegistryValueKind.String);
        SetRegistryValue(RegistryHive.CurrentUser, $@"{ConsentBase}\microphone", "Value", value, RegistryValueKind.String);
        AudioHelper.SetAllMicrophonesMuted(block);

        state.MicBlocked = block;
        SaveState(state);
    }

    public static void SetCamera(ShieldState state, bool block)
    {
        string value = block ? "Deny" : "Allow";
        SetRegistryValue(RegistryHive.LocalMachine, $@"{ConsentBase}\webcam", "Value", value, RegistryValueKind.String);
        SetRegistryValue(RegistryHive.CurrentUser, $@"{ConsentBase}\webcam", "Value", value, RegistryValueKind.String);

        if (block)
        {
            var cameraIds = GetConnectedCameraInstanceIds();
            foreach (string id in cameraIds)
            {
                if (RunPnpUtil($"/disable-device \"{id}\""))
                {
                    if (!state.DisabledCameraInstanceIds.Contains(id))
                    {
                        state.DisabledCameraInstanceIds.Add(id);
                    }
                }
            }
        }
        else
        {
            foreach (string id in state.DisabledCameraInstanceIds)
            {
                RunPnpUtil($"/enable-device \"{id}\"");
            }
            state.DisabledCameraInstanceIds.Clear();
        }

        state.CameraBlocked = block;
        SaveState(state);
    }

    public static void SetTracking(ShieldState state, bool block)
    {
        // 1. Location access
        string locValue = block ? "Deny" : "Allow";
        SetRegistryValue(RegistryHive.LocalMachine, $@"{ConsentBase}\location", "Value", locValue, RegistryValueKind.String);
        SetRegistryValue(RegistryHive.CurrentUser, $@"{ConsentBase}\location", "Value", locValue, RegistryValueKind.String);

        // 2. Advertising ID
        SetRegistryValue(
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo",
            "Enabled",
            block ? 0 : 1,
            RegistryValueKind.DWord);

        // 3. Windows Telemetry Policy
        SetRegistryValue(
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\DataCollection",
            "AllowTelemetry",
            block ? 0 : 1,
            RegistryValueKind.DWord);

        // 4. Activity History Publishing
        SetRegistryValue(
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\System",
            "PublishUserActivities",
            block ? 0 : 1,
            RegistryValueKind.DWord);

        // 5. Telemetry & Geolocation Services
        string[] services = { "DiagTrack", "dmwappushservice", "lfsvc" };
        foreach (string svc in services)
        {
            if (block)
            {
                RunCommand("sc.exe", $"stop {svc}");
                RunCommand("sc.exe", $"config {svc} start= disabled");
            }
            else
            {
                RunCommand("sc.exe", $"config {svc} start= demand");
                if (svc == "DiagTrack")
                {
                    RunCommand("sc.exe", $"start {svc}");
                }
            }
        }

        state.TrackingBlocked = block;
        SaveState(state);
    }

    private static List<string> GetConnectedCameraInstanceIds()
    {
        var ids = new List<string>();
        try
        {
            string output = RunCommandWithOutput("pnputil.exe", "/enum-devices /class Camera /connected");
            foreach (string rawLine in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = rawLine.Trim();
                if (line.StartsWith("Instance ID:", StringComparison.OrdinalIgnoreCase))
                {
                    string id = line.Substring("Instance ID:".Length).Trim();
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        ids.Add(id);
                    }
                }
            }
        }
        catch
        {
            // Ignore enumeration errors
        }
        return ids;
    }

    private static bool RunPnpUtil(string arguments)
    {
        return RunCommand("pnputil.exe", arguments) == 0;
    }

    private static int RunCommand(string fileName, string arguments)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            process.Start();
            process.WaitForExit(5000);
            return process.ExitCode;
        }
        catch
        {
            return -1;
        }
    }

    private static string RunCommandWithOutput(string fileName, string arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.Start();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit(5000);
        return output;
    }

    private static void SetRegistryValue(
        RegistryHive hive,
        string subKeyPath,
        string valueName,
        object value,
        RegistryValueKind kind)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = baseKey.CreateSubKey(subKeyPath, writable: true);
            key?.SetValue(valueName, value, kind);
        }
        catch
        {
            // Ignore if key is restricted
        }
    }
}
