using System;
using System.Threading;
using System.Windows.Forms;

namespace PrivacyShield;

internal static class Program
{
    private const string MutexName = @"Global\PrivacyShield_SingleInstance_Mutex";

    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                "PrivacyShield is already running in the system tray.",
                "PrivacyShield",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        try
        {
            var applicationContext = new TrayApplicationContext();
            applicationContext.ShowMainWindow();
            Application.Run(applicationContext);
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                $"PrivacyShield could not start. No new protection changes were requested.\n\n{exception.Message}",
                "PrivacyShield",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
