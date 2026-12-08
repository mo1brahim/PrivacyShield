using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using PrivacyShield.Core.Models;

namespace PrivacyShield.Core.Services;

public sealed class JsonStateStore : IStateStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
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
        state.DisabledCameraInstanceIds = (state.DisabledCameraInstanceIds ?? new List<string>())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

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
