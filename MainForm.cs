using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using PrivacyShield.Core.Models;

namespace PrivacyShield;

internal sealed class MainForm : Form
{
    private enum NavPage
    {
        Dashboard,
        Microphone,
        Camera,
        Privacy,
        Activity,
        Settings
    }

    private readonly ShieldState _state;
    private readonly Func<Task<OperationResult?>> _toggleAll;
    private readonly Func<Task<OperationResult?>> _toggleMicrophone;
    private readonly Func<Task<OperationResult?>> _toggleCamera;
    private readonly Func<Task<OperationResult?>> _toggleTracking;
    private readonly Func<SystemPrivacySnapshot> _readSnapshot;
    private readonly Func<bool> _isStartupEnabled;
    private readonly Action<bool> _setStartupEnabled;
    private readonly Action<ThemePreference> _setTheme;
    private readonly Action<bool> _setMinimizeToTray;
    private readonly Action _exitApplication;
    private readonly string _stateFilePath;

    private readonly List<ActivityEntry> _activityLog = new();
    private readonly Dictionary<NavPage, Button> _navButtons = new();
    private readonly Dictionary<NavPage, Panel> _pages = new();

    private NavPage _activePage = NavPage.Dashboard;
    private SystemPrivacySnapshot? _lastSnapshot;
    private bool _allowClose;
    private bool _suppressUiEvents;
    private string? _bannerMessage;
    private ActivityLevel _bannerLevel = ActivityLevel.Warning;

    // Layout containers
    private readonly Panel _sidebarPanel;
    private readonly Panel _headerPanel;
    private readonly Panel _bannerPanel;
    private readonly Panel _contentHost;
    private readonly Panel _statusStripPanel;

    // Header & banner
    private readonly Label _appBrandLabel;
    private readonly Label _pageTitleLabel;
    private readonly Label _pageSubtitleLabel;
    private readonly Label _overallBadgeLabel;
    private readonly Label _adminBadgeLabel;
    private readonly Label _bannerLabel;
    private readonly Button _bannerDismissButton;
    private readonly Label _footerStatusLabel;

    // Dashboard controls
    private readonly Panel _dashHeroCard;
    private readonly Label _dashHeroTitle;
    private readonly Label _dashHeroDesc;
    private readonly Button _dashToggleAllButton;
    private readonly Button _dashRefreshButton;
    private readonly Panel _dashMicCard;
    private readonly Label _dashMicState;
    private readonly Label _dashMicVerified;
    private readonly Button _dashMicButton;
    private readonly Panel _dashCamCard;
    private readonly Label _dashCamState;
    private readonly Label _dashCamVerified;
    private readonly Button _dashCamButton;
    private readonly Panel _dashTrackCard;
    private readonly Label _dashTrackState;
    private readonly Label _dashTrackVerified;
    private readonly Button _dashTrackButton;

    // Microphone page
    private readonly Panel _micCard;
    private readonly Label _micStatusTitle;
    private readonly Label _micStatusDetail;
    private readonly Label _micExplainLabel;
    private readonly Button _micActionButton;
    private readonly ListView _micRegistryList;

    // Camera page
    private readonly Panel _camCard;
    private readonly Label _camStatusTitle;
    private readonly Label _camStatusDetail;
    private readonly Label _camExplainLabel;
    private readonly Button _camActionButton;
    private readonly Button _camRefreshButton;
    private readonly ListView _camDevicesList;
    private readonly ListView _camRegistryList;

    // Privacy page
    private readonly Panel _privCard;
    private readonly Label _privStatusTitle;
    private readonly Label _privStatusDetail;
    private readonly Label _privExplainLabel;
    private readonly Button _privActionButton;
    private readonly ListView _privSettingsList;

    // Activity page
    private readonly ListView _activityListView;
    private readonly Button _clearActivityButton;

    // Settings page
    private readonly Panel _settingsCard;
    private readonly CheckBox _startupCheckBox;
    private readonly CheckBox _minimizeToTrayCheckBox;
    private readonly ComboBox _themeComboBox;
    private readonly Label _aboutLabel;
    private readonly Button _settingsExitButton;
    private readonly Button _sidebarExitButton;

    // Fonts
    private readonly Font _fontRegular = new("Segoe UI", 9.5f);
    private readonly Font _fontMedium = new("Segoe UI Semibold", 10f);
    private readonly Font _fontHeading = new("Segoe UI Semibold", 15f);
    private readonly Font _fontCardTitle = new("Segoe UI Semibold", 11.5f);
    private readonly Font _fontBadge = new("Segoe UI Semibold", 8.5f);

    public MainForm(
        ShieldState state,
        string stateFilePath,
        Func<Task<OperationResult?>> toggleAll,
        Func<Task<OperationResult?>> toggleMicrophone,
        Func<Task<OperationResult?>> toggleCamera,
        Func<Task<OperationResult?>> toggleTracking,
        Func<SystemPrivacySnapshot> readSnapshot,
        Func<bool> isStartupEnabled,
        Action<bool> setStartupEnabled,
        Action<ThemePreference> setTheme,
        Action<bool> setMinimizeToTray,
        Action exitApplication)
    {
        _state = state;
        _stateFilePath = stateFilePath;
        _toggleAll = toggleAll;
        _toggleMicrophone = toggleMicrophone;
        _toggleCamera = toggleCamera;
        _toggleTracking = toggleTracking;
        _readSnapshot = readSnapshot;
        _isStartupEnabled = isStartupEnabled;
        _setStartupEnabled = setStartupEnabled;
        _setTheme = setTheme;
        _setMinimizeToTray = setMinimizeToTray;
        _exitApplication = exitApplication;

        Text = "PrivacyShield";
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(860, 600);
        Size = new Size(960, 660);
        Font = _fontRegular;

        try
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch
        {
            // Ignore icon extraction errors
        }

        FormClosing += OnFormClosing;

        // Root shell: Sidebar (Left) + Main area (Fill) + Status strip (Bottom)
        _sidebarPanel = new Panel
        {
            Dock = DockStyle.Left,
            Width = 210,
            Padding = new Padding(12, 16, 12, 16)
        };

        _appBrandLabel = new Label
        {
            Text = "PrivacyShield",
            Font = new Font("Segoe UI", 14f, FontStyle.Bold),
            AutoSize = false,
            Height = 36,
            Dock = DockStyle.Top,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 0, 0)
        };

        _sidebarExitButton = new Button
        {
            Text = "Exit PrivacyShield",
            Dock = DockStyle.Bottom,
            Height = 36,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 10, 0)
        };
        _sidebarExitButton.FlatAppearance.BorderSize = 0;
        _sidebarExitButton.Click += (_, _) => _exitApplication();

        var navContainer = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(0, 14, 0, 14)
        };

        AddNavButton(navContainer, NavPage.Settings, "Settings");
        AddNavButton(navContainer, NavPage.Activity, "Activity Log");
        AddNavButton(navContainer, NavPage.Privacy, "Windows Privacy");
        AddNavButton(navContainer, NavPage.Camera, "Camera");
        AddNavButton(navContainer, NavPage.Microphone, "Microphone");
        AddNavButton(navContainer, NavPage.Dashboard, "Dashboard");

        _sidebarPanel.Controls.Add(navContainer);
        _sidebarPanel.Controls.Add(_appBrandLabel);
        _sidebarPanel.Controls.Add(_sidebarExitButton);

        // Right side container
        var rightShell = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(22, 16, 22, 12)
        };

        _headerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 64
        };

        _pageTitleLabel = new Label
        {
            Text = "Dashboard",
            Font = _fontHeading,
            AutoSize = true,
            Location = new Point(0, 2)
        };

        _pageSubtitleLabel = new Label
        {
            Text = "Overview of your Windows privacy protections and verified system state.",
            Font = _fontRegular,
            AutoSize = true,
            Location = new Point(0, 32)
        };

        var badgeFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 8, 0, 0)
        };

        _overallBadgeLabel = CreateBadgeLabel();
        _adminBadgeLabel = CreateBadgeLabel();
        badgeFlow.Controls.Add(_overallBadgeLabel);
        badgeFlow.Controls.Add(_adminBadgeLabel);

        _headerPanel.Controls.Add(badgeFlow);
        _headerPanel.Controls.Add(_pageTitleLabel);
        _headerPanel.Controls.Add(_pageSubtitleLabel);

        _bannerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 42,
            Visible = false,
            Padding = new Padding(12, 6, 8, 6),
            Margin = new Padding(0, 0, 0, 10)
        };

        _bannerDismissButton = new Button
        {
            Text = "Dismiss",
            Dock = DockStyle.Right,
            Width = 76,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand
        };
        _bannerDismissButton.FlatAppearance.BorderSize = 0;
        _bannerDismissButton.Click += (_, _) =>
        {
            _bannerMessage = null;
            _bannerPanel.Visible = false;
        };

        _bannerLabel = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };

        _bannerPanel.Controls.Add(_bannerLabel);
        _bannerPanel.Controls.Add(_bannerDismissButton);

        _contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(0, 10, 0, 8)
        };

        _statusStripPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 26
        };

        _footerStatusLabel = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", 8.5f),
            Text = "Ready."
        };
        _statusStripPanel.Controls.Add(_footerStatusLabel);

        // Build all 6 pages
        (_pages[NavPage.Dashboard], _dashHeroCard, _dashHeroTitle, _dashHeroDesc, _dashToggleAllButton, _dashRefreshButton,
            _dashMicCard, _dashMicState, _dashMicVerified, _dashMicButton,
            _dashCamCard, _dashCamState, _dashCamVerified, _dashCamButton,
            _dashTrackCard, _dashTrackState, _dashTrackVerified, _dashTrackButton) = BuildDashboardPage();

        (_pages[NavPage.Microphone], _micCard, _micStatusTitle, _micStatusDetail, _micExplainLabel, _micActionButton, _micRegistryList) =
            BuildMicrophonePage();

        (_pages[NavPage.Camera], _camCard, _camStatusTitle, _camStatusDetail, _camExplainLabel, _camActionButton, _camRefreshButton, _camDevicesList, _camRegistryList) =
            BuildCameraPage();

        (_pages[NavPage.Privacy], _privCard, _privStatusTitle, _privStatusDetail, _privExplainLabel, _privActionButton, _privSettingsList) =
            BuildPrivacyPage();

        (_pages[NavPage.Activity], _activityListView, _clearActivityButton) =
            BuildActivityPage();

        (_pages[NavPage.Settings], _settingsCard, _startupCheckBox, _minimizeToTrayCheckBox, _themeComboBox, _aboutLabel, _settingsExitButton) =
            BuildSettingsPage();

        foreach (Panel page in _pages.Values)
        {
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            _contentHost.Controls.Add(page);
        }

        rightShell.Controls.Add(_contentHost);
        rightShell.Controls.Add(_bannerPanel);
        rightShell.Controls.Add(_headerPanel);
        rightShell.Controls.Add(_statusStripPanel);

        Controls.Add(rightShell);
        Controls.Add(_sidebarPanel);

        SwitchPage(NavPage.Dashboard);
        ApplyTheme();
        RefreshAll();
    }

    public void AllowClose() => _allowClose = true;

    public void BringToForeground()
    {
        if (!Visible)
        {
            Show();
        }

        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }

        BringToFront();
        Activate();

        // Reliable foreground activation across Windows 11 focus-stealing prevention
        bool previousTopMost = TopMost;
        TopMost = true;
        TopMost = previousTopMost;
        Focus();
    }

    public void ShowBanner(string message, ActivityLevel level)
    {
        _bannerMessage = message;
        _bannerLevel = level;
        UpdateBannerVisuals();
    }

    public void RecordOperation(OperationResult result)
    {
        _activityLog.Insert(0, new ActivityEntry(
            result.Timestamp,
            result.Level,
            result.ActionName,
            BuildOperationDetails(result)));

        while (_activityLog.Count > 100)
        {
            _activityLog.RemoveAt(_activityLog.Count - 1);
        }

        if (!result.Success)
        {
            ShowBanner($"{result.ActionName}: {string.Join(" ", result.Errors)}", ActivityLevel.Error);
        }
        else if (result.Warnings.Count > 0)
        {
            ShowBanner($"{result.ActionName}: {result.Warnings[0]}", ActivityLevel.Warning);
        }

        _footerStatusLabel.Text = $"{result.Timestamp:HH:mm:ss} — {result.ActionName}: {result.Summary}";
        RefreshActivityList();
    }

    public void RecordStartupInfo(string action, string details, ActivityLevel level)
    {
        _activityLog.Insert(0, new ActivityEntry(DateTimeOffset.Now, level, action, details));
        RefreshActivityList();
    }

    public void RefreshAll()
    {
        _lastSnapshot = _readSnapshot();
        RefreshState();
        RefreshStartupState();
    }

    public void RefreshStartupState()
    {
        _suppressUiEvents = true;
        try
        {
            _startupCheckBox.Checked = _isStartupEnabled();
            _minimizeToTrayCheckBox.Checked = _state.MinimizeToTrayOnClose;
            _themeComboBox.SelectedItem = _state.Theme;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    public void SetActionsEnabled(bool enabled)
    {
        _dashToggleAllButton.Enabled = enabled;
        _dashRefreshButton.Enabled = enabled;
        _dashMicButton.Enabled = enabled;
        _dashCamButton.Enabled = enabled;
        _dashTrackButton.Enabled = enabled;
        _micActionButton.Enabled = enabled;
        _camActionButton.Enabled = enabled;
        _camRefreshButton.Enabled = enabled;
        _privActionButton.Enabled = enabled;
        _startupCheckBox.Enabled = enabled;
        _minimizeToTrayCheckBox.Enabled = enabled;
        _themeComboBox.Enabled = enabled;
        Cursor = enabled ? Cursors.Default : Cursors.WaitCursor;
    }

    public void RefreshState()
    {
        ThemePalette palette = ThemePalette.ForTheme(_state.Theme);

        // Overall status
        if (_state.IsFullShield)
        {
            _overallBadgeLabel.Text = "ALL PROTECTIONS ON";
            _overallBadgeLabel.BackColor = palette.SuccessBack;
            _overallBadgeLabel.ForeColor = palette.SuccessText;
            _dashHeroTitle.Text = "Privacy Shield is Active";
            _dashHeroDesc.Text = "Microphone, camera, and selected Windows privacy settings are blocked.";
            _dashToggleAllButton.Text = "Turn Off & Restore Originals";
        }
        else if (_state.IsAnyActive)
        {
            _overallBadgeLabel.Text = "PARTIAL PROTECTION";
            _overallBadgeLabel.BackColor = palette.WarningBack;
            _overallBadgeLabel.ForeColor = palette.WarningText;
            _dashHeroTitle.Text = "Partial Protection Active";
            _dashHeroDesc.Text = "Some privacy protections are enabled while others remain open.";
            _dashToggleAllButton.Text = "Turn On All Protections";
        }
        else
        {
            _overallBadgeLabel.Text = "PROTECTIONS OFF";
            _overallBadgeLabel.BackColor = palette.SecondaryButtonBack;
            _overallBadgeLabel.ForeColor = palette.SecondaryButtonText;
            _dashHeroTitle.Text = "Privacy Shield is Off";
            _dashHeroDesc.Text = "Turn on Privacy Shield to block microphone, camera, and selected Windows tracking.";
            _dashToggleAllButton.Text = "Turn On Privacy Shield";
        }

        // Admin badge
        bool isAdmin = _lastSnapshot?.IsAdministrator ?? false;
        _adminBadgeLabel.Text = isAdmin ? "ADMINISTRATOR" : "STANDARD USER";
        _adminBadgeLabel.BackColor = isAdmin ? palette.NavSelectedBack : palette.DangerBack;
        _adminBadgeLabel.ForeColor = isAdmin ? palette.BodyText : palette.DangerText;

        // Dashboard cards
        _dashMicState.Text = _state.MicBlocked ? "Blocked" : "Allowed";
        _dashMicButton.Text = _state.MicBlocked ? "Restore Microphone" : "Block Microphone";
        _dashCamState.Text = _state.CameraBlocked ? "Disabled" : "Enabled";
        _dashCamButton.Text = _state.CameraBlocked ? "Restore Camera" : "Disable Camera";
        _dashTrackState.Text = _state.TrackingBlocked ? "Blocked" : "Default / Restored";
        _dashTrackButton.Text = _state.TrackingBlocked ? "Restore Privacy" : "Block Tracking";

        // Microphone page
        _micStatusTitle.Text = _state.MicBlocked
            ? "Microphone App Access: Blocked"
            : "Microphone App Access: Not Blocked by PrivacyShield";
        _micStatusDetail.Text = _state.MicBlocked
            ? "Windows CapabilityAccessManager microphone access is set to Deny."
            : "Original microphone permissions are active (or restored).";
        _micActionButton.Text = _state.MicBlocked ? "Restore Microphone" : "Block Microphone";

        // Camera page
        _camStatusTitle.Text = _state.CameraBlocked
            ? "Camera Access & Devices: Blocked"
            : "Camera Access & Devices: Active";
        _camStatusDetail.Text = _state.CameraBlocked
            ? $"Webcam ConsentStore is Deny. Managed disabled devices: {_state.DisabledCameraInstanceIds.Count}."
            : "Original camera permissions and devices are active (or restored).";
        _camActionButton.Text = _state.CameraBlocked ? "Restore Camera" : "Disable Camera";

        // Privacy page
        _privStatusTitle.Text = _state.TrackingBlocked
            ? "Windows Privacy & Telemetry: Blocked"
            : "Windows Privacy & Telemetry: Restored";
        _privStatusDetail.Text = _state.TrackingBlocked
            ? "Location access, Advertising ID, AllowTelemetry policy, and Activity History publishing are restricted."
            : "Managed Windows privacy settings are at their restored or default values.";
        _privActionButton.Text = _state.TrackingBlocked ? "Restore Windows Privacy" : "Block Tracking & Telemetry";

        PopulateSnapshotLists();
        UpdateBannerVisuals();
    }

    private void PopulateSnapshotLists()
    {
        if (_lastSnapshot == null)
        {
            return;
        }

        var micSettings = _lastSnapshot.Settings.Where(s => s.Category == "Microphone").ToList();
        var camSettings = _lastSnapshot.Settings.Where(s => s.Category == "Camera").ToList();
        var privSettings = _lastSnapshot.Settings.Where(s => s.Category == "Windows Privacy").ToList();

        _dashMicVerified.Text = FormatVerifiedSummary("Verified Windows state", micSettings);
        _dashCamVerified.Text = FormatVerifiedSummary("Verified Windows state", camSettings) +
            $" • Devices: {_lastSnapshot.ConnectedCameras.Count}";
        _dashTrackVerified.Text = FormatVerifiedSummary("Verified Windows state", privSettings);

        FillRegistryListView(_micRegistryList, micSettings);
        FillRegistryListView(_camRegistryList, camSettings);
        FillRegistryListView(_privSettingsList, privSettings);

        _camDevicesList.BeginUpdate();
        _camDevicesList.Items.Clear();
        if (!string.IsNullOrWhiteSpace(_lastSnapshot.CameraEnumerationError))
        {
            var errItem = new ListViewItem("Enumeration failed");
            errItem.SubItems.Add(_lastSnapshot.CameraEnumerationError);
            errItem.SubItems.Add("Error");
            errItem.SubItems.Add("-");
            _camDevicesList.Items.Add(errItem);
        }
        else if (_lastSnapshot.ConnectedCameras.Count == 0)
        {
            var emptyItem = new ListViewItem("No connected cameras detected");
            emptyItem.SubItems.Add("-");
            emptyItem.SubItems.Add("-");
            emptyItem.SubItems.Add("-");
            _camDevicesList.Items.Add(emptyItem);
        }
        else
        {
            foreach (CameraDeviceInfo cam in _lastSnapshot.ConnectedCameras)
            {
                var item = new ListViewItem(cam.FriendlyName);
                item.SubItems.Add(cam.InstanceId);
                item.SubItems.Add(cam.Status);
                item.SubItems.Add(cam.IsManagedDisabled ? "Yes (Disabled by App)" : "No");
                _camDevicesList.Items.Add(item);
            }
        }
        _camDevicesList.EndUpdate();
    }

    private static string FormatVerifiedSummary(string prefix, IReadOnlyList<SystemSettingStatus> items)
    {
        if (items.Count == 0)
        {
            return $"{prefix}: Unknown";
        }

        int protectedCount = items.Count(i => i.IsProtected);
        return $"{prefix}: {protectedCount}/{items.Count} restricted";
    }

    private static void FillRegistryListView(ListView listView, IReadOnlyList<SystemSettingStatus> items)
    {
        listView.BeginUpdate();
        listView.Items.Clear();
        foreach (SystemSettingStatus s in items)
        {
            var item = new ListViewItem(s.Name);
            item.SubItems.Add($"{s.RegistryPath}\\{s.ValueName}");
            item.SubItems.Add(s.CurrentValueDisplay);
            item.SubItems.Add(s.OriginalValueDisplay ?? "Not backed up");
            item.SubItems.Add(s.IsProtected ? "Restricted" : "Open / Default");
            listView.Items.Add(item);
        }
        listView.EndUpdate();
    }

    private void RefreshActivityList()
    {
        _activityListView.BeginUpdate();
        _activityListView.Items.Clear();
        foreach (ActivityEntry entry in _activityLog)
        {
            var item = new ListViewItem(entry.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"));
            item.SubItems.Add(entry.Level.ToString());
            item.SubItems.Add(entry.Action);
            item.SubItems.Add(entry.Details);
            _activityListView.Items.Add(item);
        }
        _activityListView.EndUpdate();
    }

    private void AddNavButton(Panel parent, NavPage page, string label)
    {
        var button = new Button
        {
            Text = label,
            Dock = DockStyle.Top,
            Height = 38,
            FlatStyle = FlatStyle.Flat,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(12, 0, 10, 0),
            Margin = new Padding(0, 2, 0, 2),
            Cursor = Cursors.Hand,
            Font = _fontMedium
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += (_, _) => SwitchPage(page);
        parent.Controls.Add(button);
        _navButtons[page] = button;
    }

    private void SwitchPage(NavPage page)
    {
        _activePage = page;
        foreach (var pair in _pages)
        {
            pair.Value.Visible = pair.Key == page;
        }

        (_pageTitleLabel.Text, _pageSubtitleLabel.Text) = page switch
        {
            NavPage.Dashboard => ("Dashboard", "Overview of your Windows privacy protections and verified system state."),
            NavPage.Microphone => ("Microphone", "Manage Windows app-access permissions without altering microphone mute or volume."),
            NavPage.Camera => ("Camera", "Manage camera app permissions and disable or restore connected camera hardware."),
            NavPage.Privacy => ("Windows Privacy", "Control location, advertising ID, telemetry policy, and activity history."),
            NavPage.Activity => ("Activity Log", "Timestamped operation results and warnings from this session."),
            NavPage.Settings => ("Settings", "Startup behavior, appearance theme, tray closing behavior, and app info."),
            _ => ("PrivacyShield", "")
        };

        ApplyNavButtonColors();
    }

    private void ApplyTheme()
    {
        ThemePalette p = ThemePalette.ForTheme(_state.Theme);

        BackColor = p.WindowBack;
        ForeColor = p.BodyText;
        _sidebarPanel.BackColor = p.SidebarBack;
        _appBrandLabel.ForeColor = p.HeaderText;
        _pageTitleLabel.ForeColor = p.HeaderText;
        _pageSubtitleLabel.ForeColor = p.MutedText;
        _footerStatusLabel.ForeColor = p.MutedText;

        _sidebarExitButton.BackColor = p.SidebarBack;
        _sidebarExitButton.ForeColor = p.DangerText;

        StyleCard(_dashHeroCard, p);
        StyleCard(_dashMicCard, p);
        StyleCard(_dashCamCard, p);
        StyleCard(_dashTrackCard, p);
        StyleCard(_micCard, p);
        StyleCard(_camCard, p);
        StyleCard(_privCard, p);
        StyleCard(_settingsCard, p);

        _dashHeroTitle.ForeColor = p.HeaderText;
        _dashHeroDesc.ForeColor = p.MutedText;
        _dashMicState.ForeColor = p.HeaderText;
        _dashMicVerified.ForeColor = p.MutedText;
        _dashCamState.ForeColor = p.HeaderText;
        _dashCamVerified.ForeColor = p.MutedText;
        _dashTrackState.ForeColor = p.HeaderText;
        _dashTrackVerified.ForeColor = p.MutedText;

        _micStatusTitle.ForeColor = p.HeaderText;
        _micStatusDetail.ForeColor = p.MutedText;
        _micExplainLabel.ForeColor = p.MutedText;

        _camStatusTitle.ForeColor = p.HeaderText;
        _camStatusDetail.ForeColor = p.MutedText;
        _camExplainLabel.ForeColor = p.MutedText;

        _privStatusTitle.ForeColor = p.HeaderText;
        _privStatusDetail.ForeColor = p.MutedText;
        _privExplainLabel.ForeColor = p.MutedText;

        _aboutLabel.ForeColor = p.MutedText;
        _startupCheckBox.ForeColor = p.BodyText;
        _minimizeToTrayCheckBox.ForeColor = p.BodyText;

        StylePrimaryButton(_dashToggleAllButton, p);
        StyleSecondaryButton(_dashRefreshButton, p);
        StyleSecondaryButton(_dashMicButton, p);
        StyleSecondaryButton(_dashCamButton, p);
        StyleSecondaryButton(_dashTrackButton, p);
        StylePrimaryButton(_micActionButton, p);
        StylePrimaryButton(_camActionButton, p);
        StyleSecondaryButton(_camRefreshButton, p);
        StylePrimaryButton(_privActionButton, p);
        StyleSecondaryButton(_clearActivityButton, p);
        StyleDangerButton(_settingsExitButton, p);

        StyleListView(_micRegistryList, p);
        StyleListView(_camDevicesList, p);
        StyleListView(_camRegistryList, p);
        StyleListView(_privSettingsList, p);
        StyleListView(_activityListView, p);

        _themeComboBox.BackColor = p.CardBack;
        _themeComboBox.ForeColor = p.BodyText;

        ApplyNavButtonColors();
        UpdateBannerVisuals();
    }

    private void ApplyNavButtonColors()
    {
        ThemePalette p = ThemePalette.ForTheme(_state.Theme);
        foreach (var pair in _navButtons)
        {
            bool selected = pair.Key == _activePage;
            pair.Value.BackColor = selected ? p.NavSelectedBack : p.SidebarBack;
            pair.Value.ForeColor = selected ? p.HeaderText : p.BodyText;
        }
    }

    private void UpdateBannerVisuals()
    {
        if (string.IsNullOrWhiteSpace(_bannerMessage))
        {
            _bannerPanel.Visible = false;
            return;
        }

        ThemePalette p = ThemePalette.ForTheme(_state.Theme);
        (_bannerPanel.BackColor, _bannerLabel.ForeColor) = _bannerLevel switch
        {
            ActivityLevel.Error => (p.DangerBack, p.DangerText),
            ActivityLevel.Success => (p.SuccessBack, p.SuccessText),
            _ => (p.WarningBack, p.WarningText)
        };

        _bannerDismissButton.BackColor = _bannerPanel.BackColor;
        _bannerDismissButton.ForeColor = _bannerLabel.ForeColor;
        _bannerLabel.Text = _bannerMessage;
        _bannerPanel.Visible = true;
    }

    private (Panel Page, Panel HeroCard, Label HeroTitle, Label HeroDesc, Button ToggleAllBtn, Button RefreshBtn,
        Panel MicCard, Label MicState, Label MicVerified, Button MicBtn,
        Panel CamCard, Label CamState, Label CamVerified, Button CamBtn,
        Panel TrackCard, Label TrackState, Label TrackVerified, Button TrackBtn) BuildDashboardPage()
    {
        var page = new Panel();

        var hero = CreateCardPanel();
        hero.Dock = DockStyle.Top;
        hero.Height = 132;
        hero.Padding = new Padding(18);

        var heroTitle = new Label
        {
            Text = "Privacy Shield",
            Font = new Font("Segoe UI Semibold", 13f),
            AutoSize = true,
            Location = new Point(18, 16)
        };
        var heroDesc = new Label
        {
            Text = "Status",
            AutoSize = true,
            Location = new Point(18, 46)
        };

        var toggleBtn = CreateButton(220, 36);
        toggleBtn.Location = new Point(18, 80);
        toggleBtn.Click += async (_, _) => await RunOperationAsync(_toggleAll);

        var refreshBtn = CreateButton(175, 36);
        refreshBtn.Text = "Verify System State";
        refreshBtn.Location = new Point(250, 80);
        refreshBtn.Click += (_, _) =>
        {
            RefreshAll();
            _footerStatusLabel.Text = $"{DateTime.Now:HH:mm:ss} — Verified live Windows registry and camera devices.";
        };

        hero.Controls.Add(heroTitle);
        hero.Controls.Add(heroDesc);
        hero.Controls.Add(toggleBtn);
        hero.Controls.Add(refreshBtn);

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 200,
            ColumnCount = 3,
            RowCount = 1,
            Padding = new Padding(0, 14, 0, 0)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));

        (Panel micCard, Label micState, Label micVerified, Button micBtn) =
            BuildQuickCard("Microphone", async () => await RunOperationAsync(_toggleMicrophone));
        (Panel camCard, Label camState, Label camVerified, Button camBtn) =
            BuildQuickCard("Camera", async () => await RunOperationAsync(_toggleCamera));
        (Panel trackCard, Label trackState, Label trackVerified, Button trackBtn) =
            BuildQuickCard("Windows Privacy", async () => await RunOperationAsync(_toggleTracking));

        grid.Controls.Add(micCard, 0, 0);
        grid.Controls.Add(camCard, 1, 0);
        grid.Controls.Add(trackCard, 2, 0);

        page.Controls.Add(grid);
        page.Controls.Add(hero);

        return (page, hero, heroTitle, heroDesc, toggleBtn, refreshBtn,
            micCard, micState, micVerified, micBtn,
            camCard, camState, camVerified, camBtn,
            trackCard, trackState, trackVerified, trackBtn);
    }

    private (Panel Card, Label StateLabel, Label VerifiedLabel, Button ActionButton) BuildQuickCard(
        string title,
        Func<Task> onClick)
    {
        var card = CreateCardPanel();
        card.Dock = DockStyle.Fill;
        card.Margin = new Padding(0, 0, 10, 0);
        card.Padding = new Padding(14);

        var titleLbl = new Label
        {
            Text = title,
            Font = _fontCardTitle,
            AutoSize = true,
            Location = new Point(14, 14)
        };

        var stateLbl = new Label
        {
            Text = "Allowed",
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(14, 42)
        };

        var verifiedLbl = new Label
        {
            Text = "Verified: ...",
            AutoSize = false,
            Size = new Size(195, 36),
            Location = new Point(14, 72)
        };

        var btn = CreateButton(170, 34);
        btn.Location = new Point(14, 124);
        btn.Click += async (_, _) => await onClick();

        card.Controls.Add(titleLbl);
        card.Controls.Add(stateLbl);
        card.Controls.Add(verifiedLbl);
        card.Controls.Add(btn);

        return (card, stateLbl, verifiedLbl, btn);
    }

    private (Panel Page, Panel Card, Label Title, Label Detail, Label Explain, Button ActionBtn, ListView RegistryList) BuildMicrophonePage()
    {
        var page = new Panel();
        var card = CreateCardPanel();
        card.Dock = DockStyle.Top;
        card.Height = 165;

        var title = new Label { Font = _fontCardTitle, AutoSize = true, Location = new Point(18, 16) };
        var detail = new Label { AutoSize = true, Location = new Point(18, 44) };
        var explain = new Label
        {
            Text = "Modifies Windows CapabilityAccessManager microphone permissions (HKLM & HKCU). Your previous values are backed up before blocking so they can be restored accurately. Microphone volume and mute state are never altered.",
            Size = new Size(640, 42),
            Location = new Point(18, 70)
        };
        var btn = CreateButton(190, 36);
        btn.Location = new Point(18, 114);
        btn.Click += async (_, _) => await RunOperationAsync(_toggleMicrophone);

        card.Controls.Add(title);
        card.Controls.Add(detail);
        card.Controls.Add(explain);
        card.Controls.Add(btn);

        var list = CreateRegistryListView();
        list.Dock = DockStyle.Fill;

        var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 12, 0, 0) };
        listHost.Controls.Add(list);

        page.Controls.Add(listHost);
        page.Controls.Add(card);
        return (page, card, title, detail, explain, btn, list);
    }

    private (Panel Page, Panel Card, Label Title, Label Detail, Label Explain, Button ActionBtn, Button RefreshBtn, ListView DevicesList, ListView RegistryList) BuildCameraPage()
    {
        var page = new Panel();
        var card = CreateCardPanel();
        card.Dock = DockStyle.Top;
        card.Height = 165;

        var title = new Label { Font = _fontCardTitle, AutoSize = true, Location = new Point(18, 16) };
        var detail = new Label { AutoSize = true, Location = new Point(18, 44) };
        var explain = new Label
        {
            Text = "Blocks Windows camera app access (HKLM & HKCU) and disables connected Camera-class devices via pnputil.exe. Each disabled device ID is tracked incrementally so multi-camera setups restore cleanly.",
            Size = new Size(640, 42),
            Location = new Point(18, 70)
        };

        var btn = CreateButton(180, 36);
        btn.Location = new Point(18, 114);
        btn.Click += async (_, _) => await RunOperationAsync(_toggleCamera);

        var refreshBtn = CreateButton(160, 36);
        refreshBtn.Text = "Refresh Devices";
        refreshBtn.Location = new Point(210, 114);
        refreshBtn.Click += (_, _) => RefreshAll();

        card.Controls.Add(title);
        card.Controls.Add(detail);
        card.Controls.Add(explain);
        card.Controls.Add(btn);
        card.Controls.Add(refreshBtn);

        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 2,
            ColumnCount = 1,
            Padding = new Padding(0, 12, 0, 0)
        };
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 45));

        var devicesList = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            BorderStyle = BorderStyle.FixedSingle
        };
        devicesList.Columns.Add("Connected Camera Device", 210);
        devicesList.Columns.Add("Instance ID", 250);
        devicesList.Columns.Add("Windows Status", 100);
        devicesList.Columns.Add("Managed by App", 130);

        var regList = CreateRegistryListView();
        regList.Dock = DockStyle.Fill;

        split.Controls.Add(devicesList, 0, 0);
        split.Controls.Add(regList, 0, 1);

        page.Controls.Add(split);
        page.Controls.Add(card);
        return (page, card, title, detail, explain, btn, refreshBtn, devicesList, regList);
    }

    private (Panel Page, Panel Card, Label Title, Label Detail, Label Explain, Button ActionBtn, ListView SettingsList) BuildPrivacyPage()
    {
        var page = new Panel();
        var card = CreateCardPanel();
        card.Dock = DockStyle.Top;
        card.Height = 165;

        var title = new Label { Font = _fontCardTitle, AutoSize = true, Location = new Point(18, 16) };
        var detail = new Label { AutoSize = true, Location = new Point(18, 44) };
        var explain = new Label
        {
            Text = "Manages Location access, Advertising ID, AllowTelemetry policy, and Activity History publishing. Windows service startup types are never modified. Some Windows editions restrict AllowTelemetry=0 to Enterprise/Education.",
            Size = new Size(640, 42),
            Location = new Point(18, 70)
        };
        var btn = CreateButton(220, 36);
        btn.Location = new Point(18, 114);
        btn.Click += async (_, _) => await RunOperationAsync(_toggleTracking);

        card.Controls.Add(title);
        card.Controls.Add(detail);
        card.Controls.Add(explain);
        card.Controls.Add(btn);

        var list = CreateRegistryListView();
        list.Dock = DockStyle.Fill;

        var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 12, 0, 0) };
        listHost.Controls.Add(list);

        page.Controls.Add(listHost);
        page.Controls.Add(card);
        return (page, card, title, detail, explain, btn, list);
    }

    private (Panel Page, ListView ActivityList, Button ClearBtn) BuildActivityPage()
    {
        var page = new Panel();

        var topBar = new Panel { Dock = DockStyle.Top, Height = 44 };
        var clearBtn = CreateButton(130, 32);
        clearBtn.Text = "Clear Log";
        clearBtn.Location = new Point(0, 4);
        clearBtn.Click += (_, _) =>
        {
            _activityLog.Clear();
            RefreshActivityList();
        };
        topBar.Controls.Add(clearBtn);

        var list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            BorderStyle = BorderStyle.FixedSingle
        };
        list.Columns.Add("Timestamp", 145);
        list.Columns.Add("Level", 80);
        list.Columns.Add("Operation", 180);
        list.Columns.Add("Details", 290);

        page.Controls.Add(list);
        page.Controls.Add(topBar);
        return (page, list, clearBtn);
    }

    private (Panel Page, Panel Card, CheckBox StartupChk, CheckBox MinimizeChk, ComboBox ThemeBox, Label AboutLbl, Button ExitBtn) BuildSettingsPage()
    {
        var page = new Panel();
        var card = CreateCardPanel();
        card.Dock = DockStyle.Top;
        card.Height = 320;

        var startupChk = new CheckBox
        {
            Text = "Run PrivacyShield automatically when Windows starts",
            AutoSize = true,
            Location = new Point(20, 22)
        };
        startupChk.CheckedChanged += (_, _) =>
        {
            if (!_suppressUiEvents)
            {
                _setStartupEnabled(startupChk.Checked);
            }
        };

        var minimizeChk = new CheckBox
        {
            Text = "Minimize to system tray when closing the window",
            AutoSize = true,
            Location = new Point(20, 56)
        };
        minimizeChk.CheckedChanged += (_, _) =>
        {
            if (!_suppressUiEvents)
            {
                _setMinimizeToTray(minimizeChk.Checked);
            }
        };

        var themeLabel = new Label
        {
            Text = "Appearance theme:",
            AutoSize = true,
            Location = new Point(20, 98)
        };

        var themeBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 160,
            Location = new Point(160, 94)
        };
        themeBox.Items.Add(ThemePreference.Light);
        themeBox.Items.Add(ThemePreference.Dark);
        themeBox.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressUiEvents && themeBox.SelectedItem is ThemePreference selected)
            {
                _setTheme(selected);
                ApplyTheme();
                RefreshState();
            }
        };

        string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.1.0";
        var aboutLbl = new Label
        {
            Text = $"PrivacyShield v{version}\nState file: {_stateFilePath}\nLicense: MIT (https://github.com/mo1brahim/PrivacyShield)",
            Size = new Size(620, 64),
            Location = new Point(20, 144)
        };

        var exitBtn = CreateButton(180, 36);
        exitBtn.Text = "Exit PrivacyShield";
        exitBtn.Location = new Point(20, 232);
        exitBtn.Click += (_, _) => _exitApplication();

        card.Controls.Add(startupChk);
        card.Controls.Add(minimizeChk);
        card.Controls.Add(themeLabel);
        card.Controls.Add(themeBox);
        card.Controls.Add(aboutLbl);
        card.Controls.Add(exitBtn);

        page.Controls.Add(card);
        return (page, card, startupChk, minimizeChk, themeBox, aboutLbl, exitBtn);
    }

    private async Task RunOperationAsync(Func<Task<OperationResult?>> action)
    {
        OperationResult? result = await action();
        if (result != null)
        {
            RecordOperation(result);
        }

        RefreshAll();
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_allowClose || e.CloseReason == CloseReason.ApplicationExitCall || e.CloseReason == CloseReason.WindowsShutDown)
        {
            return;
        }

        if (_state.MinimizeToTrayOnClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            _exitApplication();
        }
    }

    private static string BuildOperationDetails(OperationResult result)
    {
        var parts = new List<string> { result.Summary };
        if (result.Warnings.Count > 0)
        {
            parts.Add("Warnings: " + string.Join(" | ", result.Warnings));
        }

        if (result.Errors.Count > 0)
        {
            parts.Add("Errors: " + string.Join(" | ", result.Errors));
        }

        return string.Join(" ", parts);
    }

    private Label CreateBadgeLabel() => new()
    {
        AutoSize = true,
        Font = _fontBadge,
        Padding = new Padding(8, 4, 8, 4),
        Margin = new Padding(6, 0, 0, 0)
    };

    private static Panel CreateCardPanel() => new()
    {
        BorderStyle = BorderStyle.FixedSingle,
        Padding = new Padding(16)
    };

    private static Button CreateButton(int width, int height) => new()
    {
        Size = new Size(width, height),
        FlatStyle = FlatStyle.Flat,
        Cursor = Cursors.Hand
    };

    private static ListView CreateRegistryListView()
    {
        var list = new ListView
        {
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            BorderStyle = BorderStyle.FixedSingle
        };
        list.Columns.Add("Setting", 170);
        list.Columns.Add("Registry Key", 230);
        list.Columns.Add("Current Value", 100);
        list.Columns.Add("Saved Original", 110);
        list.Columns.Add("Verified Status", 110);
        return list;
    }

    private static void StyleCard(Panel card, ThemePalette p) => card.BackColor = p.CardBack;

    private static void StylePrimaryButton(Button btn, ThemePalette p)
    {
        btn.BackColor = p.Accent;
        btn.ForeColor = p.AccentText;
        btn.FlatAppearance.BorderSize = 0;
    }

    private static void StyleSecondaryButton(Button btn, ThemePalette p)
    {
        btn.BackColor = p.SecondaryButtonBack;
        btn.ForeColor = p.SecondaryButtonText;
        btn.FlatAppearance.BorderColor = p.CardBorder;
        btn.FlatAppearance.BorderSize = 1;
    }

    private static void StyleDangerButton(Button btn, ThemePalette p)
    {
        btn.BackColor = p.DangerBack;
        btn.ForeColor = p.DangerText;
        btn.FlatAppearance.BorderSize = 0;
    }

    private static void StyleListView(ListView list, ThemePalette p)
    {
        list.BackColor = p.CardBack;
        list.ForeColor = p.BodyText;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _fontRegular.Dispose();
            _fontMedium.Dispose();
            _fontHeading.Dispose();
            _fontCardTitle.Dispose();
            _fontBadge.Dispose();
        }

        base.Dispose(disposing);
    }
}
