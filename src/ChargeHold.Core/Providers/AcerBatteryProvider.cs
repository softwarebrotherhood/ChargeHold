using System.Diagnostics;
using System.Management;
using ChargeHold.Core.Interfaces;
using ChargeHold.Core.Models;
using ChargeHold.Core.Services;

namespace ChargeHold.Core.Providers;

/// <summary>
/// Acer Care Center / AcerSense hardware battery provider using the real
/// root\wmi:BatteryControl WMI class (GetBatteryHealthControlStatus / SetBatteryHealthControl).
/// </summary>
public class AcerBatteryProvider : IBatteryProvider
{
    private const string WmiNamespace = "root\\wmi";
    private const string RealClassName = "BatteryControl";
    private const string LegacyClassName = "Acer_BatteryChargeThreshold";

    private bool _hasBatteryControl;
    private bool _hasLegacyClass;

    public VendorType Vendor => VendorType.Acer;
    public string ProviderName => "Acer Care Center / AcerSense WMI";
    public bool SupportsDualBattery => _hasBatteryControl;
    public string CapabilityNote => "Direct Acer BIOS 80% health cap via root\\wmi:BatteryControl";

    public bool IsSupported { get; private set; }

    public IReadOnlyList<ThresholdOption> SupportedThresholds { get; } = new List<ThresholdOption>
    {
        new(80, "Battery Health (80%)", "Caps charge at 80% in Acer firmware to extend battery longevity"),
        new(100, "Full Capacity (100%)", "Standard charging to 100% capacity")
    };

    public AcerBatteryProvider()
    {
        IsSupported = CheckSupport();
    }

    private bool CheckSupport()
    {
        try
        {
            using var s1 = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {RealClassName}");
            using var r1 = s1.Get();
            _hasBatteryControl = r1.Count > 0;
            if (_hasBatteryControl) return true;
        }
        catch { }

        try
        {
            using var s2 = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {LegacyClassName}");
            using var r2 = s2.Get();
            _hasLegacyClass = r2.Count > 0;
            return _hasLegacyClass;
        }
        catch
        {
            return false;
        }
    }

    public Task<int> GetCurrentThresholdAsync() => Task.Run(() =>
    {
        if (_hasBatteryControl)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {RealClassName}");
                foreach (ManagementObject obj in searcher.Get())
                {
                    using var inParams = obj.GetMethodParameters("GetBatteryHealthControlStatus");
                    inParams["uBatteryNo"] = (byte)1;
                    inParams["uFunctionQuery"] = (byte)1;
                    inParams["uReserved"] = new byte[] { 0, 0 };

                    using var outParams = obj.InvokeMethod("GetBatteryHealthControlStatus", inParams, null);
                    if (outParams["uFunctionStatus"] is byte[] statusArr && statusArr.Length > 0)
                    {
                        return statusArr[0] == 1 ? 80 : 100;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AcerBatteryProvider] BatteryControl read error: {ex.Message}");
            }
        }

        if (_hasLegacyClass)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {LegacyClassName}");
                foreach (ManagementObject obj in searcher.Get())
                {
                    if (obj["Threshold"] != null)
                    {
                        int val = Convert.ToInt32(obj["Threshold"]);
                        return val > 0 ? val : 80;
                    }
                }
            }
            catch { }
        }

        return 100;
    });

    public Task<bool> SetThresholdAsync(int percentage)
        => SetThresholdAsync(percentage, null, 0);

    public Task<bool> SetThresholdAsync(int stopPercentage, int? startPercentage, int batteryIndex = 0) => Task.Run(() =>
    {
        bool enableLimit = stopPercentage <= 85;

        if (_hasBatteryControl)
        {
            try
            {
                byte batNo = batteryIndex == 2 ? (byte)2 : (byte)1;
                using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {RealClassName}");
                foreach (ManagementObject obj in searcher.Get())
                {
                    using var inParams = obj.GetMethodParameters("SetBatteryHealthControl");
                    inParams["uBatteryNo"] = batNo;
                    inParams["uFunctionMask"] = (byte)1; // Health mode (80% cap)
                    inParams["uFunctionStatus"] = (byte)(enableLimit ? 1 : 0);
                    inParams["uReservedIn"] = new byte[] { 0, 0, 0, 0, 0 };

                    using var outParams = obj.InvokeMethod("SetBatteryHealthControl", inParams, null);
                    ushort ret = Convert.ToUInt16(outParams["uReturn"]);
                    if (ret == 0)
                    {
                        Debug.WriteLine($"[AcerBatteryProvider] SetBatteryHealthControl succeeded (limit={enableLimit})");
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AcerBatteryProvider] BatteryControl set error: {ex.Message}");
            }
        }

        if (_hasLegacyClass)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {LegacyClassName}");
                foreach (ManagementObject obj in searcher.Get())
                {
                    using var inParams = obj.GetMethodParameters("SetThreshold");
                    inParams["Threshold"] = (uint)stopPercentage;
                    obj.InvokeMethod("SetThreshold", inParams, null);
                    return true;
                }
            }
            catch { }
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
