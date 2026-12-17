using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using PrivacyShield.Core.Models;

namespace PrivacyShield.Core.Services;

public sealed class JsonStateStore : IStateStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public string StateFilePath { get; }

    public JsonStateStore(string? customStateFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(customStateFilePath))
        {
            StateFilePath = customStateFilePath;
        }
        else
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            StateFilePath = Path.Combine(appData, "PrivacyShield", "state.json");
        }
    }

    public StateLoadResult Load()
    {
        if (!File.Exists(StateFilePath))
        {
            return new StateLoadResult(new ShieldState(), null);
        }

        try
        {
            string json = File.ReadAllText(StateFilePath);
            if (string.IsNullOrWhiteSpace(json))
            {
                string backupPath = BackupCorruptedFile();
                return new StateLoadResult(
                    new ShieldState(),
                    $"Saved state file was empty and was backed up to '{Path.GetFileName(backupPath)}'. Started with default state.");
            }

            ShieldState? parsed = JsonSerializer.Deserialize<ShieldState>(json, SerializerOptions);
            if (parsed == null)
            {
                string backupPath = BackupCorruptedFile();
                return new StateLoadResult(
                    new ShieldState(),
                    $"Saved state file could not be parsed and was backed up to '{Path.GetFileName(backupPath)}'.");
            }

            SanitizeAndMigrate(parsed);
            return new StateLoadResult(parsed, null);
        }
        catch (Exception exception) when (exception is JsonException || exception is InvalidDataException)
        {
            string backupPath = BackupCorruptedFile();
            return new StateLoadResult(
                new ShieldState(),
                $"Saved state file was corrupted ({exception.Message}) and was backed up to '{Path.GetFileName(backupPath)}'.");
        }
    }

    public void Save(ShieldState state)
    {
        if (state == null)
        {
            throw new ArgumentNullException(nameof(state));
        }

        SanitizeAndMigrate(state);

        string? directory = Path.GetDirectoryName(StateFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temporaryFile = $"{StateFilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            string json = JsonSerializer.Serialize(state, SerializerOptions);
            File.WriteAllText(temporaryFile, json);
            File.Move(temporaryFile, StateFilePath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(temporaryFile))
                {
                    File.Delete(temporaryFile);
                }
            }
            catch
            {
                // Ignore temp cleanup errors
            }

            throw;
        }
    }

    private string BackupCorruptedFile()
    {
        string backupPath = $"{StateFilePath}.corrupt.{DateTime.UtcNow:yyyyMMddHHmmss}";
        try
        {
            File.Copy(StateFilePath, backupPath, overwrite: true);
        }
        catch
        {
            // Best-effort backup
        }

        return backupPath;
    }

    private static void SanitizeAndMigrate(ShieldState state)
    {
        if (state.Version < 3 && state.CameraBlocked && !state.CameraAppAccessBlocked)
        {
            state.CameraAppAccessBlocked = true;
        }

        var deviceRecords = new Dictionary<string, ManagedCameraDeviceRecord>(StringComparer.OrdinalIgnoreCase);
        if (state.DisabledCameraDevices != null)
        {
            foreach (ManagedCameraDeviceRecord record in state.DisabledCameraDevices)
            {
                if (record == null || string.IsNullOrWhiteSpace(record.InstanceId))
                {
                    continue;
                }

                string trimmedId = record.InstanceId.Trim();
                record.InstanceId = trimmedId;
                if (string.IsNullOrWhiteSpace(record.FriendlyName))
                {
                    record.FriendlyName = trimmedId;
                }

                deviceRecords[trimmedId] = record;
            }
        }

        var sanitizedIds = new List<string>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string rawId in (state.DisabledCameraInstanceIds ?? new List<string>())
            .Concat(deviceRecords.Keys))
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                continue;
            }

            string trimmedId = rawId.Trim();
            if (!seenIds.Add(trimmedId))
            {
                continue;
            }

            sanitizedIds.Add(trimmedId);
            if (!deviceRecords.ContainsKey(trimmedId))
            {
                deviceRecords[trimmedId] = new ManagedCameraDeviceRecord
                {
                    InstanceId = trimmedId,
                    FriendlyName = trimmedId
                };
            }
        }

        state.DisabledCameraInstanceIds = sanitizedIds;
        state.DisabledCameraDevices = sanitizedIds
            .Select(id => deviceRecords[id])
            .ToList();

        state.CameraBlocked = state.CameraAppAccessBlocked || state.DisabledCameraInstanceIds.Count > 0;

        var sanitizedBackups = new Dictionary<string, RegistryValueBackup>(StringComparer.OrdinalIgnoreCase);
        if (state.OriginalRegistryValues != null)
        {
            foreach (var pair in state.OriginalRegistryValues)
            {
                if (!string.IsNullOrWhiteSpace(pair.Key) && pair.Value != null)
                {
                    sanitizedBackups[pair.Key.Trim()] = pair.Value;
                }
            }
        }

        state.OriginalRegistryValues = sanitizedBackups;

        if (!Enum.IsDefined(typeof(ThemePreference), state.Theme))
        {
            state.Theme = ThemePreference.Light;
        }

        if (state.Version < ShieldState.CurrentVersion)
        {
            state.Version = ShieldState.CurrentVersion;
        }
    }
}

