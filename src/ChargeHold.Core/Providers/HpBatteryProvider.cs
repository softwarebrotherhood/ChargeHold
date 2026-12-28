using System.Diagnostics;
using System.Management;
using ChargeHold.Core.Interfaces;
using ChargeHold.Core.Models;
using ChargeHold.Core.Services;

namespace ChargeHold.Core.Providers;

public class HpBatteryProvider : IBatteryProvider
{
    private const string WmiNamespace = "root\\HP\\InstrumentedBIOS";
    private const string SettingHealthManager = "Battery Health Manager";
    private const string SettingBatteryCare = "Battery Care Function";

    public const string ValHealth = "Maximize my battery health";
    public const string ValAdaptive = "Let HP manage my battery charging";
    public const string ValDuration = "Maximize my battery duration";

    private string _activeSettingName = SettingHealthManager;
    private bool _isLegacyBatteryCare;

    public VendorType Vendor => VendorType.HP;
    public string ProviderName => _isLegacyBatteryCare ? "HP BIOS Battery Care" : "HP Instrumented BIOS";
    public string CapabilityNote => "Hardware BIOS charge threshold via root\\HP\\InstrumentedBIOS (Admin recommended)";
    public bool IsSupported { get; private set; }
    public IReadOnlyList<ThresholdOption> SupportedThresholds { get; }

    public HpBatteryProvider()
    {
        IsSupported = CheckSupport();

        SupportedThresholds = _isLegacyBatteryCare
            ? new List<ThresholdOption>
            {
                new(80, "Battery Care (80%)", "Caps charge at 80% in HP BIOS to preserve battery lifespan", "80%"),
                new(100, "Full Capacity (100%)", "Charges battery to 100% for maximum travel runtime", "100%")
            }
            : new List<ThresholdOption>
            {
                new(80, "Battery Health (80%)", "Caps charge at 80% to maximize lithium battery lifespan", ValHealth),
                new(85, "Adaptive Smart Mode", "Dynamically optimizes charging based on daily usage", ValAdaptive),
                new(100, "Maximum Duration (100%)", "Charges to 100% for maximum travel and battery runtime", ValDuration)
            };
    }

    private bool CheckSupport()
    {
        try
        {
            using var s1 = new ManagementObjectSearcher(WmiNamespace, $"SELECT CurrentValue FROM HP_BIOSEnumeration WHERE Name = '{SettingHealthManager}'");
            using var r1 = s1.Get();
            if (r1.Count > 0)
            {
                _activeSettingName = SettingHealthManager;
                _isLegacyBatteryCare = false;
                return true;
            }

            using var s2 = new ManagementObjectSearcher(WmiNamespace, $"SELECT CurrentValue FROM HP_BIOSEnumeration WHERE Name = '{SettingBatteryCare}'");
            using var r2 = s2.Get();
            if (r2.Count > 0)
            {
                _activeSettingName = SettingBatteryCare;
                _isLegacyBatteryCare = true;
                return true;
            }
        }
        catch { }

        return false;
    }

    public Task<int> GetCurrentThresholdAsync() => Task.Run(() =>
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT CurrentValue FROM HP_BIOSEnumeration WHERE Name = '{_activeSettingName}'");
            foreach (ManagementObject obj in searcher.Get())
            {
                var val = obj["CurrentValue"]?.ToString();
                return MapValueToPercentage(val);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[HpBatteryProvider] Error reading threshold: {ex.Message}");
        }

        return 100;
    });

    public Task<bool> SetThresholdAsync(int percentage) => Task.Run(() =>
    {
        string targetValue;
        if (_isLegacyBatteryCare)
        {
            targetValue = percentage <= 80 ? "80%" : "100%";
        }
        else
        {
            targetValue = percentage switch
            {
                <= 80 => ValHealth,
                <= 90 => ValAdaptive,
                _ => ValDuration
            };
        }

        try
        {
            using var searcher = new ManagementObjectSearcher(WmiNamespace, "SELECT * FROM HP_BIOSSettingInterface");
            foreach (ManagementObject instance in searcher.Get())
            {
                using var inParams = instance.GetMethodParameters("SetBIOSSetting");
                inParams["Name"] = _activeSettingName;
                inParams["Value"] = targetValue;
                inParams["Password"] = string.Empty;

                using var outParams = instance.InvokeMethod("SetBIOSSetting", inParams, null);
                var returnVal = Convert.ToUInt32(outParams["Return"]);

                if (returnVal == 0)
                {
                    Debug.WriteLine($"[HpBatteryProvider] Successfully set '{_activeSettingName}' to '{targetValue}'");
                    return true;
                }

                Debug.WriteLine($"[HpBatteryProvider] SetBIOSSetting returned code {returnVal} (6 = Access Denied / Admin required)");
                return false;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[HpBatteryProvider] Error setting threshold: {ex.Message}");
            return false;
        }

        return false;
    });

    public async Task<BatterySnapshot> GetSnapshotAsync()
    {
        int threshold = await GetCurrentThresholdAsync().ConfigureAwait(false);
        string activeLabel = SupportedThresholds.FirstOrDefault(t => t.Percentage == threshold)?.Label ?? $"{threshold}%";
        return await Task.Run(() => WindowsBatteryReader.ReadSnapshot(threshold, activeLabel, isHardwareControlled: true)).ConfigureAwait(false);
    }

    public static int MapValueToPercentage(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue)) return 100;
        if (rawValue.Equals(ValHealth, StringComparison.OrdinalIgnoreCase) || rawValue.Contains("80")) return 80;
        if (rawValue.Equals(ValAdaptive, StringComparison.OrdinalIgnoreCase) || rawValue.Contains("Let HP", StringComparison.OrdinalIgnoreCase)) return 85;
        if (rawValue.Contains("60")) return 60;
        if (rawValue.Contains("50")) return 50;
        return 100;
    }
}
