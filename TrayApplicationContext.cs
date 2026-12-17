using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PrivacyShield.Core.Models;
using PrivacyShield.Core.Services;

namespace PrivacyShield;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly NotifyIcon _trayIcon;
    private readonly PrivacyController _controller;
    private readonly ShieldState _state;
    private readonly string _stateFilePath;
    private readonly string? _startupWarning;
    private readonly SynchronizationContext _uiContext;
    private readonly CancellationTokenSource _shutdownCts = new();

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

    public TrayApplicationContext(EventWaitHandle? showWindowEvent)
    {
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        var stateStore = new JsonStateStore();
        _stateFilePath = stateStore.StateFilePath;
        _controller = new PrivacyController(
            new WindowsRegistryService(),
            new ProcessRunner(),
            stateStore);

        StateLoadResult loadResult = _controller.LoadState();
        _state = loadResult.State;
        _startupWarning = loadResult.WarningMessage;

        _toggleAllItem = new ToolStripMenuItem();
        _toggleAllItem.Click += async (_, _) => await RunTrayActionAsync(() =>
            _controller.SetAllAsync(_state, !_state.IsAnyActive), showBalloon: true);

        _micItem = new ToolStripMenuItem("Block Microphone");
        _micItem.Click += async (_, _) => await RunTrayActionAsync(() =>
            _controller.SetMicrophoneAsync(_state, !_state.MicBlocked));

        _camItem = new ToolStripMenuItem("Disable Camera");
        _camItem.Click += async (_, _) => await RunTrayActionAsync(() =>
            _controller.SetCameraAsync(_state, !_state.HasPendingCameraDevices && !_state.CameraAppAccessBlocked));

        _trackingItem = new ToolStripMenuItem("Block Tracking & Telemetry");
        _trackingItem.Click += async (_, _) => await RunTrayActionAsync(() =>
            _controller.SetTrackingAsync(_state, !_state.TrackingBlocked));

        _startupItem = new ToolStripMenuItem("Run at Windows Startup")
        {
            Checked = IsStartupEnabledSafe()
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

        UpdateTrayUi();

        if (showWindowEvent != null)
        {
            StartActivationListener(showWindowEvent);
        }

        ShowMainWindow();
    }

    public void ShowMainWindow()
    {
        if (_mainForm == null || _mainForm.IsDisposed)
        {
            _mainForm = new MainForm(
                _state,
                _stateFilePath,
                () => ExecuteControllerActionAsync(() => _controller.SetAllAsync(_state, !_state.IsAnyActive)),
                () => ExecuteControllerActionAsync(() => _controller.SetMicrophoneAsync(_state, !_state.MicBlocked)),
                () => ExecuteControllerActionAsync(() => _controller.SetCameraAsync(_state, !_state.HasPendingCameraDevices && !_state.CameraAppAccessBlocked)),
                () => ExecuteControllerActionAsync(() => _controller.SetTrackingAsync(_state, !_state.TrackingBlocked)),
                id => ExecuteControllerActionAsync(() => _controller.DismissPendingCameraDeviceAsync(_state, id)),
                () => _controller.ReadSystemSnapshot(_state),
                IsStartupEnabledSafe,
                SetStartupEnabled,
                SetTheme,
                SetMinimizeToTray,
                ExitApplication);

            try
            {
                if (WindowsRegistryService.RefreshStartupPath(Application.ExecutablePath))
                {
                    _mainForm.RecordStartupInfo(
                        "Startup Setting",
                        "Updated the startup shortcut to the current PrivacyShield executable path.",
                        ActivityLevel.Info);
                }
            }
            catch (Exception exception)
            {
                _mainForm.RecordStartupInfo(
                    "Startup Setting",
                    $"Could not update the saved startup path. {exception.Message}",
                    ActivityLevel.Warning);
            }

            if (!string.IsNullOrWhiteSpace(_startupWarning))
            {
                _mainForm.ShowBanner(_startupWarning, ActivityLevel.Warning);
                _mainForm.RecordStartupInfo("State Load Warning", _startupWarning, ActivityLevel.Warning);
            }
        }

        _mainForm.RefreshAll();
        _mainForm.BringToForeground();
    }

    private void StartActivationListener(EventWaitHandle showWindowEvent)
    {
        var listenerThread = new Thread(() =>
        {
            WaitHandle[] handles = { showWindowEvent, _shutdownCts.Token.WaitHandle };
            while (!_shutdownCts.IsCancellationRequested)
            {
                int signaled = WaitHandle.WaitAny(handles);
                if (signaled == 0 && !_shutdownCts.IsCancellationRequested)
                {
                    _uiContext.Post(_ => ShowMainWindow(), null);
                }
                else
                {
                    break;
                }
            }
        })
        {
            IsBackground = true,
            Name = "PrivacyShield.ActivationListener"
        };

        listenerThread.Start();
    }

    private async Task RunTrayActionAsync(Func<Task<OperationResult>> action, bool showBalloon = false)
    {
        OperationResult? result = await ExecuteControllerActionAsync(action);
        if (result == null)
        {
            return;
        }

        _mainForm?.RecordOperation(result);
        _mainForm?.RefreshAll();

        if (showBalloon)
        {
            ToolTipIcon icon = result.Success
                ? (result.Warnings.Count > 0 ? ToolTipIcon.Warning : ToolTipIcon.Info)
                : ToolTipIcon.Error;
            _trayIcon.ShowBalloonTip(3000, "PrivacyShield", result.Summary, icon);
        }
    }

    private async Task<OperationResult?> ExecuteControllerActionAsync(Func<Task<OperationResult>> action)
    {
        if (_isBusy)
        {
            return null;
        }

        _isBusy = true;
        SetControlsEnabled(false);

        try
        {
            OperationResult result = await action();
            if (!result.Success)
            {
                var parts = new System.Collections.Generic.List<string> { result.Summary };
                if (result.Errors.Count > 0)
                {
                    parts.Add(string.Join("\n", result.Errors));
                }

                if (!string.IsNullOrWhiteSpace(result.NextStep))
                {
                    parts.Add($"Next step: {result.NextStep}");
                }

                ShowOwnedMessage(
                    string.Join("\n\n", parts),
                    "PrivacyShield",
                    MessageBoxIcon.Warning);
            }

            return result;
        }
        catch (Exception exception)
        {
            ShowOwnedMessage(
                $"PrivacyShield could not complete the operation.\n\n{exception.Message}",
                "PrivacyShield",
                MessageBoxIcon.Error);
            return new OperationResult(
                false,
                "Operation Failed",
                exception.Message,
                Array.Empty<string>(),
                new[] { exception.Message },
                DateTimeOffset.Now);
        }
        finally
        {
            _isBusy = false;
            SetControlsEnabled(true);
            UpdateTrayUi();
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
        _mainForm?.SetActionsEnabled(enabled);
    }

    private void UpdateTrayUi()
    {
        _micItem.Checked = _state.MicBlocked;
        _camItem.Checked = _state.CameraAppAccessBlocked || _state.HasPendingCameraDevices;
        _camItem.Text = _state.CameraAppAccessBlocked
            ? "Restore Camera"
            : _state.HasPendingCameraDevices
                ? "Retry Restore Camera"
                : "Disable Camera";
        _trackingItem.Checked = _state.TrackingBlocked;

        _toggleAllItem.Text = _state.IsAnyActive
            ? "Turn Off & Restore Privacy Shield"
            : "Turn On Privacy Shield (Block All)";

        _trayIcon.Text = _state.IsFullShield
            ? "PrivacyShield: Protection enabled"
            : (!_state.CameraAppAccessBlocked && _state.HasPendingCameraDevices && !_state.MicBlocked && !_state.TrackingBlocked)
                ? "PrivacyShield: Camera restore pending"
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
            ? Color.FromArgb(15, 118, 110)
            : Color.FromArgb(100, 116, 139);
        Color borderColor = isProtected
            ? Color.FromArgb(204, 251, 241)
            : Color.FromArgb(226, 232, 240);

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
            graphics.DrawLines(symbolPen, new[]
            {
                new PointF(10, 16), new PointF(14, 20), new PointF(22, 11)
            });
        }
        else
        {
            graphics.DrawLine(symbolPen, 11, 11, 21, 21);
            graphics.DrawLine(symbolPen, 21, 11, 11, 21);
        }

        IntPtr iconHandle = bitmap.GetHicon();
        return Icon.FromHandle(iconHandle);
    }

    private static bool IsStartupEnabledSafe()
    {
        try
        {
            return WindowsRegistryService.IsStartupEnabled();
        }
        catch
        {
            return false;
        }
    }

    private void SetStartupEnabled(bool enabled)
    {
        try
        {
            WindowsRegistryService.SetStartupEnabled(enabled, Application.ExecutablePath);
            _startupItem.Checked = enabled;
            _mainForm?.RefreshStartupState();
            _mainForm?.RecordStartupInfo(
                "Startup Setting",
                enabled ? "Enabled run at Windows startup." : "Disabled run at Windows startup.",
                ActivityLevel.Success);
        }
        catch (Exception exception)
        {
            ShowOwnedMessage(
                $"Could not update the startup setting.\n\n{exception.Message}",
                "PrivacyShield",
                MessageBoxIcon.Warning);
            _startupItem.Checked = IsStartupEnabledSafe();
            _mainForm?.RefreshStartupState();
        }
    }

    private void SetTheme(ThemePreference theme)
    {
        _state.Theme = theme;
        try
        {
            _controller.SavePreferences(_state);
        }
        catch (Exception exception)
        {
            _mainForm?.ShowBanner($"Could not save theme preference: {exception.Message}", ActivityLevel.Warning);
        }
    }

    private void SetMinimizeToTray(bool minimize)
    {
        _state.MinimizeToTrayOnClose = minimize;
        try
        {
            _controller.SavePreferences(_state);
        }
        catch (Exception exception)
        {
            _mainForm?.ShowBanner($"Could not save tray preference: {exception.Message}", ActivityLevel.Warning);
        }
    }

    private void ShowOwnedMessage(string text, string caption, MessageBoxIcon icon)
    {
        if (_mainForm != null && !_mainForm.IsDisposed && _mainForm.Visible)
        {
            MessageBox.Show(_mainForm, text, caption, MessageBoxButtons.OK, icon);
        }
        else
        {
            MessageBox.Show(text, caption, MessageBoxButtons.OK, icon);
        }
    }

    private void ExitApplication()
    {
        _shutdownCts.Cancel();

        if (_mainForm != null && !_mainForm.IsDisposed)
        {
            _mainForm.AllowClose();
            _mainForm.Close();
            _mainForm.Dispose();
        }

        _trayIcon.Visible = false;

        if (_currentIcon != null)
        {
            DestroyIcon(_currentIcon.Handle);
            _currentIcon.Dispose();
            _currentIcon = null;
        }

        _trayIcon.Dispose();
        _controller.Dispose();
        _shutdownCts.Dispose();
        Application.Exit();
    }
}

