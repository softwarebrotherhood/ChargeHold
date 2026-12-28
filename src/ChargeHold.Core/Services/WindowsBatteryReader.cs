using System.Management;
using ChargeHold.Core.Models;

namespace ChargeHold.Core.Services;

public static class WindowsBatteryReader
{
    private static readonly object CacheLock = new();
    private static List<int>? _cachedDesignCapacities;
    private static List<int>? _cachedCycleCounts;

    public static void ClearCache()
    {
        lock (CacheLock)
        {
            _cachedDesignCapacities = null;
            _cachedCycleCounts = null;
        }
    }

    public static BatterySnapshot ReadSnapshot(
        int currentThreshold = 100,
        string activeModeLabel = "",
        int startThreshold = 0,
        bool isHardwareControlled = false)
    {
        var cimBatteries = new List<(string Name, int Percent, int RemainingMinutes, bool IsCharging, bool IsDischarging)>();
        var wmiStatuses = new List<(bool PowerOnline, bool Charging, bool Discharging, int RemainingCap, double Voltage, double RateWatts)>();
        var fullCapacities = new List<int>();
        List<int> designCapacities;
        List<int> cycleCounts;

        // 1. Read ALL Win32_Battery instances (supports single & dual-battery laptops like ThinkPad T440/T480)
        try
        {
            using var searcher = new ManagementObjectSearcher("root\\CIMV2", "SELECT Name, EstimatedChargeRemaining, BatteryStatus, EstimatedRunTime FROM Win32_Battery");
            int idx = 1;
            foreach (ManagementObject obj in searcher.Get())
            {
                string name = obj["Name"]?.ToString()?.Trim() ?? $"Battery {idx}";
                int pct = obj["EstimatedChargeRemaining"] != null ? Convert.ToInt32(obj["EstimatedChargeRemaining"]) : 100;
                int mins = obj["EstimatedRunTime"] != null ? Convert.ToInt32(obj["EstimatedRunTime"]) : -1;
                bool chg = false;
                bool dis = false;

                if (obj["BatteryStatus"] != null)
                {
                    int status = Convert.ToInt32(obj["BatteryStatus"]);
                    // 1 = Discharging/Other, 2 = AC/Unknown, 3 = Fully Charged, 6/7/8/9 = Charging
                    chg = status is 6 or 7 or 8 or 9;
                    dis = status == 1;
                }

                cimBatteries.Add((name, Math.Clamp(pct, 0, 100), mins, chg, dis));
                idx++;
            }
        }
        catch { }

        // 2. Read ALL root\wmi:BatteryStatus instances (FIX: check dr > 0 before falling through to ChargeRate!)
        try
        {
            using var searcherWmi = new ManagementObjectSearcher("root\\wmi", "SELECT PowerOnline, Charging, Discharging, RemainingCapacity, Voltage, DischargeRate, ChargeRate FROM BatteryStatus");
            foreach (ManagementObject obj in searcherWmi.Get())
            {
                bool online = obj["PowerOnline"] != null && Convert.ToBoolean(obj["PowerOnline"]);
                bool charging = obj["Charging"] != null && Convert.ToBoolean(obj["Charging"]);
                bool discharging = obj["Discharging"] != null && Convert.ToBoolean(obj["Discharging"]);
                int remCap = obj["RemainingCapacity"] != null ? Convert.ToInt32(obj["RemainingCapacity"]) : 0;

                double volts = 0;
                if (obj["Voltage"] != null)
                {
                    double mv = Convert.ToDouble(obj["Voltage"]);
                    if (mv > 0 && mv < 100000) volts = Math.Round(mv / 1000.0, 2);
                }

                // IMPORTANT FIX: DischargeRate is 0 (non-null!) when charging, so do NOT use else-if on null!
                double watts = ComputeSignedWatts(
                    obj["ChargeRate"] != null ? Convert.ToDouble(obj["ChargeRate"]) : 0,
                    obj["DischargeRate"] != null ? Convert.ToDouble(obj["DischargeRate"]) : 0,
                    charging,
                    discharging);

                wmiStatuses.Add((online, charging, discharging, remCap, volts, watts));
            }
        }
        catch { }

        // 3. Read ALL FullChargedCapacity entries
        try
        {
            using var searcherFull = new ManagementObjectSearcher("root\\wmi", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity");
            foreach (ManagementObject obj in searcherFull.Get())
            {
                if (obj["FullChargedCapacity"] != null)
                {
                    fullCapacities.Add(Convert.ToInt32(obj["FullChargedCapacity"]));
                }
            }
        }
        catch { }

        // 4. Cached static DesignCapacity + CycleCount for ALL batteries
        lock (CacheLock)
        {
            if (_cachedDesignCapacities == null || _cachedDesignCapacities.Count == 0)
            {
                var foundDesign = new List<int>();
                try
                {
                    using var searcherStatic = new ManagementObjectSearcher("root\\wmi", "SELECT DesignedCapacity FROM BatteryStaticData");
                    foreach (ManagementObject obj in searcherStatic.Get())
                    {
                        if (obj["DesignedCapacity"] != null)
                            foundDesign.Add(Convert.ToInt32(obj["DesignedCapacity"]));
                    }
                }
                catch { }

                if (foundDesign.Count == 0)
                {
                    try
                    {
                        using var searcherDesign = new ManagementObjectSearcher("root\\CIMV2", "SELECT DesignCapacity FROM Win32_PortableBattery");
                        foreach (ManagementObject obj in searcherDesign.Get())
                        {
                            if (obj["DesignCapacity"] != null)
                                foundDesign.Add(Convert.ToInt32(obj["DesignCapacity"]));
                        }
                    }
                    catch { }
                }

                if (foundDesign.Count > 0)
                {
                    _cachedDesignCapacities = foundDesign;
                }
            }
            designCapacities = _cachedDesignCapacities ?? new List<int>();

            if (_cachedCycleCounts == null)
            {
                var foundCycles = new List<int>();
                try
                {
                    using var searcherCycle = new ManagementObjectSearcher("root\\wmi", "SELECT CycleCount FROM BatteryCycleCount");
                    foreach (ManagementObject obj in searcherCycle.Get())
                    {
                        if (obj["CycleCount"] != null)
                            foundCycles.Add(Convert.ToInt32(obj["CycleCount"]));
                    }
                }
                catch { }

                if (foundCycles.Count > 0)
                {
                    _cachedCycleCounts = foundCycles;
                }
            }
            cycleCounts = _cachedCycleCounts ?? new List<int>();
        }

        // 5. Build per-battery BatteryUnitSnapshot list
        int batteryCount = Math.Max(cimBatteries.Count, wmiStatuses.Count);
        var units = new List<BatteryUnitSnapshot>(batteryCount);

        for (int i = 0; i < batteryCount; i++)
        {
            bool hasCim = i < cimBatteries.Count;
            bool hasWmi = i < wmiStatuses.Count;
            int fullCap = i < fullCapacities.Count ? fullCapacities[i] : 0;
            int designCap = i < designCapacities.Count ? designCapacities[i] : 0;
            int cycles = i < cycleCounts.Count ? cycleCounts[i] : -1;

            int pct;
            if (hasWmi && fullCap > 0 && wmiStatuses[i].RemainingCap > 0)
            {
                pct = Math.Clamp((int)Math.Round((double)wmiStatuses[i].RemainingCap / fullCap * 100.0), 0, 100);
            }
            else if (hasCim)
            {
                pct = cimBatteries[i].Percent;
            }
            else
            {
                pct = 100;
            }

            string unitLabel = batteryCount > 1
                ? (i == 0 ? "Battery 1 (Internal)" : $"Battery {i + 1} (External)")
                : (hasCim && !string.IsNullOrWhiteSpace(cimBatteries[i].Name) ? cimBatteries[i].Name : "Primary Battery");

            units.Add(new BatteryUnitSnapshot
            {
                Index = i + 1,
                Name = unitLabel,
                ChargePercentage = pct,
                IsPluggedIn = hasWmi ? wmiStatuses[i].PowerOnline : (hasCim && !cimBatteries[i].IsDischarging),
                IsCharging = hasWmi ? wmiStatuses[i].Charging : (hasCim && cimBatteries[i].IsCharging),
                IsDischarging = hasWmi ? wmiStatuses[i].Discharging : (hasCim && cimBatteries[i].IsDischarging),
                DesignCapacityMWh = designCap,
                FullChargeCapacityMWh = fullCap,
                RemainingCapacityMWh = hasWmi ? wmiStatuses[i].RemainingCap : 0,
                VoltageVolts = hasWmi ? wmiStatuses[i].Voltage : 0,
                RateWatts = hasWmi ? wmiStatuses[i].RateWatts : 0,
                CycleCount = cycles
            });
        }

        return AggregateUnits(units, cimBatteries, currentThreshold, activeModeLabel, startThreshold, isHardwareControlled);
    }

    public static double ComputeSignedWatts(double chargeRateMw, double dischargeRateMw, bool isCharging, bool isDischarging)
    {
        // Ignore sentinel/invalid uint32 values like 0xFFFFFFFF (4294967295)
        bool validDischarge = dischargeRateMw > 0 && dischargeRateMw < 500_000;
        bool validCharge = chargeRateMw > 0 && chargeRateMw < 500_000;

        if (validDischarge && (isDischarging || !validCharge))
        {
            return Math.Round(-dischargeRateMw / 1000.0, 1);
        }

        if (validCharge && (isCharging || !validDischarge))
        {
            return Math.Round(chargeRateMw / 1000.0, 1);
        }

        return 0;
    }

    public static BatterySnapshot AggregateUnits(
        IReadOnlyList<BatteryUnitSnapshot> units,
        List<(string Name, int Percent, int RemainingMinutes, bool IsCharging, bool IsDischarging)>? cimInfo = null,
        int currentThreshold = 100,
        string activeModeLabel = "",
        int startThreshold = 0,
        bool isHardwareControlled = false)
    {
        if (units.Count == 0)
        {
            return new BatterySnapshot
            {
                ChargePercentage = 100,
                IsPluggedIn = true,
                CurrentThresholdPercentage = currentThreshold,
                StartThresholdPercentage = startThreshold,
                ActiveModeLabel = activeModeLabel,
                IsHardwareControlled = isHardwareControlled,
                Batteries = units,
                Timestamp = DateTime.UtcNow
            };
        }

        int totalDesign = units.Sum(u => Math.Max(0, u.DesignCapacityMWh));
        int totalFull = units.Sum(u => Math.Max(0, u.FullChargeCapacityMWh));
        int totalRemaining = units.Sum(u => Math.Max(0, u.RemainingCapacityMWh));

        int combinedPercent;
        if (totalFull > 0 && totalRemaining > 0)
        {
            combinedPercent = Math.Clamp((int)Math.Round((double)totalRemaining / totalFull * 100.0), 0, 100);
        }
        else if (totalFull > 0)
        {
            double weighted = units.Sum(u => u.ChargePercentage * Math.Max(1, u.FullChargeCapacityMWh));
            combinedPercent = Math.Clamp((int)Math.Round(weighted / totalFull), 0, 100);
        }
        else
        {
            combinedPercent = (int)Math.Round(units.Average(u => u.ChargePercentage));
        }

        bool isPluggedIn = units.Any(u => u.IsPluggedIn);
        bool isCharging = units.Any(u => u.IsCharging);
        bool isDischarging = !isCharging && units.Any(u => u.IsDischarging);

        var validVoltages = units.Where(u => u.VoltageVolts > 0).Select(u => u.VoltageVolts).ToList();
        double avgVoltage = validVoltages.Count > 0 ? Math.Round(validVoltages.Average(), 2) : 0;

        double totalWatts = Math.Round(units.Sum(u => u.RateWatts), 1);

        var validCycles = units.Where(u => u.CycleCount >= 0).Select(u => u.CycleCount).ToList();
        int cycleCount = validCycles.Count > 0 ? validCycles.Max() : -1;

        int remainingMinutes = cimInfo != null && cimInfo.Count > 0
            ? cimInfo.Where(c => c.RemainingMinutes > 0 && c.RemainingMinutes < 100000).Sum(c => c.RemainingMinutes)
            : -1;

        return new BatterySnapshot
        {
            ChargePercentage = combinedPercent,
            IsPluggedIn = isPluggedIn,
            IsCharging = isCharging,
            IsDischarging = isDischarging,
            EstimatedRemainingMinutes = remainingMinutes > 0 ? remainingMinutes : -1,
            DesignCapacityMWh = totalDesign,
            FullChargeCapacityMWh = totalFull,
            CycleCount = cycleCount,
            VoltageVolts = avgVoltage,
            RateWatts = totalWatts,
            CurrentThresholdPercentage = currentThreshold,
            StartThresholdPercentage = startThreshold,
            ActiveModeLabel = activeModeLabel,
            IsHardwareControlled = isHardwareControlled,
            Batteries = units,
            Timestamp = DateTime.UtcNow
        };
    }
}
