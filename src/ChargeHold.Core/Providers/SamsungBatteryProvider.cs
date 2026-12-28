using System.Diagnostics;
using System.Management;
using Microsoft.Win32;
using ChargeHold.Core.Interfaces;
using ChargeHold.Core.Models;
using ChargeHold.Core.Services;

namespace ChargeHold.Core.Providers;

/// <summary>
/// Samsung Galaxy Book Battery Life Extender provider via WMI / Samsung Settings registry bridge.
/// </summary>
public class SamsungBatteryProvider : IBatteryProvider
{
    private const string WmiNamespace = "root\\WMI";
    private const string WmiClassName = "Samsung_BatteryLifeExtender";
    private const string RegPath = @"SOFTWARE\Samsung\SamsungSettings\Battery";

    private bool _hasWmi;
    private bool _hasRegistry;

    public VendorType Vendor => VendorType.Samsung;
    public string ProviderName => "Samsung Battery Life Extender";
    public string CapabilityNote => "Samsung Galaxy Book 80%/85% hardware battery protection";
    public bool IsSupported { get; private set; }

    public IReadOnlyList<ThresholdOption> SupportedThresholds { get; } = new List<ThresholdOption>
    {
        new(80, "Protect Battery (80%)", "Caps Samsung Galaxy Book charge at 80% for long battery life"),
        new(85, "Balanced Protect (85%)", "Samsung Battery Life Extender 85% ceiling"),
        new(100, "Full Capacity (100%)", "Charges fully to 100% for maximum mobility")
    };

    public SamsungBatteryProvider()
    {
        IsSupported = CheckSupport();
    }

    private bool CheckSupport()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {WmiClassName}");
            using var results = searcher.Get();
            _hasWmi = results.Count > 0;
        }
        catch { }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RegPath, false);
            _hasRegistry = key != null;
        }
        catch { }

        return _hasWmi || _hasRegistry;
    }

    public Task<int> GetCurrentThresholdAsync() => Task.Run(() =>
    {
        if (_hasWmi)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {WmiClassName}");
                foreach (ManagementObject obj in searcher.Get())
                {
                    if (obj["Limit"] != null)
                    {
                        int val = Convert.ToInt32(obj["Limit"]);
                        if (val >= 50 && val <= 100) return val;
                    }
                    if (obj["Enabled"] != null)
                    {
                        return Convert.ToBoolean(obj["Enabled"]) ? 80 : 100;
                    }
                }
            }
            catch { }
        }

        if (_hasRegistry)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(RegPath, false);
                object? enabled = key?.GetValue("BatteryLifeExtender");
                if (enabled != null)
                {
                    return Convert.ToInt32(enabled) != 0 ? 80 : 100;
                }
            }
            catch { }
        }

        return 100;
    });

    public Task<bool> SetThresholdAsync(int percentage) => Task.Run(() =>
    {
        bool enable = percentage <= 85;

        if (_hasWmi)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {WmiClassName}");
                foreach (ManagementObject obj in searcher.Get())
                {
                    using var inParams = obj.GetMethodParameters("SetBatteryLifeExtender");
                    inParams["Enable"] = enable;
                    obj.InvokeMethod("SetBatteryLifeExtender", inParams, null);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SamsungBatteryProvider] WMI set error: {ex.Message}");
            }
        }

        if (_hasRegistry)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(RegPath, writable: true);
                if (key != null)
                {
                    key.SetValue("BatteryLifeExtender", enable ? 1 : 0, RegistryValueKind.DWord);
                    key.SetValue("ChargeLimit", percentage, RegistryValueKind.DWord);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SamsungBatteryProvider] Registry set error: {ex.Message}");
            }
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
