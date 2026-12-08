using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using PrivacyShield.Core.Models;

namespace PrivacyShield.Core.Services;

public sealed class ProcessRunner : IProcessRunner
{
    public CommandResult Run(string fileName, int timeoutMilliseconds, params string[] arguments)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("Executable name cannot be empty.", nameof(fileName));
        }

        if (timeoutMilliseconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds), "Timeout must be positive.");
        }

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

            if (!process.WaitForExit(timeoutMilliseconds))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit();
                }
                catch
                {
                    // Best-effort cleanup after timeout
                }

                throw new TimeoutException(
                    $"Command '{fileName}' exceeded the {Math.Max(1, timeoutMilliseconds / 1000)}-second timeout.");
            }

            Task.WaitAll(outputTask, errorTask);

            return new CommandResult(
                process.ExitCode,
                outputTask.Result,
                errorTask.Result.Trim());
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException(
                $"Could not start '{fileName}'. Make sure it is available on this version of Windows.",
                exception);
        }
    }
}
