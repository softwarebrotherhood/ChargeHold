using System.Diagnostics;
using System.Management;
using System.Text.Json;
using ChargeHold.Core.Interfaces;
using ChargeHold.Core.Models;
using ChargeHold.Core.Providers;

namespace ChargeHold.Core.Services;

public class BatteryManager : IDisposable
{
    private readonly PeriodicTimer _timer = new(TimeSpan.FromSeconds(4));
    private CancellationTokenSource _cts = new();
    private Task? _monitorTask;

    public AppSettingsService SettingsService { get; }
    public AppSettings Settings { get; private set; }
    public IBatteryProvider ActiveProvider { get; private set; }
    public BatterySnapshot CurrentSnapshot { get; private set; }
    public bool IsHardwareControlled => ActiveProvider.Vendor != VendorType.Generic;
    public string MachineManufacturer { get; private set; } = "Unknown";
    public string MachineModel { get; private set; } = "PC";

    public event Action<BatterySnapshot>? SnapshotUpdated;
    public event Action<int, string>? ThresholdChanged;
    public event Action<string>? AlertTriggered;
    public event Action<BatteryAlertEvent>? AlertEventTriggered;
    public event Action<bool>? TravelModeStateChanged;

    public bool IsTravelModeActive
    {
        get => Settings.IsTravelModeActive;
        private set
        {
            if (Settings.IsTravelModeActive != value)
            {
                Settings.IsTravelModeActive = value;
                SettingsService.Save(Settings);
            }
        }
    }

    public int TravelRestoreThreshold
    {
        get => Settings.TravelRestoreThreshold;
        private set
        {
            Settings.TravelRestoreThreshold = Math.Clamp(value, 40, 95);
            SettingsService.Save(Settings);
        }
    }

    public BatteryTelemetryService TelemetryService { get; } = new();

    private readonly BatteryAlertEvaluator _alertEvaluator = new();
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public void ResetHighAlertCycle() => _alertEvaluator.ResetHighAlertCycle();
    public void ResetLowAlertCycle() => _alertEvaluator.ResetLowAlertCycle();

    public BatteryManager(AppSettingsService? settingsService = null)
    {
        SettingsService = settingsService ?? new AppSettingsService();
        Settings = SettingsService.Load();

        DetectHardware();
        ActiveProvider = ResolveProvider();
        CurrentSnapshot = WindowsBatteryReader.ReadSnapshot(
            Settings.SavedThresholdPercentage,
            ActiveProvider.SupportedThresholds.FirstOrDefault(t => t.Percentage == Settings.SavedThresholdPercentage)?.Label ?? $"{Settings.SavedThresholdPercentage}%",
            Settings.SavedStartThresholdPercentage,
            IsHardwareControlled);
        TelemetryService.RecordSnapshot(CurrentSnapshot);
    }

    private void DetectHardware()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("root\\CIMV2", "SELECT Manufacturer, Model FROM Win32_ComputerSystem");
            foreach (ManagementObject obj in searcher.Get())
            {
                MachineManufacturer = obj["Manufacturer"]?.ToString()?.Trim() ?? "Unknown";
                MachineModel = obj["Model"]?.ToString()?.Trim() ?? "PC";
                break;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[BatteryManager] Detection error: {ex.Message}");
        }
    }

    private IBatteryProvider ResolveProvider()
    {
        string mfg = MachineManufacturer.ToUpperInvariant();
        string model = MachineModel.ToUpperInvariant();

        if (mfg.Contains("HP") || mfg.Contains("HEWLETT"))
        {
            var hp = new HpBatteryProvider();
            if (hp.IsSupported) return hp;
        }

        if (mfg.Contains("ASUS") || mfg.Contains("ASUSTEK"))
        {
            var asus = new AsusBatteryProvider(Settings.SavedThresholdPercentage);
            if (asus.IsSupported) return asus;
        }

        if (mfg.Contains("LENOVO") || model.Contains("THINKPAD") || model.Contains("IDEAPAD") || model.Contains("LEGION"))
        {
            var lenovo = new LenovoBatteryProvider(Settings.SavedThresholdPercentage, Settings.SavedStartThresholdPercentage);
            if (lenovo.IsSupported) return lenovo;
        }

        if (mfg.Contains("DELL"))
        {
            var dell = new DellBatteryProvider();
            if (dell.IsSupported) return dell;
        }

        if (mfg.Contains("ACER"))
        {
            var acer = new AcerBatteryProvider();
            if (acer.IsSupported) return acer;
        }

        if (mfg.Contains("SURFACE") || model.Contains("SURFACE") || mfg.Contains("MICROSOFT"))
        {
            var surface = new SurfaceBatteryProvider();
            if (surface.IsSupported) return surface;
        }

        if (mfg.Contains("LG") || mfg.Contains("LG ELECTRONICS"))
        {
            var lg = new LgBatteryProvider();
            if (lg.IsSupported) return lg;
        }

        if (mfg.Contains("SAMSUNG"))
        {
            var samsung = new SamsungBatteryProvider();
            if (samsung.IsSupported) return samsung;
        }

        // Cross-probe drivers in case of OEM rebrands / custom SMBIOS strings
        var probeAsus = new AsusBatteryProvider(Settings.SavedThresholdPercentage);
        if (probeAsus.IsSupported) return probeAsus;

        var probeLenovo = new LenovoBatteryProvider(Settings.SavedThresholdPercentage, Settings.SavedStartThresholdPercentage);
        if (probeLenovo.IsSupported) return probeLenovo;

        // Honest software alert fallback with persisted user threshold (fixes GitHub Issue #2!)
        return new GenericFallbackProvider(Settings.SavedThresholdPercentage);
    }

    public void RedetectHardware()
    {
        WindowsBatteryReader.ClearCache();
        DetectHardware();
        ActiveProvider = ResolveProvider();
    }

    public void SaveSettings() => SettingsService.Save(Settings);

    public void StartMonitoring()
    {
        if (_monitorTask != null) return;
        _cts = new CancellationTokenSource();
        _monitorTask = MonitorLoopAsync(_cts.Token);
    }

    public void StopMonitoring()
    {
        _cts.Cancel();
        _monitorTask = null;
    }

    private async Task MonitorLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested && await _timer.WaitForNextTickAsync(token))
            {
                await RefreshSnapshotAsync();
            }
        }
        catch (OperationCanceledException) { }
    }

    public async Task<BatterySnapshot> RefreshSnapshotAsync()
    {
        await _refreshLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var snapshot = await ActiveProvider.GetSnapshotAsync().ConfigureAwait(false);
            CurrentSnapshot = snapshot;
            TelemetryService.RecordSnapshot(snapshot);
            SnapshotUpdated?.Invoke(snapshot);

            bool travelModeAutoReverting = IsTravelModeActive && !snapshot.IsPluggedIn;

            // Check for Travel Mode auto-revert upon unplugging AC
            if (travelModeAutoReverting)
            {
                int restoreTarget = TravelRestoreThreshold;
                IsTravelModeActive = false;
                TravelModeStateChanged?.Invoke(false);
                _ = Task.Run(async () =>
                {
                    await SetThresholdAsync(restoreTarget, Settings.SavedStartThresholdPercentage, Settings.BatteryTargetIndex);
                    EmitAlert(new BatteryAlertEvent(
                        BatteryAlertKind.TravelModeRestored,
                        "Travel Mode Complete",
                        $"Charger disconnected at {snapshot.ChargePercentage}%. Restored {restoreTarget}% battery health limit.",
                        "#10B981",
                        PlayChime: true));
                });
            }

            // Evaluate plug/unplug, charge-reached, and low-battery alerts
            var alertEvents = _alertEvaluator.Evaluate(
                snapshot,
                Settings,
                IsHardwareControlled,
                suppressUnplugAlert: travelModeAutoReverting);

            foreach (var alertEvent in alertEvents)
            {
                EmitAlert(alertEvent);
            }

            return snapshot;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private void EmitAlert(BatteryAlertEvent alertEvent)
    {
        AlertEventTriggered?.Invoke(alertEvent);
        AlertTriggered?.Invoke(alertEvent.Message);
    }

    public static int GetMonitoredPercentage(BatterySnapshot snapshot, int batteryTargetIndex)
    {
        if (batteryTargetIndex > 0 && snapshot.Batteries.Count >= batteryTargetIndex)
        {
            return snapshot.Batteries[batteryTargetIndex - 1].ChargePercentage;
        }
        return snapshot.ChargePercentage;
    }

    public async Task<bool> ActivateTravelModeAsync()
    {
        if (CurrentSnapshot.CurrentThresholdPercentage < 100)
        {
            TravelRestoreThreshold = CurrentSnapshot.CurrentThresholdPercentage;
        }
        else
        {
            TravelRestoreThreshold = Settings.SavedThresholdPercentage < 100 ? Settings.SavedThresholdPercentage : 80;
        }

        bool success = await SetThresholdAsync(100, null, Settings.BatteryTargetIndex);
        if (success)
        {
            IsTravelModeActive = true;
            TravelModeStateChanged?.Invoke(true);
        }
        return success;
    }

    public async Task<bool> CancelTravelModeAsync()
    {
        bool success = await SetThresholdAsync(TravelRestoreThreshold, Settings.SavedStartThresholdPercentage, Settings.BatteryTargetIndex);
        if (success)
        {
            IsTravelModeActive = false;
            TravelModeStateChanged?.Invoke(false);
        }
        return success;
    }

    public Task<bool> SetThresholdAsync(int percentage)
        => SetThresholdAsync(percentage, null, Settings.BatteryTargetIndex);

    public async Task<bool> SetThresholdAsync(int stopPercentage, int? startPercentage, int batteryIndex = 0)
    {
        if (stopPercentage < 100 && IsTravelModeActive)
        {
            IsTravelModeActive = false;
            TravelModeStateChanged?.Invoke(false);
        }

        bool success = await ActiveProvider.SetThresholdAsync(stopPercentage, startPercentage, batteryIndex).ConfigureAwait(false);
        if (success)
        {
            _alertEvaluator.ResetHighAlertCycle();
            Settings.SavedThresholdPercentage = stopPercentage;
            if (startPercentage.HasValue)
            {
                Settings.SavedStartThresholdPercentage = startPercentage.Value;
            }
            Settings.BatteryTargetIndex = batteryIndex;
            SettingsService.Save(Settings);

            var opt = ActiveProvider.SupportedThresholds.FirstOrDefault(t => t.Percentage == stopPercentage);
            string modeLabel = opt?.Label ?? (IsHardwareControlled ? $"Custom Limit ({stopPercentage}%)" : $"Alert at {stopPercentage}%");

            CurrentSnapshot = CurrentSnapshot with
            {
                CurrentThresholdPercentage = stopPercentage,
                StartThresholdPercentage = startPercentage ?? Settings.SavedStartThresholdPercentage,
                ActiveModeLabel = modeLabel
            };

            ThresholdChanged?.Invoke(stopPercentage, modeLabel);
            SnapshotUpdated?.Invoke(CurrentSnapshot);
        }
        return success;
    }

    public string ExportSanitizedDiagnosticsJson()
    {
        var payload = new
        {
            App = "ChargeHold",
            Version = "1.6.0",
            TimestampUtc = DateTime.UtcNow.ToString("O"),
            IsAdministrator = AutoStartService.IsAdministrator(),
            MachineManufacturer,
            MachineModel,
            Provider = ActiveProvider.ProviderName,
            Vendor = ActiveProvider.Vendor.ToString(),
            IsHardwareControlled,
            SupportsCustomThreshold = ActiveProvider.SupportsCustomThreshold,
            SupportsDualBattery = ActiveProvider.SupportsDualBattery,
            BatteryCount = CurrentSnapshot.Batteries.Count,
            CombinedChargePercent = CurrentSnapshot.ChargePercentage,
            CombinedHealthPercent = CurrentSnapshot.HealthPercentage,
            RateWatts = CurrentSnapshot.RateWatts,
            VoltageVolts = CurrentSnapshot.VoltageVolts,
            ActiveThreshold = CurrentSnapshot.CurrentThresholdPercentage,
            Batteries = CurrentSnapshot.Batteries.Select(b => new
            {
                b.Index,
                b.Name,
                b.ChargePercentage,
                b.HealthPercentage,
                b.DesignCapacityMWh,
                b.FullChargeCapacityMWh,
                b.CycleCount,
                b.VoltageVolts,
                b.RateWatts,
                b.IsCharging,
                b.IsDischarging
            })
        };

        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }

    public void Dispose()
    {
        StopMonitoring();
        _cts.Dispose();
        _timer.Dispose();
        _refreshLock.Dispose();
    }
}
