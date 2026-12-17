using PrivacyShield.Core.Models;
using PrivacyShield.Core.Services;
using Xunit;

namespace PrivacyShield.Tests;

public sealed class CameraDeviceParserTests
{
    [Fact]
    public void ParsePnputilOutput_MultipleDevices_ExtractsAllFieldsAndPreservesExactUsbIds()
    {
        const string sampleOutput = """
            Microsoft PnP Utility

            Instance ID:                USB\VID_046D&PID_082D&MI_00\6&12345&0&0000
            Device Description:         HD Pro Webcam C920
            Class Name:                 Camera
            Status:                     Started

            Instance ID:                USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000
            Device Description:         Integrated Webcam
            Class Name:                 Camera
            Status:                     Disabled
            Problem Code:               22 (0x16) [CM_PROB_DISABLED]
            Problem Status:             0xC00000BB
            """;

        const string managedId = @"USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000";
        var devices = CameraDeviceParser.ParsePnputilOutput(
            sampleOutput,
            new[] { managedId },
            new[]
            {
                new ManagedCameraDeviceRecord
                {
                    InstanceId = managedId,
                    FriendlyName = "Integrated Webcam",
                    LastRestoreExitCode = 50
                }
            });

        Assert.Equal(2, devices.Count);

        Assert.Equal(@"USB\VID_046D&PID_082D&MI_00\6&12345&0&0000", devices[0].InstanceId);
        Assert.Equal("HD Pro Webcam C920", devices[0].FriendlyName);
        Assert.Equal("Started", devices[0].Status);
        Assert.False(devices[0].IsManagedDisabled);

        Assert.Equal(managedId, devices[1].InstanceId);
        Assert.Equal("Integrated Webcam", devices[1].FriendlyName);
        Assert.Equal("Disabled", devices[1].Status);
        Assert.True(devices[1].IsManagedDisabled);
        Assert.Equal("22 (0x16) [CM_PROB_DISABLED]", devices[1].ProblemCode);
        Assert.Equal(50, devices[1].LastRestoreExitCode);
    }

    [Fact]
    public void ParsePnputilOutput_DisconnectedDevice_SetsIsDisconnected()
    {
        const string sampleOutput = """
            Microsoft PnP Utility

            Instance ID:                USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000
            Device Description:         Integrated Webcam
            Status:                     Disconnected
            """;

        var devices = CameraDeviceParser.ParsePnputilOutput(sampleOutput);

        Assert.Single(devices);
        Assert.Equal(@"USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000", devices[0].InstanceId);
        Assert.True(devices[0].IsDisconnected);
    }

    [Fact]
    public void FormatPnputilOutput_StripsHeaderBannerAndPreservesWindowsErrorLines()
    {
        var result = new CommandResult(
            50,
            """
            Microsoft PnP Utility

            Failed to enable device:  USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000
            Device is already enabled.

            This command is not supported on this OS product.
            """,
            string.Empty);

        string formatted = CameraDeviceParser.FormatPnputilOutput(result);

        Assert.DoesNotContain("Microsoft PnP Utility", formatted);
        Assert.Contains("Failed to enable device:", formatted);
        Assert.Contains(@"USB\VID_0C45&PID_671D&MI_00\6&4b9a392&0&0000", formatted);
        Assert.Contains("This command is not supported on this OS product.", formatted);
    }

    [Fact]
    public void ParsePnputilOutput_Empty_ReturnsEmptyList()
    {
        var devices = CameraDeviceParser.ParsePnputilOutput(string.Empty);
        Assert.Empty(devices);
    }
}

