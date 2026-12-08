using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrivacyShield;

internal sealed class MainForm : Form
{
    private readonly ShieldState _state;
    private readonly Func<Task<bool>> _toggleAll;
    private readonly Func<Task<bool>> _toggleMicrophone;
    private readonly Func<Task<bool>> _toggleCamera;
    private readonly Func<Task<bool>> _toggleTracking;
    private readonly Func<bool> _isStartupEnabled;
    private readonly Action<bool> _setStartupEnabled;

    private readonly Label _statusLabel;
    private readonly Label _microphoneStatus;
    private readonly Label _cameraStatus;
    private readonly Label _trackingStatus;
    private readonly Button _toggleAllButton;
    private readonly Button _microphoneButton;
    private readonly Button _cameraButton;
    private readonly Button _trackingButton;
    private readonly CheckBox _startupCheckBox;

    public MainForm(
        ShieldState state,
        Func<Task<bool>> toggleAll,
        Func<Task<bool>> toggleMicrophone,
        Func<Task<bool>> toggleCamera,
        Func<Task<bool>> toggleTracking,
        Func<bool> isStartupEnabled,
        Action<bool> setStartupEnabled)
    {
        _state = state;
        _toggleAll = toggleAll;
        _toggleMicrophone = toggleMicrophone;
        _toggleCamera = toggleCamera;
        _toggleTracking = toggleTracking;
        _isStartupEnabled = isStartupEnabled;
        _setStartupEnabled = setStartupEnabled;

        Text = "PrivacyShield";\n        FormClosing += (_, e) =>\n        {\n            if (e.CloseReason == CloseReason.UserClosing)\n            {\n                e.Cancel = true;\n                Hide();\n            }\n        };
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(520, 470);
        Size = new Size(560, 520);
        Font = new Font("Segoe UI", 10);
        BackColor = Color.FromArgb(245, 247, 250);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(24),
            ColumnCount = 1,
            RowCount = 8,
            BackColor = BackColor
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        for (int i = 0; i < 3; i++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 1));
        }
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 1));

        var title = new Label
        {
            Text = "PrivacyShield",
            AutoSize = true,
            Font = new Font("Segoe UI", 22, FontStyle.Bold),
            ForeColor = Color.FromArgb(25, 45, 70),
            Margin = new Padding(0, 0, 0, 4)
        };

        _statusLabel = new Label
        {
            AutoSize = true,
            Font = new Font("Segoe UI", 10),
            ForeColor = Color.FromArgb(80, 95, 110),
            Margin = new Padding(0, 0, 0, 18)
        };

        _toggleAllButton = CreateButton();
        _microphoneStatus = CreateStatusLabel();
        _microphoneButton = CreateButton();
        _cameraStatus = CreateStatusLabel();
        _cameraButton = CreateButton();
        _trackingStatus = CreateStatusLabel();
        _trackingButton = CreateButton();

        layout.Controls.Add(title, 0, 0);
        layout.Controls.Add(_statusLabel, 0, 1);
        layout.Controls.Add(CreateSection("Microphone", _microphoneStatus, _microphoneButton), 0, 2);
        layout.Controls.Add(CreateSection("Camera", _cameraStatus, _cameraButton), 0, 3);
        layout.Controls.Add(CreateSection("Tracking and telemetry", _trackingStatus, _trackingButton), 0, 4);
        layout.Controls.Add(_toggleAllButton, 0, 5);

        _startupCheckBox = new CheckBox
        {
            Text = "Run PrivacyShield when Windows starts",
            AutoSize = true,
            Checked = _isStartupEnabled(),
            Margin = new Padding(0, 18, 0, 0)
        };
        _startupCheckBox.CheckedChanged += (_, _) =>
            _setStartupEnabled(_startupCheckBox.Checked);
        layout.Controls.Add(_startupCheckBox, 0, 6);

        var note = new Label
        {
            Text = "Changes are applied to Windows settings. Turning protection off sets access to Allow; previous custom settings are not restored.",
            AutoSize = true,
            MaximumSize = new Size(480, 0),
            ForeColor = Color.FromArgb(105, 115, 125),
            Margin = new Padding(0, 12, 0, 0)
        };
        layout.Controls.Add(note, 0, 7);

        Controls.Add(layout);

        _microphoneButton.Click += async (_, _) => await RunAndRefreshAsync(_toggleMicrophone);
        _cameraButton.Click += async (_, _) => await RunAndRefreshAsync(_toggleCamera);
        _trackingButton.Click += async (_, _) => await RunAndRefreshAsync(_toggleTracking);
        _toggleAllButton.Click += async (_, _) => await RunAndRefreshAsync(_toggleAll);

        RefreshState();
    }

    public void RefreshStartupState()
    {
        _startupCheckBox.Checked = _isStartupEnabled();
    }

    public void SetActionsEnabled(bool enabled)
    {
        _toggleAllButton.Enabled = enabled;
        _microphoneButton.Enabled = enabled;
        _cameraButton.Enabled = enabled;
        _trackingButton.Enabled = enabled;
        _startupCheckBox.Enabled = enabled;
    }

    public void RefreshState()
    {
        _statusLabel.Text = _state.IsFullShield
            ? "All selected protections are enabled."
            : _state.IsAnyActive
                ? "Some protections are enabled."
                : "All selected protections are currently disabled.";

        _microphoneStatus.Text = _state.MicBlocked ? "Blocked" : "Allowed";
        _cameraStatus.Text = _state.CameraBlocked ? "Blocked" : "Allowed";
        _trackingStatus.Text = _state.TrackingBlocked ? "Blocked" : "Allowed";

        _microphoneButton.Text = _state.MicBlocked ? "Allow microphone" : "Block microphone";
        _cameraButton.Text = _state.CameraBlocked ? "Allow camera" : "Disable camera";
        _trackingButton.Text = _state.TrackingBlocked ? "Allow tracking settings" : "Block tracking settings";
        _toggleAllButton.Text = _state.IsAnyActive
            ? "Turn Off Privacy Shield"
            : "Turn On Privacy Shield";
    }

    private async Task RunAndRefreshAsync(Func<Task<bool>> action)
    {
        Enabled = false;
        try
        {
            await action();
            RefreshState();
        }
        finally
        {
            Enabled = true;
        }
    }

    private static Label CreateStatusLabel() => new()
    {
        AutoSize = true,
        ForeColor = Color.FromArgb(80, 95, 110),
        Margin = new Padding(0, 0, 0, 8)
    };

    private static Button CreateButton() => new()
    {
        AutoSize = true,
        MinimumSize = new Size(190, 36),
        FlatStyle = FlatStyle.Flat,
        BackColor = Color.White,
        ForeColor = Color.FromArgb(25, 55, 85),
        Margin = new Padding(0, 0, 0, 8),
        Padding = new Padding(10, 4, 10, 4)
    };

    private static Control CreateSection(string heading, Label status, Button button)
    {
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 8)
        };
        panel.Controls.Add(new Label
        {
            Text = heading,
            AutoSize = true,
            Font = new Font("Segoe UI", 11, FontStyle.Bold),
            ForeColor = Color.FromArgb(35, 55, 75),
            Margin = new Padding(0, 0, 0, 3)
        });
        panel.Controls.Add(status);
        panel.Controls.Add(button);
        return panel;
    }

}
