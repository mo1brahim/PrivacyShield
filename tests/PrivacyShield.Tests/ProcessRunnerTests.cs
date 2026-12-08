using System;
using System.Runtime.InteropServices;
using PrivacyShield.Core.Models;
using PrivacyShield.Core.Services;
using Xunit;

namespace PrivacyShield.Tests;

public sealed class ProcessRunnerTests
{
    [Fact]
    public void Run_MissingExecutable_ThrowsInvalidOperationException()
    {
        var runner = new ProcessRunner();
        Assert.Throws<InvalidOperationException>(() =>
            runner.Run("nonexistent_binary_xyz_12345", 2000));
    }

    [Fact]
    public void Run_CapturesStdoutAndExitCode()
    {
        var runner = new ProcessRunner();
        CommandResult result = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? runner.Run("cmd.exe", 5000, "/c", "echo hello-shield")
            : runner.Run("/bin/sh", 5000, "-c", "echo hello-shield");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("hello-shield", result.Output);
    }

    [Fact]
    public void Run_ExceedingTimeout_ThrowsTimeoutException()
    {
        var runner = new ProcessRunner();

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            Assert.Throws<TimeoutException>(() =>
                runner.Run("powershell.exe", 150, "-NoProfile", "-Command", "Start-Sleep -Seconds 5"));
        }
        else
        {
            Assert.Throws<TimeoutException>(() =>
                runner.Run("/bin/sleep", 150, "5"));
        }
    }
}
