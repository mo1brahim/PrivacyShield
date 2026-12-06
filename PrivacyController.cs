using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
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
    private const int CommandTimeoutMilliseconds = 10000;

    public static ShieldState LoadState()
    {
        if (!File.Exists(StateFile))
        {
            return new ShieldState();
        }

        try
        {
            string json = File.ReadAllText(StateFile);
            return JsonSerializer.Deserialize<ShieldState>(json)
                ?? throw new InvalidDataException("The saved PrivacyShield state is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"The saved PrivacyShield state is invalid. It was not overwritten. File: {StateFile}",
                exception);
        }
    }

    public static void SaveState(ShieldState state)
    {
        Directory.CreateDirectory(StateDir);

        string temporaryFile = StateFile + ".tmp";
        string json = JsonSerializer.Serialize(
            state,
            new JsonSerializerOptions { WriteIndented = true });

        File.WriteAllText(temporaryFile, json);
        File.Move(temporaryFile, StateFile, overwrite: true);
    }

    public static void SetAll(ShieldState state, bool block)
    {
        SetMicrophone(state, block);
        SetCamera(state, block);
        SetTracking(state, block);
    }

    public static void SetMicrophone(ShieldState state, bool block)
    {
        string value = block ? "Deny" : "Allow";

        SetRegistryValue(RegistryHive.LocalMachine, $@"{ConsentBase}\microphone", "Value", value, RegistryValueKind.String);
        SetRegistryValue(RegistryHive.CurrentUser, $@"{ConsentBase}\microphone", "Value", value, RegistryValueKind.String);

        // Do not change endpoint mute state: it may have been set by the user
        // before PrivacyShield was launched and cannot safely be restored here.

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
            List<string> cameraIds = GetConnectedCameraInstanceIds();

            foreach (string id in cameraIds)
            {
                if (state.DisabledCameraInstanceIds.Contains(id))
                {
                    continue;
                }

                int exitCode = RunCommand("pnputil.exe", "/disable-device", id);
                if (exitCode != 0)
                {
                    throw new InvalidOperationException(
                        $"Windows could not disable camera device '{id}'. Exit code: {exitCode}. Some camera settings may already have changed.");
                }

                state.DisabledCameraInstanceIds.Add(id);
                SaveState(state);
            }
        }
        else
        {
            while (state.DisabledCameraInstanceIds.Count > 0)
            {
                string id = state.DisabledCameraInstanceIds[0];
                int exitCode = RunCommand("pnputil.exe", "/enable-device", id);
                if (exitCode != 0)
                {
                    throw new InvalidOperationException(
                        $"Windows could not re-enable camera device '{id}'. Exit code: {exitCode}. The device ID was kept for another restore attempt.");
                }

                state.DisabledCameraInstanceIds.RemoveAt(0);
                SaveState(state);
            }
        }

        state.CameraBlocked = block;
        SaveState(state);
    }

    public static void SetTracking(ShieldState state, bool block)
    {
        string locationValue = block ? "Deny" : "Allow";

        SetRegistryValue(RegistryHive.LocalMachine, $@"{ConsentBase}\location", "Value", locationValue, RegistryValueKind.String);
        SetRegistryValue(RegistryHive.CurrentUser, $@"{ConsentBase}\location", "Value", locationValue, RegistryValueKind.String);

        SetRegistryValue(
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo",
            "Enabled",
            block ? 0 : 1,
            RegistryValueKind.DWord);

        SetRegistryValue(
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\DataCollection",
            "AllowTelemetry",
            block ? 0 : 1,
            RegistryValueKind.DWord);

        SetRegistryValue(
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\System",
            "PublishUserActivities",
            block ? 0 : 1,
            RegistryValueKind.DWord);

        // Windows service startup settings are deliberately not modified.

        state.TrackingBlocked = block;
        SaveState(state);
    }

    private static List<string> GetConnectedCameraInstanceIds()
    {
        CommandResult result = RunCommandWithOutput(
            "pnputil.exe",
            "/enum-devices",
            "/class",
            "Camera",
            "/connected");

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Windows could not enumerate camera devices. {result.Error}");
        }

        var ids = new List<string>();

        foreach (string rawLine in result.Output.Split(
            new[] { '\r', '\n' },
            StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();

            if (line.StartsWith("Instance ID:", StringComparison.OrdinalIgnoreCase))
            {
                string id = line["Instance ID:".Length..].Trim();

                if (!string.IsNullOrWhiteSpace(id))
                {
                    ids.Add(id);
                }
            }
        }

        return ids;
    }

    private static int RunCommand(string fileName, params string[] arguments)
    {
        return RunCommandWithOutput(fileName, arguments).ExitCode;
    }

    private static CommandResult RunCommandWithOutput(string fileName, params string[] arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };

        foreach (string argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        try
        {
            process.Start();

            Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
            Task<string> errorTask = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(CommandTimeoutMilliseconds))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();

                throw new TimeoutException(
                    $"Command '{fileName}' exceeded the {CommandTimeoutMilliseconds / 1000}-second timeout.");
            }

            Task.WaitAll(outputTask, errorTask);

            return new CommandResult(
                process.ExitCode,
                outputTask.Result,
                errorTask.Result.Trim());
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            throw new InvalidOperationException(
                $"Could not start '{fileName}'. Make sure it is available on this version of Windows.",
                exception);
        }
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
            using var key = baseKey.CreateSubKey(subKeyPath, writable: true)
                ?? throw new InvalidOperationException($"Could not open registry key '{subKeyPath}'.");

            key.SetValue(valueName, value, kind);
        }
        catch (Exception exception) when (
            exception is UnauthorizedAccessException ||
            exception is System.Security.SecurityException ||
            exception is IOException)
        {
            throw new InvalidOperationException(
                $"Could not update the Windows registry value '{hive}\\{subKeyPath}\\{valueName}'.",
                exception);
        }
    }

    private sealed record CommandResult(int ExitCode, string Output, string Error);
}
