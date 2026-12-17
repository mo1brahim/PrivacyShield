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
    public void SaveAndLoad_RoundTripsUsbCameraIdsWithAmpersandAndMetadata()
    {
        const string usbCameraId = @"USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000";
        var store = new JsonStateStore(_statePath);
        var state = new ShieldState
        {
            MicBlocked = true,
            CameraAppAccessBlocked = false,
            TrackingBlocked = false,
            Theme = ThemePreference.Dark,
            MinimizeToTrayOnClose = false
        };
        state.DisabledCameraInstanceIds.Add(usbCameraId);
        state.DisabledCameraDevices.Add(new ManagedCameraDeviceRecord
        {
            InstanceId = usbCameraId,
            FriendlyName = "Integrated Webcam",
            LastKnownStatus = "Disabled",
            LastRestoreExitCode = 50,
            LastRestoreError = "Exit code 50"
        });
        state.OriginalRegistryValues["LocalMachine\\Test\\Value"] = new RegistryValueBackup
        {
            Existed = true,
            Kind = RegistryValueType.String,
            StringValue = "Prompt"
        };

        store.Save(state);
        string rawJson = File.ReadAllText(_statePath);
        Assert.Contains(usbCameraId.Replace("\\", "\\\\"), rawJson);

        StateLoadResult loaded = store.Load();

        Assert.Null(loaded.WarningMessage);
        Assert.True(loaded.State.MicBlocked);
        Assert.False(loaded.State.CameraAppAccessBlocked);
        Assert.True(loaded.State.CameraBlocked); // Pending hardware device keeps CameraBlocked synced
        Assert.True(loaded.State.HasPendingCameraDevices);
        Assert.False(loaded.State.TrackingBlocked);
        Assert.Equal(ThemePreference.Dark, loaded.State.Theme);
        Assert.False(loaded.State.MinimizeToTrayOnClose);
        Assert.Single(loaded.State.DisabledCameraInstanceIds);
        Assert.Equal(usbCameraId, loaded.State.DisabledCameraInstanceIds[0]);
        Assert.Single(loaded.State.DisabledCameraDevices);
        Assert.Equal("Integrated Webcam", loaded.State.DisabledCameraDevices[0].FriendlyName);
        Assert.Equal(50, loaded.State.DisabledCameraDevices[0].LastRestoreExitCode);
        Assert.Equal("Prompt", loaded.State.OriginalRegistryValues["LocalMachine\\Test\\Value"].StringValue);

        string[] tempFiles = Directory.GetFiles(_tempDir, "*.tmp");
        Assert.Empty(tempFiles);
    }

    [Fact]
    public void Load_LegacyV2StateWithCameraBlocked_MigratesAppAccessAndDeviceRecords()
    {
        File.WriteAllText(_statePath, """
        {
          "Version": 2,
          "MicBlocked": false,
          "CameraBlocked": true,
          "TrackingBlocked": false,
          "DisabledCameraInstanceIds": ["USB\\VID_0C45\u0026PID_671D\u0026MI_00\\6\u00264b9a392\u00260\u00260000"]
        }
        """);

        var store = new JsonStateStore(_statePath);
        StateLoadResult result = store.Load();

        Assert.Null(result.WarningMessage);
        Assert.Equal(ShieldState.CurrentVersion, result.State.Version);
        Assert.True(result.State.CameraAppAccessBlocked);
        Assert.True(result.State.CameraBlocked);
        Assert.Single(result.State.DisabledCameraInstanceIds);
        Assert.Equal(@"USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000", result.State.DisabledCameraInstanceIds[0]);
        Assert.Single(result.State.DisabledCameraDevices);
        Assert.Equal(@"USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000", result.State.DisabledCameraDevices[0].InstanceId);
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

