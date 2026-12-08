using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PrivacyShield;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private const string StartupRunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "PrivacyShield";

    private readonly NotifyIcon _trayIcon;
    private readonly ShieldState _state;
    private bool _isBusy;

    private readonly ToolStripMenuItem _toggleAllItem;
    private readonly ToolStripMenuItem _micItem;
    private readonly ToolStripMenuItem _camItem;
    private readonly ToolStripMenuItem _trackingItem;
    private readonly ToolStripMenuItem _startupItem;

    private Icon? _currentIcon;
    private MainForm? _mainForm;

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool DestroyIcon(IntPtr handle);

    public TrayApplicationContext()
    {
        _state = PrivacyController.LoadState();

        _toggleAllItem = new ToolStripMenuItem();
        _toggleAllItem.Click += async (_, _) => await ToggleAllAsync();

        _micItem = new ToolStripMenuItem("Block Microphone") { CheckOnClick = false };
        _micItem.Click += async (_, _) => await RunActionAsync(() =>
            PrivacyController.SetMicrophone(_state, !_state.MicBlocked));

        _camItem = new ToolStripMenuItem("Disable Camera") { CheckOnClick = false };
        _camItem.Click += async (_, _) => await RunActionAsync(() =>
            PrivacyController.SetCamera(_state, !_state.CameraBlocked));

        _trackingItem = new ToolStripMenuItem("Block Tracking & Telemetry") { CheckOnClick = false };
        _trackingItem.Click += async (_, _) => await RunActionAsync(() =>
            PrivacyController.SetTracking(_state, !_state.TrackingBlocked));

        _startupItem = new ToolStripMenuItem("Run at Windows Startup")
        {
            Checked = IsStartupEnabled()
        };
        _startupItem.Click += (_, _) => SetStartupEnabled(!_startupItem.Checked);

        var openItem = new ToolStripMenuItem("Open PrivacyShield");
        openItem.Click += (_, _) => ShowMainWindow();

        var exitItem = new ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => ExitApplication();

        var menu = new ContextMenuStrip();
        menu.Items.Add(openItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_toggleAllItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_micItem);
        menu.Items.Add(_camItem);
        menu.Items.Add(_trackingItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_startupItem);
        menu.Items.Add(exitItem);

        _trayIcon = new NotifyIcon
        {
            ContextMenuStrip = menu,
            Visible = true
        };

        _trayIcon.MouseClick += async (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowMainWindow();
            }
        };

        UpdateUi();
    }

    private async Task ToggleAllAsync()
    {
        bool targetBlock = !_state.IsAnyActive;
        if (!await RunActionAsync(() => PrivacyController.SetAll(_state, targetBlock)))
        {
            return;
        }

        string statusText = targetBlock
            ? "Privacy Shield enabled. Check Windows settings to confirm protection."
            : "Privacy Shield disabled. Windows access settings were set to Allow; previous custom settings are not restored.";

        _trayIcon.ShowBalloonTip(3000, "PrivacyShield", statusText, ToolTipIcon.Info);
    }

    private async Task<bool> RunActionAsync(Action action)
    {
        if (_isBusy)
        {
            return false;
        }

        _isBusy = true;
        SetControlsEnabled(false);

        try
        {
            await Task.Run(action);
            return true;
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                $"PrivacyShield could not complete the operation. Some settings may have been changed before the error occurred.\n\n{exception.Message}",
                "PrivacyShield",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return false;
        }
        finally
        {
            _isBusy = false;
            SetControlsEnabled(true);
            UpdateUi();
        }
    }

    private void SetControlsEnabled(bool enabled)
    {
        _toggleAllItem.Enabled = enabled;
        _micItem.Enabled = enabled;
        _camItem.Enabled = enabled;
        _trackingItem.Enabled = enabled;
        _startupItem.Enabled = enabled;
    }

    private void UpdateUi()
    {
        _micItem.Checked = _state.MicBlocked;
        _camItem.Checked = _state.CameraBlocked;
        _trackingItem.Checked = _state.TrackingBlocked;

        _toggleAllItem.Text = _state.IsAnyActive
            ? "Turn Off Privacy Shield (Set Access to Allow)"
            : "Turn On Privacy Shield (Block All)";

        _trayIcon.Text = _state.IsFullShield
            ? "PrivacyShield: Protection enabled"
            : _state.IsAnyActive
                ? "PrivacyShield: Partial protection"
                : "PrivacyShield: Protection disabled";

        var oldIcon = _currentIcon;
        _currentIcon = CreateShieldIcon(_state.IsAnyActive);
        _trayIcon.Icon = _currentIcon;

        if (oldIcon != null)
        {
            DestroyIcon(oldIcon.Handle);
            oldIcon.Dispose();
        }
    }

    private static Icon CreateShieldIcon(bool isProtected)
    {
        using var bmp = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bmp);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Color.Transparent);

        Color fillColor = isProtected
            ? Color.FromArgb(220, 38, 38)
            : Color.FromArgb(16, 185, 129);
        Color borderColor = isProtected
            ? Color.FromArgb(254, 202, 202)
            : Color.FromArgb(209, 250, 229);

        var shieldPoints = new[]
        {
            new PointF(16, 2),
            new PointF(28, 7),
            new PointF(26, 19),
            new PointF(16, 30),
            new PointF(6, 19),
            new PointF(4, 7)
        };

        using (var brush = new SolidBrush(fillColor))
        {
            graphics.FillPolygon(brush, shieldPoints);
        }

        using (var pen = new Pen(borderColor, 2f))
        {
            graphics.DrawPolygon(pen, shieldPoints);
        }

        using var symbolPen = new Pen(Color.White, 2.5f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        if (isProtected)
        {
            graphics.DrawLine(symbolPen, 11, 11, 21, 21);
            graphics.DrawLine(symbolPen, 21, 11, 11, 21);
        }
        else
        {
            graphics.DrawLines(symbolPen, new[]
            {
                new PointF(10, 16),
                new PointF(14, 20),
                new PointF(22, 11)
            });
        }

        IntPtr iconHandle = bmp.GetHicon();
        return Icon.FromHandle(iconHandle);
    }

    private static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupRunKey, writable: false);
        return key?.GetValue(AppName) != null;
    }

    private void ToggleStartup()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupRunKey, writable: true)
                ?? throw new InvalidOperationException("Could not open the Windows startup registry key.");

            if (IsStartupEnabled())
            {
                key.DeleteValue(AppName, throwOnMissingValue: false);
                _startupItem.Checked = false;
            }
            else
            {
                string executablePath = Application.ExecutablePath;
                key.SetValue(AppName, $"\"{executablePath}\"");
                _startupItem.Checked = true;
            }
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                $"Could not update the startup setting.\n\n{exception.Message}",
                "PrivacyShield",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private void ExitApplication()
    {
        _mainForm?.Close();\n        _mainForm?.Dispose();\n        _trayIcon.Visible = false;

        if (_currentIcon != null)
        {
            DestroyIcon(_currentIcon.Handle);
            _currentIcon.Dispose();
        }

        _trayIcon.Dispose();
        Application.Exit();
    }
}
