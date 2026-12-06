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
        _startupItem.Click += (_, _) => ToggleStartup();

        var exitItem = new ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => ExitApplication();

        var menu = new ContextMenuStrip();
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
                await ToggleAllAsync();
            }
        };

        UpdateUi();
    }

    private async Task ToggleAllAsync()
    {
        bool targetBlock = !_state.IsAnyActive;
        await RunActionAsync(() => PrivacyController.SetAll(_state, targetBlock));

        string statusText = targetBlock
            ? "Privacy Shield ON: Microphone, Camera, and Tracking are now blocked."
            : "Privacy Shield OFF: Devices and services restored.";

        _trayIcon.ShowBalloonTip(2000, "PrivacyShield", statusText,
            targetBlock ? ToolTipIcon.Info : ToolTipIcon.None);
    }

    private async Task RunActionAsync(Action action)
    {
        if (_isBusy) return;
        _isBusy = true;
        try
        {
            await Task.Run(action);
        }
        finally
        {
            _isBusy = false;
            UpdateUi();
        }
    }

    private void UpdateUi()
    {
        _micItem.Checked = _state.MicBlocked;
        _camItem.Checked = _state.CameraBlocked;
        _trackingItem.Checked = _state.TrackingBlocked;

        _toggleAllItem.Text = _state.IsAnyActive
            ? "Disable Privacy Shield (Restore All)"
            : "Enable Privacy Shield (Block All)";

        _trayIcon.Text = _state.IsFullShield
            ? "PrivacyShield: PROTECTED (Mic, Cam & Tracking Blocked)"
            : _state.IsAnyActive
                ? "PrivacyShield: PARTIAL PROTECTION"
                : "PrivacyShield: Normal Mode (Click to Lock)";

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
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        Color fillColor = isProtected ? Color.FromArgb(220, 38, 38) : Color.FromArgb(16, 185, 129);
        Color borderColor = isProtected ? Color.FromArgb(254, 202, 202) : Color.FromArgb(209, 250, 229);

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
            g.FillPolygon(brush, shieldPoints);
        }
        using (var pen = new Pen(borderColor, 2f))
        {
            g.DrawPolygon(pen, shieldPoints);
        }

        if (isProtected)
        {
            // Draw a small white lock/slash bar in the center
            using var whitePen = new Pen(Color.White, 2.5f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawLine(whitePen, 11, 11, 21, 21);
            g.DrawLine(whitePen, 21, 11, 11, 21);
        }
        else
        {
            // Draw a checkmark
            using var whitePen = new Pen(Color.White, 2.5f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            g.DrawLines(whitePen, new[]
            {
                new PointF(10, 16),
                new PointF(14, 20),
                new PointF(22, 11)
            });
        }

        IntPtr hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }

    private static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupRunKey, false);
        return key?.GetValue(AppName) != null;
    }

    private void ToggleStartup()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupRunKey, true);
        if (key == null) return;

        if (IsStartupEnabled())
        {
            key.DeleteValue(AppName, false);
            _startupItem.Checked = false;
        }
        else
        {
            string exePath = Application.ExecutablePath;
            key.SetValue(AppName, $"\"{exePath}\"");
            _startupItem.Checked = true;
        }
    }

    private void ExitApplication()
    {
        _trayIcon.Visible = false;
        if (_currentIcon != null)
        {
            DestroyIcon(_currentIcon.Handle);
            _currentIcon.Dispose();
        }
        _trayIcon.Dispose();
        Application.Exit();
    }
}
