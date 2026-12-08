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
    private readonly ToolStripMenuItem _toggleAllItem;
    private readonly ToolStripMenuItem _micItem;
    private readonly ToolStripMenuItem _camItem;
    private readonly ToolStripMenuItem _trackingItem;
    private readonly ToolStripMenuItem _startupItem;

    private bool _isBusy;
    private Icon? _currentIcon;
    private MainForm? _mainForm;

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool DestroyIcon(IntPtr handle);

    public TrayApplicationContext()
    {
        _state = PrivacyController.LoadState();

        _toggleAllItem = new ToolStripMenuItem();
        _toggleAllItem.Click += async (_, _) => await ToggleAllAsync();

        _micItem = new ToolStripMenuItem("Block Microphone");
        _micItem.Click += async (_, _) => await RunActionAsync(() =>
            PrivacyController.SetMicrophone(_state, !_state.MicBlocked));

        _camItem = new ToolStripMenuItem("Disable Camera");
        _camItem.Click += async (_, _) => await RunActionAsync(() =>
            PrivacyController.SetCamera(_state, !_state.CameraBlocked));

        _trackingItem = new ToolStripMenuItem("Block Tracking & Telemetry");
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
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowMainWindow();
            }
        };
        _trayIcon.DoubleClick += (_, _) => ShowMainWindow();

        UpdateUi();
    }

    private void ShowMainWindow()
    {
        _mainForm ??= new MainForm(
            _state,
            ToggleAllFromWindowAsync,
            ToggleMicrophoneFromWindowAsync,
            ToggleCameraFromWindowAsync,
            ToggleTrackingFromWindowAsync,
            IsStartupEnabled,
            SetStartupEnabled);

        if (!_mainForm.Visible)
        {
            _mainForm.Show();
        }

        if (_mainForm.WindowState == FormWindowState.Minimized)
        {
            _mainForm.WindowState = FormWindowState.Normal;
        }

        _mainForm.RefreshState();
        _mainForm.RefreshStartupState();
        _mainForm.Activate();
    }

    private Task<bool> ToggleAllFromWindowAsync() =>
        RunActionAsync(() => PrivacyController.SetAll(_state, !_state.IsAnyActive));

    private Task<bool> ToggleMicrophoneFromWindowAsync() =>
        RunActionAsync(() => PrivacyController.SetMicrophone(_state, !_state.MicBlocked));

    private Task<bool> ToggleCameraFromWindowAsync() =>
        RunActionAsync(() => PrivacyController.SetCamera(_state, !_state.CameraBlocked));

    private Task<bool> ToggleTrackingFromWindowAsync() =>
        RunActionAsync(() => PrivacyController.SetTracking(_state, !_state.TrackingBlocked));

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
            _mainForm?.RefreshState();
        }
    }

    private void SetControlsEnabled(bool enabled)
    {
        _toggleAllItem.Enabled = enabled;
        _micItem.Enabled = enabled;
        _camItem.Enabled = enabled;
        _trackingItem.Enabled = enabled;
        _startupItem.Enabled = enabled;
        if (_mainForm != null)
        {
            _mainForm.SetActionsEnabled(enabled);
        }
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

        Icon? oldIcon = _currentIcon;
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
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Color.Transparent);

        Color fillColor = isProtected
            ? Color.FromArgb(220, 38, 38)
            : Color.FromArgb(16, 185, 129);
        Color borderColor = isProtected
            ? Color.FromArgb(254, 202, 202)
            : Color.FromArgb(209, 250, 229);

        var points = new[]
        {
            new PointF(16, 2), new PointF(28, 7), new PointF(26, 19),
            new PointF(16, 30), new PointF(6, 19), new PointF(4, 7)
        };

        using (var brush = new SolidBrush(fillColor))
        {
            graphics.FillPolygon(brush, points);
        }

        using (var pen = new Pen(borderColor, 2f))
        {
            graphics.DrawPolygon(pen, points);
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
                new PointF(10, 16), new PointF(14, 20), new PointF(22, 11)
            });
        }

        IntPtr iconHandle = bitmap.GetHicon();
        return Icon.FromHandle(iconHandle);
    }

    private static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupRunKey, writable: false);
        return key?.GetValue(AppName) != null;
    }

    private void SetStartupEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupRunKey, writable: true)
                ?? throw new InvalidOperationException("Could not open the Windows startup registry key.");

            if (enabled)
            {
                string executablePath = Application.ExecutablePath;
                key.SetValue(AppName, $"\\"{executablePath}\\"");
            }
            else
            {
                key.DeleteValue(AppName, throwOnMissingValue: false);
            }

            _startupItem.Checked = enabled;
            _mainForm?.RefreshStartupState();
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                $"Could not update the startup setting.\n\n{exception.Message}",
                "PrivacyShield",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            _startupItem.Checked = IsStartupEnabled();
            _mainForm?.RefreshStartupState();
        }
    }

    private void ExitApplication()
    {
        _mainForm?.Close();
        _mainForm?.Dispose();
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
