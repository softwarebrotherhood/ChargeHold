using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Media;
using System.Windows;
using ChargeHold.Core.Models;
using ChargeHold.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ChargeHold.UI.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly AppSettingsService _settingsService;
    private BatteryManager? _batteryManager;
    private bool _isInitializing = true;
    private bool _isApplying;

    public event Action<string, string>? TrayNotificationRequested;

    // Navigation: Dashboard (clean everyday view) vs Settings & Advanced
    [ObservableProperty]
    private bool _isDashboardTab = true;

    [ObservableProperty]
    private bool _isSettingsTab;

    // First-launch & polite Donate/Support overlay state
    public bool WasFirstLaunch { get; private set; }
    private bool _supportPromptShownThisSession;

    [ObservableProperty]
    private bool _isDonateDialogVisible;

    [ObservableProperty]
    private bool _isGraphExpanded = true;

    // Battery Hero State
    [ObservableProperty]
    private int _batteryPercentage;

    [ObservableProperty]
    private int _healthPercentage = 100;

    [ObservableProperty]
    private string _healthColor = "#10B981";

    [ObservableProperty]
    private string _capacityStats = "Reading pack...";

    [ObservableProperty]
    private string _cycleCountText = "Reading...";

    [ObservableProperty]
    private string _voltageText = "-- V";

    [ObservableProperty]
    private string _powerRateText = "Detecting...";

    [ObservableProperty]
    private bool _isTravelMode;

    [ObservableProperty]
    private string _statusDescription = "Detecting hardware controller...";

    [ObservableProperty]
    private bool _isPluggedIn;

    [ObservableProperty]
    private bool _isCharging;

    [ObservableProperty]
    private int _selectedThreshold = 80;

    [ObservableProperty]
    private string _activeModeTitle = "Battery Health (80%)";

    // Hardware & Mode Transparency
    [ObservableProperty]
    private bool _isHardwareControlled;

    [ObservableProperty]
    private string _controlModeBadgeText = "Detecting...";

    [ObservableProperty]
    private string _controlModeBadgeColor = "#64748B";

    [ObservableProperty]
    private string _hardwareInfo = "Scanning laptop firmware...";

    [ObservableProperty]
    private string _capabilityNote = string.Empty;

    [ObservableProperty]
    private bool _isAdministrator = AutoStartService.IsAdministrator();

    [ObservableProperty]
    private bool _showElevationPrompt;

    // Dual-Battery State (Issue #3)
    [ObservableProperty]
    private bool _hasMultipleBatteries;

    [ObservableProperty]
    private int _batteryTargetIndex; // 0 = Both, 1 = Battery 1, 2 = Battery 2

    [ObservableProperty]
    private string _batteryTargetLabel = "All Batteries (Both)";

    // Custom & Hysteresis Sliders (Advanced Settings)
    [ObservableProperty]
    private bool _supportsCustomThreshold;

    [ObservableProperty]
    private int _minThreshold = 40;

    [ObservableProperty]
    private int _maxThreshold = 100;

    [ObservableProperty]
    private int _customStopThreshold = 80;

    [ObservableProperty]
    private int _customStartThreshold = 75;

    // Fluent In-App Banner (replaces legacy MessageBox.Show)
    [ObservableProperty]
    private bool _isBannerVisible;

    [ObservableProperty]
    private string _bannerMessage = string.Empty;

    [ObservableProperty]
    private string _bannerAccentColor = "#10B981";

    [ObservableProperty]
    private string _statusFeedback = "Initializing...";

    // Settings (Persisted via AppSettingsService)
    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private bool _startMinimized;

    [ObservableProperty]
    private bool _minimizeToTrayOnClose = true;

    [ObservableProperty]
    private bool _enableNotifications = true;

    [ObservableProperty]
    private bool _enableAlertSound = true;

    [ObservableProperty]
    private bool _notifyLowBattery = true;

    [ObservableProperty]
    private int _lowBatteryThreshold = 20;

    [ObservableProperty]
    private bool _notifyChargeReached = true;

    [ObservableProperty]
    private bool _notifyPlugUnplug = true;

    [ObservableProperty]
    private string _currentTheme = "System";

    // Graph Telemetry
    [ObservableProperty]
    private string _graphMode = "Watts";

    [ObservableProperty]
    private bool _isWattsGraphMode = true;

    [ObservableProperty]
    private bool _isPercentageGraphMode;

    [ObservableProperty]
    private string _currentPowerWatts = "0.0 W";

    [ObservableProperty]
    private string _averageDrainText = "--";

    [ObservableProperty]
    private string _peakChargeText = "--";

    [ObservableProperty]
    private string _graphModeLabel = "Live Power Flow (Watts)";

    [ObservableProperty]
    private List<BatteryTelemetryPoint> _telemetryHistory = new();

    public ObservableCollection<ThresholdItemViewModel> ThresholdOptions { get; } = new();
    public ObservableCollection<BatteryUnitSnapshot> BatteryUnits { get; } = new();

    public MainViewModel()
    {
        _settingsService = new AppSettingsService();
        var saved = _settingsService.Load();

        WasFirstLaunch = !saved.HasCompletedFirstLaunch;
        saved.HasCompletedFirstLaunch = true;
        saved.LaunchCount = Math.Max(0, saved.LaunchCount) + 1;
        _settingsService.Save(saved);

        _currentTheme = saved.Theme;
        _startWithWindows = AutoStartService.IsAutoStartEnabled();
        _startMinimized = saved.StartMinimized || AutoStartService.IsAutoStartMinimized();
        _minimizeToTrayOnClose = saved.MinimizeToTrayOnClose;
        _enableNotifications = saved.EnableNotifications;
        _enableAlertSound = saved.EnableAlertSound;
        _notifyLowBattery = saved.NotifyLowBattery;
        _lowBatteryThreshold = Math.Clamp(saved.LowBatteryThreshold, 10, 40);
        _notifyChargeReached = saved.NotifyChargeReached;
        _notifyPlugUnplug = saved.NotifyPlugUnplug;
        _selectedThreshold = saved.SavedThresholdPercentage;
        _customStopThreshold = Math.Clamp(saved.SavedThresholdPercentage, 40, 100);
        _customStartThreshold = Math.Clamp(saved.SavedStartThresholdPercentage, 30, Math.Max(30, _customStopThreshold - 5));
        _batteryTargetIndex = saved.BatteryTargetIndex;
        _batteryTargetLabel = FormatTargetLabel(_batteryTargetIndex);
        _isTravelMode = saved.IsTravelModeActive;
        _graphMode = saved.PreferredGraphMode;
        _isWattsGraphMode = _graphMode == "Watts";
        _isPercentageGraphMode = _graphMode == "Percentage";
        _graphModeLabel = _isWattsGraphMode ? "Live Power Flow (Watts)" : "Battery Level (%)";

        _isInitializing = false;
        _ = InitializeAsync();
    }

    public void CheckAutoSupportPrompt()
    {
        if (_supportPromptShownThisSession || IsDonateDialogVisible) return;
        var s = _batteryManager?.Settings ?? _settingsService.Load();
        if (s.ShouldShowSupportPrompt(DateTime.UtcNow))
        {
            _supportPromptShownThisSession = true;
            IsDonateDialogVisible = true;
        }
    }

    [RelayCommand]
    public void OpenDonateDialog()
    {
        IsDonateDialogVisible = true;
    }

    [RelayCommand]
    public void DonateNow()
    {
        IsDonateDialogVisible = false;
        var s = _batteryManager?.Settings ?? _settingsService.Load();
        s.SupportPromptDismissed = true;
        s.LastSupportPromptUtc = DateTime.UtcNow;
        _settingsService.Save(s);
        OpenUrl("https://ko-fi.com/softwarebrotherhood");
    }

    [RelayCommand]
    public void StarOnGitHub()
    {
        IsDonateDialogVisible = false;
        var s = _batteryManager?.Settings ?? _settingsService.Load();
        s.LastSupportPromptUtc = DateTime.UtcNow;
        _settingsService.Save(s);
        OpenUrl("https://github.com/softwarebrotherhood/ChargeHold");
    }

    [RelayCommand]
    public void SnoozeDonateDialog()
    {
        IsDonateDialogVisible = false;
        var s = _batteryManager?.Settings ?? _settingsService.Load();
        s.LastSupportPromptUtc = DateTime.UtcNow;
        _settingsService.Save(s);
    }

    [RelayCommand]
    public void DismissDonateForever()
    {
        IsDonateDialogVisible = false;
        var s = _batteryManager?.Settings ?? _settingsService.Load();
        s.SupportPromptDismissed = true;
        s.LastSupportPromptUtc = DateTime.UtcNow;
        _settingsService.Save(s);
    }

    private async Task InitializeAsync()
    {
        // Offload WMI hardware detection off the UI thread for instant window launch!
        var manager = await Task.Run(() => new BatteryManager(_settingsService));
        _batteryManager = manager;

        manager.SnapshotUpdated += OnSnapshotUpdated;
        manager.AlertEventTriggered += OnAlertEventTriggered;
        manager.TravelModeStateChanged += state => Application.Current?.Dispatcher?.Invoke(() => IsTravelMode = state);
        manager.TelemetryService.HistoryUpdated += OnHistoryUpdated;

        ApplyProviderMetadata(manager);

        manager.StartMonitoring();
        var snap = await Task.Run(() => manager.RefreshSnapshotAsync());
        Application.Current?.Dispatcher?.Invoke(() =>
        {
            UpdateFromSnapshot(snap);
            OnHistoryUpdated();
            StatusFeedback = "Ready";
        });
    }

    private void ApplyProviderMetadata(BatteryManager manager)
    {
        Application.Current?.Dispatcher?.Invoke(() =>
        {
            var provider = manager.ActiveProvider;
            IsHardwareControlled = manager.IsHardwareControlled;
            HardwareInfo = $"{manager.MachineManufacturer} {manager.MachineModel} • {provider.ProviderName}";
            CapabilityNote = provider.CapabilityNote;
            SupportsCustomThreshold = provider.SupportsCustomThreshold;
            MinThreshold = provider.MinThreshold;
            MaxThreshold = provider.MaxThreshold;
            CustomStopThreshold = Math.Clamp(SelectedThreshold, MinThreshold, MaxThreshold);
            ShowElevationPrompt = !IsAdministrator;

            if (IsHardwareControlled)
            {
                ControlModeBadgeText = "BIOS Hardware Control";
                ControlModeBadgeColor = "#10B981";
            }
            else
            {
                ControlModeBadgeText = "Smart Alert Mode";
                ControlModeBadgeColor = "#F59E0B";
            }

            ThresholdOptions.Clear();
            foreach (var opt in provider.SupportedThresholds)
            {
                ThresholdOptions.Add(new ThresholdItemViewModel(
                    opt.Percentage,
                    opt.Label,
                    opt.Description,
                    opt.RawVendorValue,
                    opt.Percentage == SelectedThreshold));
            }
        });
    }

    private void OnSnapshotUpdated(BatterySnapshot snap)
    {
        Application.Current?.Dispatcher?.Invoke(() => UpdateFromSnapshot(snap));
    }

    private void UpdateFromSnapshot(BatterySnapshot snap)
    {
        BatteryPercentage = snap.ChargePercentage;
        HealthPercentage = snap.HealthPercentage;
        IsPluggedIn = snap.IsPluggedIn;
        IsCharging = snap.IsCharging;
        SelectedThreshold = snap.CurrentThresholdPercentage;
        ActiveModeTitle = snap.ActiveModeLabel;
        HasMultipleBatteries = snap.HasMultipleBatteries;

        BatteryUnits.Clear();
        foreach (var unit in snap.Batteries)
        {
            BatteryUnits.Add(unit);
        }

        HealthColor = HealthPercentage switch
        {
            >= 80 => "#10B981",
            >= 60 => "#F59E0B",
            _ => "#EF4444"
        };

        if (snap.DesignCapacityMWh > 0 && snap.FullChargeCapacityMWh > 0)
        {
            double fullWh = Math.Round(snap.FullChargeCapacityMWh / 1000.0, 1);
            double designWh = Math.Round(snap.DesignCapacityMWh / 1000.0, 1);
            CapacityStats = $"{fullWh} Wh / {designWh} Wh";
        }
        else
        {
            CapacityStats = "Standard Pack";
        }

        CycleCountText = snap.CycleCount >= 0 ? $"{snap.CycleCount:N0} cycles" : "Smart Pack";
        VoltageText = snap.VoltageVolts > 0 ? $"{snap.VoltageVolts:F2} V" : "-- V";

        if (snap.RateWatts > 0)
        {
            PowerRateText = $"+{snap.RateWatts:F1} W (Charging)";
        }
        else if (snap.RateWatts < 0)
        {
            PowerRateText = $"{snap.RateWatts:F1} W (Discharging)";
        }
        else if (snap.IsPluggedIn && !snap.IsCharging)
        {
            PowerRateText = "AC Passthrough (0.0 W)";
        }
        else
        {
            PowerRateText = "Idle (0.0 W)";
        }

        string holdWord = IsHardwareControlled ? "Charge held at" : "Alert set at";
        StatusDescription = (IsPluggedIn, IsCharging) switch
        {
            (true, true) => $"Charging ({BatteryPercentage}%) • AC Connected",
            (true, false) => $"Plugged in • {holdWord} {SelectedThreshold}%",
            (false, _) => $"On Battery ({BatteryPercentage}%) • Discharging"
        };

        foreach (var item in ThresholdOptions)
        {
            item.IsActive = item.Percentage == SelectedThreshold;
        }
    }

    private void OnAlertEventTriggered(BatteryAlertEvent alert)
    {
        Application.Current?.Dispatcher?.Invoke(() =>
        {
            StatusFeedback = alert.Message;
            ShowBanner(alert.Message, alert.AccentHex);

            if (EnableNotifications)
            {
                TrayNotificationRequested?.Invoke(alert.Title, alert.Message);
            }

            if (EnableAlertSound && alert.PlayChime)
            {
                try { SystemSounds.Asterisk.Play(); } catch { }
            }
        });
    }

    public async Task HandlePowerModeChangedAsync()
    {
        if (_batteryManager == null) return;
        try
        {
            // Give Windows ACPI/WMI a brief moment to update AC online state
            await Task.Delay(200);
            var snap = await Task.Run(() => _batteryManager.RefreshSnapshotAsync());
            Application.Current?.Dispatcher?.Invoke(() => UpdateFromSnapshot(snap));
        }
        catch { }
    }

    private void ShowBanner(string message, string accentHex)
    {
        BannerMessage = message;
        BannerAccentColor = accentHex;
        IsBannerVisible = true;
    }

    [RelayCommand]
    public void DismissBanner() => IsBannerVisible = false;

    [RelayCommand]
    public void SwitchTab(string tab)
    {
        IsDashboardTab = tab == "Dashboard";
        IsSettingsTab = tab == "Settings";
    }

    [RelayCommand]
    public void ToggleGraphVisibility() => IsGraphExpanded = !IsGraphExpanded;

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_isInitializing) return;
        AutoStartService.SetAutoStart(value, StartMinimized);
        StatusFeedback = value
            ? (StartMinimized ? "Auto-start enabled (starts minimized to tray)." : "Auto-start with Windows enabled.")
            : "Auto-start disabled.";
    }

    partial void OnStartMinimizedChanged(bool value)
    {
        if (_isInitializing) return;
        SaveCurrentSettings();
        if (StartWithWindows)
        {
            AutoStartService.SetAutoStart(true, value);
        }
        StatusFeedback = value ? "ChargeHold will start minimized to the system tray." : "ChargeHold will open normally on startup.";
    }

    partial void OnMinimizeToTrayOnCloseChanged(bool value)
    {
        if (_isInitializing) return;
        SaveCurrentSettings();
    }

    partial void OnEnableNotificationsChanged(bool value)
    {
        if (_isInitializing) return;
        SaveCurrentSettings();
    }

    partial void OnEnableAlertSoundChanged(bool value)
    {
        if (_isInitializing) return;
        SaveCurrentSettings();
    }

    partial void OnNotifyLowBatteryChanged(bool value)
    {
        if (_isInitializing) return;
        SaveCurrentSettings();
        if (value) _batteryManager?.ResetLowAlertCycle();
    }

    partial void OnLowBatteryThresholdChanged(int value)
    {
        if (_isInitializing) return;
        SaveCurrentSettings();
        _batteryManager?.ResetLowAlertCycle();
    }

    partial void OnNotifyChargeReachedChanged(bool value)
    {
        if (_isInitializing) return;
        SaveCurrentSettings();
        if (value) _batteryManager?.ResetHighAlertCycle();
    }

    partial void OnNotifyPlugUnplugChanged(bool value)
    {
        if (_isInitializing) return;
        SaveCurrentSettings();
    }

    partial void OnCustomStopThresholdChanged(int value)
    {
        if (CustomStartThreshold > value - 5)
        {
            CustomStartThreshold = Math.Max(30, value - 5);
        }
    }

    private void SaveCurrentSettings()
    {
        var s = _batteryManager?.Settings ?? _settingsService.Load();
        s.Theme = CurrentTheme;
        s.StartMinimized = StartMinimized;
        s.MinimizeToTrayOnClose = MinimizeToTrayOnClose;
        s.EnableNotifications = EnableNotifications;
        s.EnableAlertSound = EnableAlertSound;
        s.NotifyLowBattery = NotifyLowBattery;
        s.LowBatteryThreshold = Math.Clamp(LowBatteryThreshold, 10, 40);
        s.NotifyChargeReached = NotifyChargeReached;
        s.NotifyPlugUnplug = NotifyPlugUnplug;
        s.BatteryTargetIndex = BatteryTargetIndex;
        s.PreferredGraphMode = GraphMode;
        _settingsService.Save(s);
    }

    [RelayCommand]
    public void CycleBatteryTarget()
    {
        BatteryTargetIndex = (BatteryTargetIndex + 1) % 3;
        BatteryTargetLabel = FormatTargetLabel(BatteryTargetIndex);
        SaveCurrentSettings();
        StatusFeedback = $"Target set to: {BatteryTargetLabel}";
    }

    private static string FormatTargetLabel(int idx) => idx switch
    {
        1 => "Battery 1 (Internal)",
        2 => "Battery 2 (External)",
        _ => "All Batteries (Both)"
    };

    [RelayCommand]
    public async Task SetThresholdAsync(int percentage)
    {
        await ApplyThresholdInternalAsync(percentage, null);
    }

    [RelayCommand]
    public async Task ApplyCustomThresholdAsync()
    {
        await ApplyThresholdInternalAsync(CustomStopThreshold, CustomStartThreshold);
    }

    private async Task ApplyThresholdInternalAsync(int stopPercentage, int? startPercentage)
    {
        if (_isApplying || _batteryManager == null) return;
        _isApplying = true;

        int previousThreshold = SelectedThreshold;
        string previousModeTitle = ActiveModeTitle;

        SelectedThreshold = stopPercentage;
        var selectedOpt = ThresholdOptions.FirstOrDefault(t => t.Percentage == stopPercentage);
        ActiveModeTitle = selectedOpt?.Label ?? (IsHardwareControlled ? $"Custom Limit ({stopPercentage}%)" : $"Alert at {stopPercentage}%");

        foreach (var item in ThresholdOptions)
        {
            item.IsActive = item.Percentage == stopPercentage;
        }

        StatusFeedback = IsHardwareControlled
            ? $"Applying {stopPercentage}% hardware limit..."
            : $"Saving {stopPercentage}% alert threshold...";

        bool success = false;
        try
        {
            success = await Task.Run(() => _batteryManager.SetThresholdAsync(stopPercentage, startPercentage, BatteryTargetIndex));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MainViewModel] SetThreshold error: {ex.Message}");
            success = false;
        }
        finally
        {
            _isApplying = false;
        }

        if (success)
        {
            if (stopPercentage <= MaxThreshold)
            {
                CustomStopThreshold = Math.Clamp(stopPercentage, MinThreshold, MaxThreshold);
            }

            string targetNote = HasMultipleBatteries ? $" ({BatteryTargetLabel})" : string.Empty;
            if (IsHardwareControlled)
            {
                string msg = $"Hardware charge limit set to {stopPercentage}%{targetNote}. Saved to firmware & settings.";
                StatusFeedback = $"Active: {stopPercentage}% BIOS limit";
                ShowBanner(msg, "#10B981");
            }
            else
            {
                string msg = $"Alert threshold saved at {stopPercentage}%{targetNote}. You will be notified when reached (persists across restarts).";
                StatusFeedback = $"Active: {stopPercentage}% Smart Alert";
                ShowBanner(msg, "#F59E0B");
            }
        }
        else
        {
            SelectedThreshold = previousThreshold;
            ActiveModeTitle = previousModeTitle;
            foreach (var item in ThresholdOptions)
            {
                item.IsActive = item.Percentage == previousThreshold;
            }

            StatusFeedback = "Failed to apply threshold.";
            string hint = IsAdministrator
                ? "Your BIOS may have WMI battery control locked or requires the OEM power driver."
                : "Administrator privileges are required for BIOS/EC threshold writes. Click 'Restart as Admin' in Settings.";
            ShowBanner($"Could not apply {stopPercentage}% limit. {hint}", "#EF4444");
        }
    }

    [RelayCommand]
    public async Task ToggleTravelModeAsync()
    {
        if (_batteryManager == null) return;

        if (IsTravelMode)
        {
            StatusFeedback = "Canceling Travel Mode...";
            bool success = await Task.Run(() => _batteryManager.CancelTravelModeAsync());
            if (success)
            {
                IsTravelMode = false;
                string msg = $"Travel Mode canceled. Charge limit restored to {_batteryManager.TravelRestoreThreshold}%.";
                StatusFeedback = msg;
                ShowBanner(msg, "#10B981");
            }
        }
        else
        {
            StatusFeedback = "Activating Travel Mode (100% Top-Up)...";
            bool success = await Task.Run(() => _batteryManager.ActivateTravelModeAsync());
            if (success)
            {
                IsTravelMode = true;
                string msg = $"Travel Mode active: charging to 100%. Will auto-restore {_batteryManager.TravelRestoreThreshold}% on unplug.";
                StatusFeedback = "Travel Mode active (100% Top-Up)";
                ShowBanner(msg, "#38BDF8");
            }
            else
            {
                ShowBanner("Could not activate Travel Mode. Try running ChargeHold as Administrator.", "#EF4444");
            }
        }
    }

    [RelayCommand]
    public async Task GenerateBatteryReportAsync()
    {
        StatusFeedback = "Generating Windows battery health report...";
        string? reportPath = await BatteryReportService.GenerateReportAsync();
        if (!string.IsNullOrEmpty(reportPath))
        {
            StatusFeedback = "Battery report opened in browser.";
            BatteryReportService.OpenReport(reportPath);
        }
        else
        {
            ShowBanner("Failed to generate report. powercfg may require Administrator privileges.", "#EF4444");
        }
    }

    [RelayCommand]
    public void CopyDiagnostics()
    {
        if (_batteryManager == null) return;
        try
        {
            string json = _batteryManager.ExportSanitizedDiagnosticsJson();
            Clipboard.SetText(json);
            ShowBanner("Hardware diagnostics copied to clipboard (safe to paste in GitHub Issues).", "#10B981");
        }
        catch
        {
            ShowBanner("Could not copy diagnostics to clipboard.", "#EF4444");
        }
    }

    [RelayCommand]
    public async Task RedetectHardwareAsync()
    {
        if (_batteryManager == null) return;
        StatusFeedback = "Re-scanning hardware controllers...";
        await Task.Run(() => _batteryManager.RedetectHardware());
        ApplyProviderMetadata(_batteryManager);
        var snap = await Task.Run(() => _batteryManager.RefreshSnapshotAsync());
        UpdateFromSnapshot(snap);
        ShowBanner($"Hardware detected: {_batteryManager.ActiveProvider.ProviderName}", "#10B981");
    }

    [RelayCommand]
    public void RestartAsAdmin()
    {
        if (AutoStartService.RestartAsAdministrator())
        {
            Application.Current?.Shutdown();
        }
        else
        {
            ShowBanner("Administrator elevation was canceled.", "#F59E0B");
        }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (_batteryManager == null) return;
        StatusFeedback = "Refreshing battery state...";
        var snap = await Task.Run(() => _batteryManager.RefreshSnapshotAsync());
        UpdateFromSnapshot(snap);
        StatusFeedback = "Battery state updated.";
    }

    [RelayCommand]
    public void ToggleTheme()
    {
        CurrentTheme = CurrentTheme switch
        {
            "System" => "Dark",
            "Dark" => "Light",
            "Light" => "System",
            _ => "System"
        };

        SaveCurrentSettings();
        if (Application.Current?.MainWindow is MainWindow mw)
        {
            mw.ApplyTheme(CurrentTheme);
        }

        StatusFeedback = $"Theme: {CurrentTheme}";
    }

    [RelayCommand]
    public void SwitchGraphMode(string mode)
    {
        GraphMode = mode;
        IsWattsGraphMode = mode == "Watts";
        IsPercentageGraphMode = mode == "Percentage";
        GraphModeLabel = IsWattsGraphMode ? "Live Power Flow (Watts)" : "Battery Level (%)";
        SaveCurrentSettings();
    }

    private void OnHistoryUpdated()
    {
        if (_batteryManager == null) return;
        Application.Current?.Dispatcher?.Invoke(() =>
        {
            var svc = _batteryManager.TelemetryService;
            TelemetryHistory = svc.GetHistory().ToList();

            CurrentPowerWatts = svc.CurrentWatts switch
            {
                > 0 => $"+{svc.CurrentWatts:F1} W",
                < 0 => $"{svc.CurrentWatts:F1} W",
                _ => "0.0 W"
            };

            AverageDrainText = svc.AverageDrainWatts > 0 ? $"{svc.AverageDrainWatts:F1} W" : "--";
            PeakChargeText = svc.PeakChargingWatts > 0 ? $"+{svc.PeakChargingWatts:F1} W" : "--";
        });
    }

    [RelayCommand]
    public void OpenGitHub() => OpenUrl("https://github.com/softwarebrotherhood/ChargeHold");

    [RelayCommand]
    public void OpenSponsor() => OpenUrl("https://ko-fi.com/softwarebrotherhood");

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch { }
    }

    public void Dispose()
    {
        _batteryManager?.Dispose();
    }
}
