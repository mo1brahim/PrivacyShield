using PrivacyShield.Core.Services;
using Xunit;

namespace PrivacyShield.Tests;

public sealed class CameraDeviceParserTests
{
    [Fact]
    public void ParsePnputilOutput_MultipleDevices_ExtractsAllFields()
    {
        const string sampleOutput = """
            Microsoft PnP Utility

            Instance ID:                USB\VID_046D&PID_082D&MI_00\6&12345&0&0000
            Device Description:         HD Pro Webcam C920
            Class Name:                 Camera
            Status:                     Started

            Instance ID:                USB\VID_5986&PID_2115&MI_00\6&99999&0&0000
            Device Description:         Integrated Camera
            Class Name:                 Camera
            Status:                     Disabled
            """;

        var devices = CameraDeviceParser.ParsePnputilOutput(
            sampleOutput,
            new[] { @"USB\VID_5986&PID_2115&MI_00\6&99999&0&0000" });

        Assert.Equal(2, devices.Count);

        Assert.Equal("HD Pro Webcam C920", devices[0].FriendlyName);
        Assert.Equal("Started", devices[0].Status);
        Assert.False(devices[0].IsManagedDisabled);

        Assert.Equal("Integrated Camera", devices[1].FriendlyName);
        Assert.Equal("Disabled", devices[1].Status);
        Assert.True(devices[1].IsManagedDisabled);
    }

    [Fact]
    public void ParsePnputilOutput_Empty_ReturnsEmptyList()
    {
        var devices = CameraDeviceParser.ParsePnputilOutput(string.Empty);
        Assert.Empty(devices);
    }
}
