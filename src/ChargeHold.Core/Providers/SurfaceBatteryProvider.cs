using System.Diagnostics;
using System.Management;
using ChargeHold.Core.Interfaces;
using ChargeHold.Core.Models;
using ChargeHold.Core.Services;

namespace ChargeHold.Core.Providers;

public class SurfaceBatteryProvider : IBatteryProvider
{
    private const string WmiNamespace = "root\\surface";
    private const string WmiClassName = "SurfaceBatteryLimit";

    public VendorType Vendor => VendorType.Microsoft;
    public string ProviderName => "Microsoft Surface UEFI";
    public string CapabilityNote => "Direct Surface UEFI Battery Limit via root\\surface WMI";

    public bool IsSupported { get; private set; }

    public IReadOnlyList<ThresholdOption> SupportedThresholds { get; } = new List<ThresholdOption>
    {
        new(50, "Kiosk & Desk Limit (50%)", "Surface UEFI Battery Limit mode for docked devices"),
        new(80, "Battery Health (80%)", "Surface Smart Charging 80% protection limit"),
        new(100, "Full 100% Charge", "Standard maximum capacity charging")
    };

    public SurfaceBatteryProvider()
    {
        IsSupported = CheckSupport();
    }

    private bool CheckSupport()
    {
        // FIXED: verify the actual root\surface WMI class exists instead of blindly returning true on any Surface model
        try
        {
            using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {WmiClassName}");
            using var results = searcher.Get();
            return results.Count > 0;
        }
        catch
        {
            return false;
        }
    }

    public Task<int> GetCurrentThresholdAsync() => Task.Run(() =>
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {WmiClassName}");
            foreach (ManagementObject obj in searcher.Get())
            {
                if (obj["LimitPercentage"] != null)
                {
                    int val = Convert.ToInt32(obj["LimitPercentage"]);
                    return val > 0 ? val : 80;
                }
            }
        }
        catch { }

        return 100;
    });

    public Task<bool> SetThresholdAsync(int percentage) => Task.Run(() =>
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {WmiClassName}");
            foreach (ManagementObject obj in searcher.Get())
            {
                using var inParams = obj.GetMethodParameters("SetLimit");
                inParams["Limit"] = (uint)percentage;
                obj.InvokeMethod("SetLimit", inParams, null);
                return true;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SurfaceBatteryProvider] Set error: {ex.Message}");
        }

        return false;
    });

    public async Task<BatterySnapshot> GetSnapshotAsync()
    {
        int threshold = await GetCurrentThresholdAsync().ConfigureAwait(false);
        string activeLabel = SupportedThresholds.FirstOrDefault(t => t.Percentage == threshold)?.Label ?? $"{threshold}%";
        return await Task.Run(() => WindowsBatteryReader.ReadSnapshot(threshold, activeLabel, isHardwareControlled: true)).ConfigureAwait(false);
    }
}
