using System.Diagnostics;
using System.Management;
using ChargeHold.Core.Interfaces;
using ChargeHold.Core.Models;
using ChargeHold.Core.Services;

namespace ChargeHold.Core.Providers;

/// <summary>
/// ASUS hardware battery charge limiter supporting BOTH:
/// 1. Direct \\.\ATKACPI DeviceIoControl (IOCTL 0x0022240C, DEVS/DSTS, DEVID 0x00120057 - G-Helper protocol)
/// 2. Legacy WMI AsusAtkWmi_WMNB (DEVS for set, DSTS for get)
/// </summary>
public class AsusBatteryProvider : IBatteryProvider
{
    private const string AtkDevicePath = @"\\.\ATKACPI";
    private const uint IOCTL_ATKACPI = 0x0022240C;
    private const uint METHOD_DEVS = 0x53564544; // "DEVS" (Device Set)
    private const uint METHOD_DSTS = 0x53545344; // "DSTS" (Device Status / Get)
    private const uint DEVID_BATTERY_CHARGE_LIMIT = 0x00120057;

    private const string WmiNamespace = "root\\wmi";
    private const string WmiClassName = "AsusAtkWmi_WMNB";

    private bool _hasAtkDevice;
    private bool _hasWmiClass;
    private int _lastAppliedLimit = 80;

    public VendorType Vendor => VendorType.Asus;
    public string ProviderName => _hasAtkDevice ? "ASUS ATKACPI Driver (G-Helper Protocol)" : "ASUS ATK/WMI Controller";
    public bool SupportsCustomThreshold => true;
    public int MinThreshold => 40;
    public int MaxThreshold => 100;
    public string CapabilityNote => "Direct ASUS ACPI charge limit (supports custom 40%–100% thresholds)";

    public bool IsSupported { get; private set; }

    public IReadOnlyList<ThresholdOption> SupportedThresholds { get; } = new List<ThresholdOption>
    {
        new(60, "Maximum Lifespan (60%)", "Best for laptops permanently plugged in as a desktop replacement"),
        new(80, "Balanced Health (80%)", "Recommended sweet spot for daily usage and battery preservation"),
        new(100, "Full Mobility (100%)", "Full 100% charge for long travel away from wall power")
    };

    public AsusBatteryProvider(int initialThreshold = 80)
    {
        _lastAppliedLimit = Math.Clamp(initialThreshold, MinThreshold, MaxThreshold);
        IsSupported = CheckSupport();
    }

    private bool CheckSupport()
    {
        _hasAtkDevice = NativeDriverHelper.DeviceExists(AtkDevicePath);
        if (_hasAtkDevice) return true;

        try
        {
            using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {WmiClassName}");
            using var results = searcher.Get();
            _hasWmiClass = results.Count > 0;
            return _hasWmiClass;
        }
        catch
        {
            return false;
        }
    }

    public Task<int> GetCurrentThresholdAsync() => Task.Run(() =>
    {
        // 1. Try direct \\.\ATKACPI DSTS (Get Status)
        if (_hasAtkDevice)
        {
            try
            {
                byte[] inBuf = new byte[12];
                BitConverter.GetBytes(METHOD_DSTS).CopyTo(inBuf, 0);
                BitConverter.GetBytes(4).CopyTo(inBuf, 4);
                BitConverter.GetBytes(DEVID_BATTERY_CHARGE_LIMIT).CopyTo(inBuf, 8);

                byte[] outBuf = new byte[16];
                if (NativeDriverHelper.SendIoControl(AtkDevicePath, IOCTL_ATKACPI, inBuf, outBuf, out uint returned) && returned >= 4)
                {
                    uint raw = BitConverter.ToUInt32(outBuf, 0);
                    int limit = (int)(raw & 0xFF);
                    if (limit >= MinThreshold && limit <= MaxThreshold)
                    {
                        _lastAppliedLimit = limit;
                        return limit;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AsusBatteryProvider] ATKACPI DSTS error: {ex.Message}");
            }
        }

        // 2. Fallback to WMI DSTS (Device Status - FIXED: previously swapped with DEVS!)
        if (_hasWmiClass)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {WmiClassName}");
                foreach (ManagementObject obj in searcher.Get())
                {
                    using var inParams = obj.GetMethodParameters("DSTS");
                    SetFirstMatchingParam(inParams, DEVID_BATTERY_CHARGE_LIMIT, "Device_ID", "Device_Arg");
                    using var outParams = obj.InvokeMethod("DSTS", inParams, null);

                    uint result = Convert.ToUInt32(outParams["device_status"] ?? outParams["Result"] ?? 0u);
                    int limit = (int)(result & 0xFF);
                    if (limit >= MinThreshold && limit <= MaxThreshold)
                    {
                        _lastAppliedLimit = limit;
                        return limit;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AsusBatteryProvider] WMI DSTS error: {ex.Message}");
            }
        }

        return _lastAppliedLimit;
    });

    public Task<bool> SetThresholdAsync(int percentage) => Task.Run(() =>
    {
        int target = Math.Clamp(percentage, MinThreshold, MaxThreshold);

        // 1. Direct \\.\ATKACPI DEVS (Device Set)
        if (_hasAtkDevice)
        {
            try
            {
                byte[] inBuf = new byte[16];
                BitConverter.GetBytes(METHOD_DEVS).CopyTo(inBuf, 0);
                BitConverter.GetBytes(8).CopyTo(inBuf, 4);
                BitConverter.GetBytes(DEVID_BATTERY_CHARGE_LIMIT).CopyTo(inBuf, 8);
                BitConverter.GetBytes(target).CopyTo(inBuf, 12);

                byte[] outBuf = new byte[16];
                if (NativeDriverHelper.SendIoControl(AtkDevicePath, IOCTL_ATKACPI, inBuf, outBuf, out _))
                {
                    _lastAppliedLimit = target;
                    Debug.WriteLine($"[AsusBatteryProvider] ATKACPI DEVS set charge limit to {target}%");
                    return true;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AsusBatteryProvider] ATKACPI DEVS error: {ex.Message}");
            }
        }

        // 2. WMI DEVS (Device Set - FIXED: previously swapped with DSTS!)
        if (_hasWmiClass)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {WmiClassName}");
                foreach (ManagementObject obj in searcher.Get())
                {
                    using var inParams = obj.GetMethodParameters("DEVS");
                    SetFirstMatchingParam(inParams, DEVID_BATTERY_CHARGE_LIMIT, "Device_ID", "Device_Arg");
                    SetFirstMatchingParam(inParams, (uint)target, "Control_status", "Control_Status");

                    using var outParams = obj.InvokeMethod("DEVS", inParams, null);
                    uint result = Convert.ToUInt32(outParams["result"] ?? outParams["Result"] ?? 0u);
                    if (result == 1)
                    {
                        _lastAppliedLimit = target;
                        Debug.WriteLine($"[AsusBatteryProvider] WMI DEVS set charge limit to {target}%");
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AsusBatteryProvider] WMI DEVS error: {ex.Message}");
            }
        }

        return false;
    });

    private static void SetFirstMatchingParam(ManagementBaseObject inParams, uint value, params string[] names)
    {
        foreach (string name in names)
        {
            foreach (PropertyData prop in inParams.Properties)
            {
                if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    inParams[prop.Name] = value;
                    return;
                }
            }
        }
    }

    public async Task<BatterySnapshot> GetSnapshotAsync()
    {
        int threshold = await GetCurrentThresholdAsync().ConfigureAwait(false);
        string activeLabel = SupportedThresholds.FirstOrDefault(t => t.Percentage == threshold)?.Label ?? $"Custom Limit ({threshold}%)";
        return await Task.Run(() => WindowsBatteryReader.ReadSnapshot(threshold, activeLabel, isHardwareControlled: true)).ConfigureAwait(false);
    }
}
