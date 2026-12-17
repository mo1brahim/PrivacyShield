using System;
using System.IO;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;
using PrivacyShield.Core.Models;
using PrivacyShield.Core.Services;

namespace PrivacyShield;

internal sealed class WindowsRegistryService : IRegistryService
{
    private const string StartupRunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "PrivacyShield";

    public bool IsAdministrator()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public RegistrySnapshotValue ReadValue(
        RegistryHiveKind hive,
        string subKeyPath,
        string valueName,
        RegistryValueType expectedKind)
    {
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(MapHive(hive), RegistryView.Registry64);
            using RegistryKey? key = baseKey.OpenSubKey(subKeyPath, writable: false);
            if (key == null)
            {
                return new RegistrySnapshotValue(false, expectedKind, null);
            }

            object? raw = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (raw == null)
            {
                return new RegistrySnapshotValue(false, expectedKind, null);
            }

            RegistryValueKind actualKind = key.GetValueKind(valueName);
            RegistryValueType mappedKind = actualKind == RegistryValueKind.DWord
                ? RegistryValueType.DWord
                : RegistryValueType.String;

            return new RegistrySnapshotValue(true, mappedKind, raw);
        }
        catch (Exception exception) when (
            exception is UnauthorizedAccessException ||
            exception is SecurityException ||
            exception is IOException)
        {
            throw new InvalidOperationException(
                $"Could not read Windows registry value '{hive}\\{subKeyPath}\\{valueName}'.",
                exception);
        }
    }

    public void SetValue(
        RegistryHiveKind hive,
        string subKeyPath,
        string valueName,
        object value,
        RegistryValueType kind)
    {
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(MapHive(hive), RegistryView.Registry64);
            using RegistryKey key = baseKey.CreateSubKey(subKeyPath, writable: true)
                ?? throw new InvalidOperationException($"Could not open or create registry key '{subKeyPath}'.");

            RegistryValueKind winKind = kind == RegistryValueType.DWord
                ? RegistryValueKind.DWord
                : RegistryValueKind.String;

            key.SetValue(valueName, value, winKind);
        }
        catch (Exception exception) when (
            exception is UnauthorizedAccessException ||
            exception is SecurityException ||
            exception is IOException)
        {
            throw new InvalidOperationException(
                $"Could not update Windows registry value '{hive}\\{subKeyPath}\\{valueName}'.",
                exception);
        }
    }

    public void DeleteValue(RegistryHiveKind hive, string subKeyPath, string valueName)
    {
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(MapHive(hive), RegistryView.Registry64);
            using RegistryKey? key = baseKey.OpenSubKey(subKeyPath, writable: true);
            key?.DeleteValue(valueName, throwOnMissingValue: false);
        }
        catch (Exception exception) when (
            exception is UnauthorizedAccessException ||
            exception is SecurityException ||
            exception is IOException)
        {
            throw new InvalidOperationException(
                $"Could not delete Windows registry value '{hive}\\{subKeyPath}\\{valueName}'.",
                exception);
        }
    }

    public static bool IsStartupEnabled()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(StartupRunKey, writable: false);
        return key?.GetValue(AppName) != null;
    }

    public static bool RefreshStartupPath(string executablePath)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(StartupRunKey, writable: true);
        if (key == null)
        {
            return false;
        }

        string? command = key.GetValue(
            AppName,
            null,
            RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        if (string.IsNullOrWhiteSpace(command))
        {
            return false;
        }

        string configuredPath = ExtractExecutablePath(command);
        string currentPath = Path.GetFullPath(executablePath);
        if (string.Equals(
            Path.GetFullPath(configuredPath),
            currentPath,
            StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        key.SetValue(AppName, $"\\\"{currentPath}\\\"");
        return true;
    }

    private static string ExtractExecutablePath(string command)
    {
        string value = command.Trim();
        if (value.StartsWith("\\\"", StringComparison.Ordinal))
        {
            int endQuote = value.IndexOf('\\\"', 1);
            if (endQuote > 1)
            {
                return value[1..endQuote];
            }
        }

        int extension = value.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return extension >= 0 ? value[..(extension + 4)] : value;
    }

    public static void SetStartupEnabled(bool enabled, string executablePath)
    {
        using RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRunKey, writable: true)
            ?? throw new InvalidOperationException("Could not open the Windows startup registry key.");

        if (enabled)
        {
            key.SetValue(AppName, $"\"{executablePath}\"");
        }
        else
        {
            key.DeleteValue(AppName, throwOnMissingValue: false);
        }
    }

    private static RegistryHive MapHive(RegistryHiveKind hive) => hive switch
    {
        RegistryHiveKind.LocalMachine => RegistryHive.LocalMachine,
        RegistryHiveKind.CurrentUser => RegistryHive.CurrentUser,
        _ => throw new ArgumentOutOfRangeException(nameof(hive))
    };
}
