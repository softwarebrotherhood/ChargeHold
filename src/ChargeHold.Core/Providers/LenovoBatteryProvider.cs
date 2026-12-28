using System.Diagnostics;
using System.Management;
using Microsoft.Win32;
using ChargeHold.Core.Interfaces;
using ChargeHold.Core.Models;
using ChargeHold.Core.Services;

namespace ChargeHold.Core.Providers;

/// <summary>
/// Full Lenovo hardware battery threshold provider supporting:
/// 1. ThinkPad (including Dual-Battery Power Bridge models like T440/T450/T460/T470/T480):
///    - Direct \\.\IBMPmDrv IOCTLs (0x22261C / 0x222630 / 0x222638) for Battery 1, Battery 2, or Both
///    - Persistent HKLM\SOFTWARE\WOW6432Node\Lenovo\PWRMGRV\ConfKeys\Data registry sync (survives reboots!)
///    - Legacy WMI fallback (IBMPC_SetBatteryChargeThreshold)
/// 2. IdeaPad / Legion / Yoga / ThinkBook:
///    - Direct \\.\EnergyDrv IOCTL 0x831020F8 (Conservation Mode read/write without Lenovo Vantage!)
///    - Legacy WMI fallback (Lenovo_BatteryMode)
/// </summary>
public class LenovoBatteryProvider : IBatteryProvider
{
    private const string ThinkPadDevicePath = @"\\.\IBMPmDrv";
    private const uint IOCTL_TP_SET_MODE = 0x22261C;
    private const uint IOCTL_TP_SET_START = 0x222630;
    private const uint IOCTL_TP_SET_STOP = 0x222638;

    private const string EnergyDrvDevicePath = @"\\.\EnergyDrv";
    private const uint IOCTL_ENERGY_DRV_BATTERY = 0x831020F8;

    private const string WmiNamespace = "root\\WMI";
    private const string ClassBatteryMode = "Lenovo_BatteryMode";
    private const string ClassThinkPad = "IBMPC_SetBatteryChargeThreshold";

    private static readonly string[] PwrmgrvRegPaths =
    {
        @"SOFTWARE\WOW6432Node\Lenovo\PWRMGRV\ConfKeys\Data",
        @"SOFTWARE\Lenovo\PWRMGRV\ConfKeys\Data",
        @"SOFTWARE\WOW6432Node\Lenovo\PWRMGRV\Data",
        @"SOFTWARE\Lenovo\PWRMGRV\Data"
    };

    private bool _hasThinkPadDriver;
    private bool _hasThinkPadRegistry;
    private bool _hasThinkPadWmi;
    private bool _hasEnergyDrv;
    private bool _hasIdeaPadWmi;
    private int _lastStopThreshold = 80;
    private int _lastStartThreshold = 75;

    public VendorType Vendor => VendorType.Lenovo;
    public bool IsThinkPad => _hasThinkPadDriver || _hasThinkPadRegistry || _hasThinkPadWmi;
    public bool SupportsCustomThreshold => IsThinkPad;
    public bool SupportsDualBattery => IsThinkPad;
    public int MinThreshold => IsThinkPad ? 40 : 60;
    public int MaxThreshold => 100;

    public string ProviderName => IsThinkPad
        ? (_hasThinkPadDriver ? "Lenovo ThinkPad IBMPmDrv (Dual-Battery Ready)" : "Lenovo ThinkPad Power Manager")
        : (_hasEnergyDrv ? "Lenovo EnergyDrv ACPI (Vantage-Free)" : "Lenovo Conservation WMI");

    public string CapabilityNote => IsThinkPad
        ? "Direct ThinkPad EC threshold control (supports custom limits & dual batteries)"
        : "Lenovo Conservation Mode hardware control via EnergyDrv/ACPI";

    public bool IsSupported { get; private set; }
    public IReadOnlyList<ThresholdOption> SupportedThresholds { get; }

    public LenovoBatteryProvider(int initialStop = 80, int initialStart = 75)
    {
        _lastStopThreshold = Math.Clamp(initialStop, 40, 100);
        _lastStartThreshold = Math.Clamp(initialStart, 35, Math.Max(35, _lastStopThreshold - 5));

        _hasThinkPadDriver = NativeDriverHelper.DeviceExists(ThinkPadDevicePath);
        _hasThinkPadRegistry = FindPwrmgrvRegistryPath() != null;
        _hasThinkPadWmi = CheckWmiClassExists(ClassThinkPad);

        _hasEnergyDrv = NativeDriverHelper.DeviceExists(EnergyDrvDevicePath);
        _hasIdeaPadWmi = CheckWmiClassExists(ClassBatteryMode);

        IsSupported = _hasThinkPadDriver || _hasThinkPadRegistry || _hasThinkPadWmi || _hasEnergyDrv || _hasIdeaPadWmi;

        if (IsThinkPad)
        {
            SupportedThresholds = new List<ThresholdOption>
            {
                new(60, "Desk Dock (60%)", "Best for ThinkPads permanently plugged into a dock"),
                new(80, "Battery Health (80%)", "Recommended sweet spot for long ThinkPad battery life"),
                new(90, "Extended Travel (90%)", "Extra runtime while avoiding 100% peak voltage stress"),
                new(100, "Full Capacity (100%)", "Charges all batteries to 100% for maximum mobility")
            };
        }
        else
        {
            SupportedThresholds = new List<ThresholdOption>
            {
                new(80, "Conservation Mode (60–80%)", "Hardware cap preventing wear while connected to wall power"),
                new(100, "Normal Charging (100%)", "Charges battery to full 100% capacity")
            };
        }
    }

    private static bool CheckWmiClassExists(string className)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {className}");
            using var results = searcher.Get();
            return results.Count > 0;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindPwrmgrvRegistryPath()
    {
        foreach (string path in PwrmgrvRegPaths)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(path, false);
                if (key != null) return path;
            }
            catch { }
        }
        return null;
    }

    public Task<int> GetCurrentThresholdAsync() => Task.Run(() =>
    {
        try
        {
            if (IsThinkPad)
            {
                // 1. Read persisted ThinkPad PWRMGRV registry threshold if present
                int? regStop = ReadThinkPadRegistryStopThreshold();
                if (regStop.HasValue)
                {
                    _lastStopThreshold = regStop.Value;
                    return regStop.Value;
                }

                // 2. Fallback to ThinkPad WMI
                if (_hasThinkPadWmi)
                {
                    using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT StopPercentage FROM {ClassThinkPad}");
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        if (obj["StopPercentage"] != null)
                        {
                            int val = Convert.ToInt32(obj["StopPercentage"]);
                            if (val >= 40 && val <= 100)
                            {
                                _lastStopThreshold = val;
                                return val;
                            }
                        }
                    }
                }

                return _lastStopThreshold;
            }
            else
            {
                // 1. Query \\.\EnergyDrv Conservation Mode state (selector 0xFF)
                if (_hasEnergyDrv)
                {
                    byte[] inBuf = new byte[4];
                    inBuf[0] = 0xFF;
                    byte[] outBuf = new byte[16];
                    if (NativeDriverHelper.SendIoControl(EnergyDrvDevicePath, IOCTL_ENERGY_DRV_BATTERY, inBuf, outBuf, out uint returned) && returned >= 4)
                    {
                        uint flags = BitConverter.ToUInt32(outBuf, 0);
                        // Bit 5 (0x20) indicates Conservation Mode enabled
                        bool conservationActive = (flags & (1u << 5)) != 0;
                        return conservationActive ? 80 : 100;
                    }
                }

                // 2. Fallback to Lenovo_BatteryMode WMI
                if (_hasIdeaPadWmi)
                {
                    using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT ConservationMode FROM {ClassBatteryMode}");
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        if (obj["ConservationMode"] != null)
                        {
                            bool active = Convert.ToBoolean(obj["ConservationMode"]);
                            return active ? 80 : 100;
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LenovoBatteryProvider] Error reading threshold: {ex.Message}");
        }

        return _lastStopThreshold;
    });

    public Task<bool> SetThresholdAsync(int percentage)
        => SetThresholdAsync(percentage, null, 0);

    public Task<bool> SetThresholdAsync(int stopPercentage, int? startPercentage, int batteryIndex = 0) => Task.Run(() =>
    {
        int clampedStop = Math.Clamp(stopPercentage, MinThreshold, MaxThreshold);
        int clampedStart = startPercentage.HasValue
            ? Math.Clamp(startPercentage.Value, 30, Math.Max(30, clampedStop - 5))
            : Math.Max(40, clampedStop - 5);

        try
        {
            if (IsThinkPad)
            {
                return ApplyThinkPadThreshold(clampedStop, clampedStart, batteryIndex);
            }
            else
            {
                return ApplyIdeaPadConservation(clampedStop <= 85);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LenovoBatteryProvider] Error setting threshold: {ex.Message}");
            return false;
        }
    });

    private bool ApplyThinkPadThreshold(int stopPct, int startPct, int batteryIndex)
    {
        bool anySuccess = false;
        // Target batteries: 0 = Both (1 & 2), 1 = Battery 1 (Internal), 2 = Battery 2 (External)
        int[] targets = batteryIndex switch
        {
            1 => new[] { 1 },
            2 => new[] { 2 },
            _ => new[] { 1, 2 }
        };

        // 1. Send direct IOCTLs to \\.\IBMPmDrv for immediate EC update
        if (_hasThinkPadDriver)
        {
            foreach (int batId in targets)
            {
                bool ok = SendThinkPadIoctlForBattery(batId, stopPct, startPct);
                if (ok) anySuccess = true;
            }
        }

        // 2. Sync to Lenovo PWRMGRV registry keys so threshold survives reboots!
        bool regOk = WriteThinkPadRegistryThreshold(stopPct, startPct, batteryIndex);
        if (regOk) anySuccess = true;

        // 3. Fallback to ThinkPad WMI class if present
        if (!anySuccess && _hasThinkPadWmi)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {ClassThinkPad}");
                foreach (ManagementObject obj in searcher.Get())
                {
                    using var inParams = obj.GetMethodParameters("SetStopPercentage");
                    inParams["Percentage"] = (uint)stopPct;
                    obj.InvokeMethod("SetStopPercentage", inParams, null);
                    anySuccess = true;
                    break;
                }
            }
            catch { }
        }

        if (anySuccess)
        {
            _lastStopThreshold = stopPct;
            _lastStartThreshold = startPct;
        }

        return anySuccess;
    }

    private static bool SendThinkPadIoctlForBattery(int batteryId, int stopPct, int startPct)
    {
        // batteryId: 1 = Primary/Internal, 2 = Secondary/External
        uint batMask = (uint)(batteryId << 8);
        byte[] outBuf = new byte[4];

        if (stopPct >= 100)
        {
            // Clear thresholds (0) and restore automatic mode
            byte[] zeroPayload = BitConverter.GetBytes(batMask | 0u);
            NativeDriverHelper.SendIoControl(ThinkPadDevicePath, IOCTL_TP_SET_STOP, zeroPayload, outBuf, out _);
            NativeDriverHelper.SendIoControl(ThinkPadDevicePath, IOCTL_TP_SET_START, zeroPayload, outBuf, out _);

            byte[] autoMode = BitConverter.GetBytes(batMask | 0u);
            bool modeOk = NativeDriverHelper.SendIoControl(ThinkPadDevicePath, IOCTL_TP_SET_MODE, autoMode, outBuf, out _);
            return modeOk && (BitConverter.ToUInt32(outBuf, 0) & 0x80000000u) == 0;
        }
        else
        {
            // Enable custom threshold mode for this battery, then set stop and start thresholds
            byte[] modePayload = BitConverter.GetBytes(batMask | 1u);
            NativeDriverHelper.SendIoControl(ThinkPadDevicePath, IOCTL_TP_SET_MODE, modePayload, outBuf, out _);

            byte[] stopPayload = BitConverter.GetBytes(batMask | (uint)Math.Clamp(stopPct, 40, 99));
            bool stopOk = NativeDriverHelper.SendIoControl(ThinkPadDevicePath, IOCTL_TP_SET_STOP, stopPayload, outBuf, out _);
            bool stopAccepted = stopOk && (BitConverter.ToUInt32(outBuf, 0) & 0x80000000u) == 0;

            byte[] startPayload = BitConverter.GetBytes(batMask | (uint)Math.Clamp(startPct, 30, Math.Max(30, stopPct - 5)));
            NativeDriverHelper.SendIoControl(ThinkPadDevicePath, IOCTL_TP_SET_START, startPayload, outBuf, out _);

            return stopAccepted;
        }
    }

    private static int? ReadThinkPadRegistryStopThreshold()
    {
        string? basePath = FindPwrmgrvRegistryPath();
        if (basePath == null) return null;

        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(basePath, false);
            if (root == null) return null;

            // Check direct values first
            if (TryReadRegStop(root, out int directVal)) return directVal;

            // Check battery subkeys (e.g., per-battery serial folders on dual-battery ThinkPads)
            foreach (string subName in root.GetSubKeyNames())
            {
                using var sub = root.OpenSubKey(subName, false);
                if (sub != null && TryReadRegStop(sub, out int subVal))
                {
                    return subVal;
                }
            }
        }
        catch { }

        return null;
    }

    private static bool TryReadRegStop(RegistryKey key, out int stopPct)
    {
        stopPct = 100;
        object? ctrl = key.GetValue("ChargeStopControl");
        object? pct = key.GetValue("ChargeStopPercentage");
        if (ctrl != null && pct != null)
        {
            bool enabled = Convert.ToInt32(ctrl) != 0;
            int val = Convert.ToInt32(pct);
            stopPct = enabled && val >= 40 && val <= 99 ? val : 100;
            return true;
        }
        return false;
    }

    private static bool WriteThinkPadRegistryThreshold(int stopPct, int startPct, int batteryIndex)
    {
        string? basePath = FindPwrmgrvRegistryPath();
        if (basePath == null) return false;

        bool enable = stopPct < 100;
        int writtenCount = 0;

        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(basePath, writable: true);
            if (root == null) return false;

            string[] subNames = root.GetSubKeyNames();
            if (subNames.Length > 0)
            {
                for (int i = 0; i < subNames.Length; i++)
                {
                    // If user targeted Battery 1 or Battery 2 specifically, match subkey order when multiple exist
                    if (batteryIndex > 0 && subNames.Length > 1 && (i + 1) != batteryIndex)
                        continue;

                    using var sub = root.OpenSubKey(subNames[i], writable: true);
                    if (sub == null) continue;

                    sub.SetValue("ChargeStopControl", enable ? 1 : 0, RegistryValueKind.DWord);
                    sub.SetValue("ChargeStopPercentage", enable ? stopPct : 100, RegistryValueKind.DWord);
                    sub.SetValue("ChargeStartControl", enable ? 1 : 0, RegistryValueKind.DWord);
                    sub.SetValue("ChargeStartPercentage", enable ? startPct : 0, RegistryValueKind.DWord);
                    writtenCount++;
                }
            }
            else
            {
                root.SetValue("ChargeStopControl", enable ? 1 : 0, RegistryValueKind.DWord);
                root.SetValue("ChargeStopPercentage", enable ? stopPct : 100, RegistryValueKind.DWord);
                root.SetValue("ChargeStartControl", enable ? 1 : 0, RegistryValueKind.DWord);
                root.SetValue("ChargeStartPercentage", enable ? startPct : 0, RegistryValueKind.DWord);
                writtenCount++;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LenovoBatteryProvider] Registry write error (Admin required): {ex.Message}");
        }

        return writtenCount > 0;
    }

    private bool ApplyIdeaPadConservation(bool enable)
    {
        // 1. Direct \\.\EnergyDrv IOCTL (0x03 = enable/toggle or 0x05 = disable depending on VPC revision)
        if (_hasEnergyDrv)
        {
            byte[] inBuf = new byte[4];
            // Standard AcpiVpc / EnergyDrv: 0x03 = Enable Conservation Mode, 0x05 = Disable Conservation Mode
            inBuf[0] = enable ? (byte)0x03 : (byte)0x05;
            byte[] outBuf = new byte[4];
            if (NativeDriverHelper.SendIoControl(EnergyDrvDevicePath, IOCTL_ENERGY_DRV_BATTERY, inBuf, outBuf, out _))
            {
                _lastStopThreshold = enable ? 80 : 100;
                return true;
            }
        }

        // 2. Fallback to Lenovo_BatteryMode WMI
        if (_hasIdeaPadWmi)
        {
            using var searcher = new ManagementObjectSearcher(WmiNamespace, $"SELECT * FROM {ClassBatteryMode}");
            foreach (ManagementObject obj in searcher.Get())
            {
                using var inParams = obj.GetMethodParameters("SetConservationMode");
                inParams["Mode"] = enable ? 1u : 0u;
                obj.InvokeMethod("SetConservationMode", inParams, null);
                _lastStopThreshold = enable ? 80 : 100;
                return true;
            }
        }

        return false;
    }

    public async Task<BatterySnapshot> GetSnapshotAsync()
    {
        int threshold = await GetCurrentThresholdAsync().ConfigureAwait(false);
        string activeLabel = SupportedThresholds.FirstOrDefault(t => t.Percentage == threshold)?.Label ?? $"Custom Limit ({threshold}%)";
        return await Task.Run(() => WindowsBatteryReader.ReadSnapshot(
            threshold,
            activeLabel,
            startThreshold: IsThinkPad ? _lastStartThreshold : 0,
            isHardwareControlled: true)).ConfigureAwait(false);
    }
}
