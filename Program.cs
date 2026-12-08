using System;
using System.Threading;
using System.Windows.Forms;

namespace PrivacyShield;

internal static class Program
{
    private const string MutexName = @"Global\PrivacyShield_SingleInstance_Mutex";
    private const string ShowWindowEventName = @"Global\PrivacyShield_ShowWindow_Event";

    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                using var existingEvent = EventWaitHandle.OpenExisting(ShowWindowEventName);
                existingEvent.Set();
                return;
            }
            catch
            {
                MessageBox.Show(
                    "PrivacyShield is already running. Check the Windows system tray.",
                    "PrivacyShield",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        ApplicationConfiguration.Initialize();

        using var showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);

        try
        {
            using var applicationContext = new TrayApplicationContext(showWindowEvent);
            Application.Run(applicationContext);
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                $"PrivacyShield could not start.\n\n{exception.Message}",
                "PrivacyShield",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
