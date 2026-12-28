using System.Diagnostics;
using System.Management;
using ChargeHold.Core.Interfaces;
using ChargeHold.Core.Models;
using ChargeHold.Core.Services;

namespace ChargeHold.Core.Providers;

/// <summary>
/// Dell hardware battery provider supporting BOTH:
/// 1. Modern Dell Command | Monitor (root\dcim\sysman -> DCIM_BIOSService.SetBIOSAttributes + DCIM_BIOSEnumeration)
///    Supports Custom Charge Start/Stop (55%-100%), Primarily AC Use, Adaptive, Standard.
/// 2. Legacy DCIM_BatteryChargingSettings (SetChargingMode).
/// </summary>
public class DellBatteryProvider : IBatteryProvider
{
    private const string WmiNamespace = "root\\dcim\\sysman";
    private const string ClassBiosService = "DCIM_BIOSService";
    private const string ClassBiosEnum = "DCIM_BIOSEnumeration";
    private const string ClassBatterySettings = "DCIM_BatteryChargingSettings";

    private bool _hasBiosService;
    private bool _hasLegacySettings;
    private int _lastStopThreshold = 80;

    public VendorType Vendor => VendorType.Dell;
    public string ProviderName => _hasBiosService ? "Dell Command | Monitor BIOS" : "Dell DCIM Battery WMI";
    public bool SupportsCustomThreshold => _hasBiosService;
    public int MinThreshold => 55;
    public int MaxThreshold => 100;
    public string CapabilityNote => "Hardware Dell BIOS charge control via root\\dcim\\sysman (Admin required)";

    public bool IsSupported { get; private set; }

    public IReadOnlyList<ThresholdOption> SupportedThresholds { get; } = new List<ThresholdOption>
    {
        new(80, "Primarily AC Use (80%)", "Lowers charging threshold to protect battery for users constantly plugged in"),
        new(85, "Adaptive Mode", "Dell automatically balances charging based on typical usage pattern"),
        new(100, "Standard (100%)", "Charges battery to full 100% capacity at standard rate")
    };

    public DellBatteryProvider()
    {
        IsSupported = CheckSupport();
    }

    private bool CheckSupport()
    {
        try
        {
            using var s1 = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {ClassBiosService}");
            using var r1 = s1.Get();
            _hasBiosService = r1.Count > 0;
        }
        catch { }

        try
        {
            using var s2 = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {ClassBatterySettings}");
            using var r2 = s2.Get();
            _hasLegacySettings = r2.Count > 0;
        }
        catch { }

        return _hasBiosService || _hasLegacySettings;
    }

    public Task<int> GetCurrentThresholdAsync() => Task.Run(() =>
    {
        if (_hasBiosService)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(WmiNamespace,
                    $"SELECT AttributeName, CurrentValue FROM {ClassBiosEnum} WHERE AttributeName = 'PrimaryBattChargeCfg' OR AttributeName = 'CustomChargeStop'");
                string? cfg = null;
                int? customStop = null;

                foreach (ManagementObject obj in searcher.Get())
                {
                    string name = obj["AttributeName"]?.ToString() ?? string.Empty;
                    string? val = ExtractFirstValue(obj["CurrentValue"]);
                    if (name.Equals("PrimaryBattChargeCfg", StringComparison.OrdinalIgnoreCase))
                        cfg = val;
                    else if (name.Equals("CustomChargeStop", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out int parsed))
                        customStop = parsed;
                }

                if (cfg != null)
                {
                    if (cfg.Contains("Custom", StringComparison.OrdinalIgnoreCase) && customStop.HasValue)
                        return customStop.Value;
                    if (cfg.Contains("AC", StringComparison.OrdinalIgnoreCase))
                        return 80;
                    if (cfg.Contains("Adaptive", StringComparison.OrdinalIgnoreCase) || cfg.Contains("Auto", StringComparison.OrdinalIgnoreCase))
                        return 85;
                    if (cfg.Contains("Standard", StringComparison.OrdinalIgnoreCase) || cfg.Contains("Express", StringComparison.OrdinalIgnoreCase))
                        return 100;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DellBatteryProvider] DCIM_BIOSEnumeration read error: {ex.Message}");
            }
        }

        if (_hasLegacySettings)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT ChargingMode, HighThreshold FROM {ClassBatterySettings}");
                foreach (ManagementObject obj in searcher.Get())
                {
                    if (obj["HighThreshold"] != null)
                    {
                        int high = Convert.ToInt32(obj["HighThreshold"]);
                        if (high >= 50 && high <= 100) return high;
                    }

                    var mode = obj["ChargingMode"]?.ToString();
                    if (mode?.Contains("AC", StringComparison.OrdinalIgnoreCase) == true) return 80;
                    if (mode?.Contains("Adaptive", StringComparison.OrdinalIgnoreCase) == true) return 85;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DellBatteryProvider] Legacy read error: {ex.Message}");
            }
        }

        return _lastStopThreshold;
    });

    public Task<bool> SetThresholdAsync(int percentage)
        => SetThresholdAsync(percentage, null, 0);

    public Task<bool> SetThresholdAsync(int stopPercentage, int? startPercentage, int batteryIndex = 0) => Task.Run(() =>
    {
        int clampedStop = Math.Clamp(stopPercentage, MinThreshold, MaxThreshold);
        int clampedStart = startPercentage.HasValue
            ? Math.Clamp(startPercentage.Value, 50, Math.Max(50, clampedStop - 5))
            : Math.Max(50, clampedStop - 5);

        if (_hasBiosService)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {ClassBiosService}");
                foreach (ManagementObject obj in searcher.Get())
                {
                    string[] attrNames;
                    string[] attrValues;

                    if (clampedStop == 100)
                    {
                        attrNames = new[] { "PrimaryBattChargeCfg" };
                        attrValues = new[] { "Standard" };
                    }
                    else if (clampedStop == 85 && !startPercentage.HasValue)
                    {
                        attrNames = new[] { "PrimaryBattChargeCfg" };
                        attrValues = new[] { "Adaptive" };
                    }
                    else if (clampedStop == 80 && !startPercentage.HasValue)
                    {
                        attrNames = new[] { "PrimaryBattChargeCfg" };
                        attrValues = new[] { "PrimAcUse" };
                    }
                    else
                    {
                        attrNames = new[] { "PrimaryBattChargeCfg", "CustomChargeStart", "CustomChargeStop" };
                        attrValues = new[] { "Custom", clampedStart.ToString(), clampedStop.ToString() };
                    }

                    using var inParams = obj.GetMethodParameters("SetBIOSAttributes");
                    inParams["AttributeName"] = attrNames;
                    inParams["AttributeValue"] = attrValues;

                    using var outParams = obj.InvokeMethod("SetBIOSAttributes", inParams, null);
                    uint ret = Convert.ToUInt32(outParams["ReturnValue"]);
                    if (ret == 0)
                    {
                        _lastStopThreshold = clampedStop;
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DellBatteryProvider] SetBIOSAttributes error: {ex.Message}");
            }
        }

        if (_hasLegacySettings)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {ClassBatterySettings}");
                foreach (ManagementObject obj in searcher.Get())
                {
                    using var inParams = obj.GetMethodParameters("SetChargingMode");
                    uint mode = clampedStop switch
                    {
                        <= 80 => 3u, // Primarily AC Use
                        <= 90 => 4u, // Adaptive
                        _ => 1u      // Standard 100%
                    };

                    inParams["Mode"] = mode;
                    using var outParams = obj.InvokeMethod("SetChargingMode", inParams, null);
                    var ret = Convert.ToUInt32(outParams["ReturnValue"]);
                    if (ret == 0)
                    {
                        _lastStopThreshold = clampedStop;
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DellBatteryProvider] Legacy set error: {ex.Message}");
            }
        }

        return false;
    });

    private static string? ExtractFirstValue(object? raw)
    {
        if (raw is string[] arr && arr.Length > 0) return arr[0];
        return raw?.ToString();
    }

    public async Task<BatterySnapshot> GetSnapshotAsync()
    {
        int threshold = await GetCurrentThresholdAsync().ConfigureAwait(false);
        string activeLabel = SupportedThresholds.FirstOrDefault(t => t.Percentage == threshold)?.Label ?? $"Custom Limit ({threshold}%)";
        return await Task.Run(() => WindowsBatteryReader.ReadSnapshot(threshold, activeLabel, isHardwareControlled: true)).ConfigureAwait(false);
    }
}
