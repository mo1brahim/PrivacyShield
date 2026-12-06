using System;
using System.Threading;
using System.Windows.Forms;

namespace PrivacyShield;

internal static class Program
{
    private const string MutexName = @"Global\PrivacyShield_SingleInstance_Mutex";

    [STAThread]
    static void Main()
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
        Application.Run(new TrayApplicationContext());
    }
}
