using ChargeHold.Core.Models;

namespace ChargeHold.Core.Interfaces;

public interface IBatteryProvider
{
    VendorType Vendor { get; }
    string ProviderName { get; }
    bool IsSupported { get; }
    bool SupportsCustomThreshold => false;
    bool SupportsDualBattery => false;
    int MinThreshold => 50;
    int MaxThreshold => 100;
    string CapabilityNote => "Direct hardware charge threshold control";
    IReadOnlyList<ThresholdOption> SupportedThresholds { get; }

    Task<int> GetCurrentThresholdAsync();
    Task<bool> SetThresholdAsync(int percentage);
    Task<bool> SetThresholdAsync(int stopPercentage, int? startPercentage, int batteryIndex = 0)
        => SetThresholdAsync(stopPercentage);
    Task<BatterySnapshot> GetSnapshotAsync();
}
