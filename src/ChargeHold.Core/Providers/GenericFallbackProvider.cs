using ChargeHold.Core.Interfaces;
using ChargeHold.Core.Models;
using ChargeHold.Core.Services;

namespace ChargeHold.Core.Providers;

/// <summary>
/// Persistent software smart-alert monitor for laptops without a supported BIOS/EC charge-limit interface.
/// Clearly identifies itself as Alert-Only Mode and persists the user's chosen alert threshold across reboots.
/// </summary>
public class GenericFallbackProvider : IBatteryProvider
{
    public VendorType Vendor => VendorType.Generic;
    public string ProviderName => "Smart Alert Monitor (Software Mode)";
    public bool IsSupported => true;
    public bool SupportsCustomThreshold => true;
    public bool SupportsDualBattery => true;
    public int MinThreshold => 40;
    public int MaxThreshold => 100;
    public string CapabilityNote => "Alert-only mode: notifies you when battery reaches your target (40%–100%, no BIOS limit driver detected)";

    private int _threshold;

    public IReadOnlyList<ThresholdOption> SupportedThresholds { get; } = new List<ThresholdOption>
    {
        new(70, "Alert at 70%", "Notifies you when battery hits 70% to unplug charger"),
        new(80, "Alert at 80%", "Recommended 80% golden rule charge alert"),
        new(90, "Alert at 90%", "Notifies you at 90% before peak high-voltage strain"),
        new(100, "Full 100% Alert", "Notifies when battery reaches full charge")
    };

    public GenericFallbackProvider(int initialThreshold = 80)
    {
        _threshold = Math.Clamp(initialThreshold, MinThreshold, MaxThreshold);
    }

    public Task<int> GetCurrentThresholdAsync() => Task.FromResult(_threshold);

    public Task<bool> SetThresholdAsync(int percentage)
    {
        _threshold = Math.Clamp(percentage, MinThreshold, MaxThreshold);
        return Task.FromResult(true);
    }

    public Task<bool> SetThresholdAsync(int stopPercentage, int? startPercentage, int batteryIndex = 0)
        => SetThresholdAsync(stopPercentage);

    public Task<BatterySnapshot> GetSnapshotAsync() => Task.Run(() =>
    {
        string activeLabel = SupportedThresholds.FirstOrDefault(t => t.Percentage == _threshold)?.Label ?? $"Alert at {_threshold}%";
        return WindowsBatteryReader.ReadSnapshot(_threshold, activeLabel, isHardwareControlled: false);
    });
}
