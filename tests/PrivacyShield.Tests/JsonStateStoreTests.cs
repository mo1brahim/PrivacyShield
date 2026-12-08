using System;
using System.IO;
using System.Linq;
using PrivacyShield.Core.Models;
using PrivacyShield.Core.Services;
using Xunit;

namespace PrivacyShield.Tests;

public sealed class JsonStateStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _statePath;

    public JsonStateStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "PrivacyShieldTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _statePath = Path.Combine(_tempDir, "state.json");
    }

    [Fact]
    public void Load_WhenFileMissing_ReturnsDefaultStateWithoutWarning()
    {
        var store = new JsonStateStore(_statePath);
        StateLoadResult result = store.Load();

        Assert.Null(result.WarningMessage);
        Assert.False(result.State.MicBlocked);
        Assert.False(result.State.CameraBlocked);
        Assert.False(result.State.TrackingBlocked);
        Assert.Equal(ShieldState.CurrentVersion, result.State.Version);
        Assert.True(result.State.MinimizeToTrayOnClose);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsStateAndCleansTempFiles()
    {
        var store = new JsonStateStore(_statePath);
        var state = new ShieldState
        {
            MicBlocked = true,
            CameraBlocked = true,
            TrackingBlocked = false,
            Theme = ThemePreference.Dark,
            MinimizeToTrayOnClose = false
        };
        state.DisabledCameraInstanceIds.Add("USB\\VID_01");
        state.OriginalRegistryValues["LocalMachine\\Test\\Value"] = new RegistryValueBackup
        {
            Existed = true,
            Kind = RegistryValueType.String,
            StringValue = "Prompt"
        };

        store.Save(state);
        StateLoadResult loaded = store.Load();

        Assert.Null(loaded.WarningMessage);
        Assert.True(loaded.State.MicBlocked);
        Assert.True(loaded.State.CameraBlocked);
        Assert.False(loaded.State.TrackingBlocked);
        Assert.Equal(ThemePreference.Dark, loaded.State.Theme);
        Assert.False(loaded.State.MinimizeToTrayOnClose);
        Assert.Single(loaded.State.DisabledCameraInstanceIds);
        Assert.Equal("Prompt", loaded.State.OriginalRegistryValues["LocalMachine\\Test\\Value"].StringValue);

        string[] tempFiles = Directory.GetFiles(_tempDir, "*.tmp");
        Assert.Empty(tempFiles);
    }

    [Fact]
    public void Load_WhenCorruptedJson_BacksUpFileAndReturnsFreshStateWithWarning()
    {
        File.WriteAllText(_statePath, "{ invalid json !!!");
        var store = new JsonStateStore(_statePath);

        StateLoadResult result = store.Load();

        Assert.NotNull(result.WarningMessage);
        Assert.False(result.State.IsAnyActive);
        string[] backups = Directory.GetFiles(_tempDir, "state.json.corrupt.*");
        Assert.Single(backups);
    }

    [Fact]
    public void Load_WhenEmptyFile_BacksUpFileAndReturnsWarning()
    {
        File.WriteAllText(_statePath, "   \r\n ");
        var store = new JsonStateStore(_statePath);

        StateLoadResult result = store.Load();

        Assert.NotNull(result.WarningMessage);
        string[] backups = Directory.GetFiles(_tempDir, "state.json.corrupt.*");
        Assert.Single(backups);
    }

    [Fact]
    public void Load_LegacyV1State_MigratesAndDeduplicatesIds()
    {
        File.WriteAllText(_statePath, """
        {
          "MicBlocked": true,
          "CameraBlocked": false,
          "TrackingBlocked": true,
          "DisabledCameraInstanceIds": ["  CAM1 ", "cam1", "", "CAM2"]
        }
        """);

        var store = new JsonStateStore(_statePath);
        StateLoadResult result = store.Load();

        Assert.Null(result.WarningMessage);
        Assert.Equal(ShieldState.CurrentVersion, result.State.Version);
        Assert.True(result.State.MicBlocked);
        Assert.True(result.State.TrackingBlocked);
        Assert.Equal(2, result.State.DisabledCameraInstanceIds.Count);
        Assert.Contains("CAM1", result.State.DisabledCameraInstanceIds);
        Assert.Contains("CAM2", result.State.DisabledCameraInstanceIds);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }
}
