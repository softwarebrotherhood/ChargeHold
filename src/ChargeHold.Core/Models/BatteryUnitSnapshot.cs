namespace ChargeHold.Core.Models;

public record BatteryUnitSnapshot
{
    public int Index { get; init; } = 1;
    public string Name { get; init; } = "Battery 1";
    public int ChargePercentage { get; init; }
    public bool IsPluggedIn { get; init; }
    public bool IsCharging { get; init; }
    public bool IsDischarging { get; init; }
    public int DesignCapacityMWh { get; init; }
    public int FullChargeCapacityMWh { get; init; }
    public int RemainingCapacityMWh { get; init; }
    public int HealthPercentage => DesignCapacityMWh > 0 && FullChargeCapacityMWh > 0
        ? Math.Min(100, (int)Math.Round((double)FullChargeCapacityMWh / DesignCapacityMWh * 100))
        : 100;
    public double VoltageVolts { get; init; }
    public double RateWatts { get; init; }
    public int CycleCount { get; init; } = -1;
}
