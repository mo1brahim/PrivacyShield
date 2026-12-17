using System;
using System.Collections.Generic;
using System.IO;
using PrivacyShield.Core.Models;
using PrivacyShield.Core.Services;

namespace PrivacyShield.Tests;

internal sealed class FakeRegistryService : IRegistryService
{
    private readonly Dictionary<string, (RegistryValueType Kind, object Value)> _store =
        new(StringComparer.OrdinalIgnoreCase);

    public bool IsAdmin { get; set; } = true;
    public HashSet<string> FailOnReadKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> FailOnSetKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> FailOnDeleteKeys { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static string KeyOf(RegistryHiveKind hive, string subKeyPath, string valueName) =>
        $"{hive}\\{subKeyPath}\\{valueName}";

    public void Seed(RegistryHiveKind hive, string subKeyPath, string valueName, object value, RegistryValueType kind)
    {
        _store[KeyOf(hive, subKeyPath, valueName)] = (kind, value);
    }

    public bool TryGetRaw(RegistryHiveKind hive, string subKeyPath, string valueName, out object? value, out RegistryValueType kind)
    {
        if (_store.TryGetValue(KeyOf(hive, subKeyPath, valueName), out var entry))
        {
            value = entry.Value;
            kind = entry.Kind;
            return true;
        }

        value = null;
        kind = RegistryValueType.String;
        return false;
    }

    public bool IsAdministrator() => IsAdmin;

    public RegistrySnapshotValue ReadValue(RegistryHiveKind hive, string subKeyPath, string valueName, RegistryValueType expectedKind)
    {
        string key = KeyOf(hive, subKeyPath, valueName);
        if (FailOnReadKeys.Contains(key))
        {
            throw new InvalidOperationException($"Simulated registry read failure for {key}");
        }

        if (_store.TryGetValue(KeyOf(hive, subKeyPath, valueName), out var entry))
        {
            return new RegistrySnapshotValue(true, entry.Kind, entry.Value);
        }

        return new RegistrySnapshotValue(false, expectedKind, null);
    }

    public void SetValue(RegistryHiveKind hive, string subKeyPath, string valueName, object value, RegistryValueType kind)
    {
        string key = KeyOf(hive, subKeyPath, valueName);
        if (FailOnSetKeys.Contains(key))
        {
            throw new InvalidOperationException($"Simulated registry write failure for {key}");
        }

        _store[key] = (kind, value);
    }

    public void DeleteValue(RegistryHiveKind hive, string subKeyPath, string valueName)
    {
        string key = KeyOf(hive, subKeyPath, valueName);
        if (FailOnDeleteKeys.Contains(key))
        {
            throw new InvalidOperationException($"Simulated registry delete failure for {key}");
        }

        _store.Remove(key);
    }
}

internal sealed class FakeProcessRunner : IProcessRunner
{
    public List<(string FileName, string[] Args)> Invocations { get; } = new();
    public Func<string, int, string[], CommandResult>? Handler { get; set; }

    public CommandResult Run(string fileName, int timeoutMilliseconds, params string[] arguments)
    {
        Invocations.Add((fileName, arguments));
        if (Handler != null)
        {
            return Handler(fileName, timeoutMilliseconds, arguments);
        }

        return new CommandResult(0, string.Empty, string.Empty);
    }
}

internal sealed class ConfigurableStateStore : IStateStore
{
    private readonly IStateStore _inner;

    public ConfigurableStateStore(IStateStore inner)
    {
        _inner = inner;
    }

    public bool FailOnSave { get; set; }

    public string StateFilePath => _inner.StateFilePath;

    public StateLoadResult Load() => _inner.Load();

    public void Save(ShieldState state)
    {
        if (FailOnSave)
        {
            throw new IOException("Simulated state persistence failure.");
        }

        _inner.Save(state);
    }
}

