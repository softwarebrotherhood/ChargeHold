using ChargeHold.Core.Models;

namespace ChargeHold.Core.Services;

public enum BatteryAlertKind
{
    ChargerConnected,
    ChargerDisconnected,
    ChargeTargetReached,
    LowBattery,
    TravelModeRestored
}

public sealed record BatteryAlertEvent(
    BatteryAlertKind Kind,
    string Title,
    string Message,
    string AccentHex,
    bool PlayChime = true);

/// <summary>
/// Evaluates battery snapshots against user preferences to produce one-shot notifications
/// (with hysteresis so alerts never spam) for:
/// 1. AC charger plugged in / unplugged
/// 2. Charge target reached (e.g. 80%, 100%, or custom threshold) on all laptops
/// 3. Minimum / low battery warning (default 20%, configurable 10%-40%)
/// </summary>
public class BatteryAlertEvaluator
{
    private bool? _lastPluggedIn;
    private bool _highAlertFired;
    private bool _lowAlertFired;

    public void ResetHighAlertCycle() => _highAlertFired = false;

    public void ResetLowAlertCycle() => _lowAlertFired = false;

    public IReadOnlyList<BatteryAlertEvent> Evaluate(
        BatterySnapshot snapshot,
        AppSettings settings,
        bool isHardwareControlled,
        bool suppressUnplugAlert = false)
    {
        var events = new List<BatteryAlertEvent>();
        int percent = BatteryManager.GetMonitoredPercentage(snapshot, settings.BatteryTargetIndex);
        int target = snapshot.CurrentThresholdPercentage;
        int lowThreshold = Math.Clamp(settings.LowBatteryThreshold, 10, 40);

        // 1. Detect AC charger plug / unplug transitions (never fires on initial startup reading)
        if (_lastPluggedIn.HasValue && _lastPluggedIn.Value != snapshot.IsPluggedIn)
        {
            if (snapshot.IsPluggedIn)
            {
                // Plugging in resets the low-battery discharge alert
                _lowAlertFired = false;

                if (settings.NotifyPlugUnplug)
                {
                    string limitDetail = isHardwareControlled
                        ? $"BIOS limit: {target}%."
                        : $"Alert limit: {target}%.";

                    events.Add(new BatteryAlertEvent(
                        BatteryAlertKind.ChargerConnected,
                        "Charger Connected",
                        $"AC power plugged in at {percent}%. {limitDetail}",
                        "#10B981",
                        PlayChime: true));
                }
            }
            else
            {
                // Unplugging resets the high-charge alert
                _highAlertFired = false;

                if (settings.NotifyPlugUnplug && !suppressUnplugAlert)
                {
                    events.Add(new BatteryAlertEvent(
                        BatteryAlertKind.ChargerDisconnected,
                        "Charger Disconnected",
                        $"AC charger unplugged at {percent}%. Running on battery.",
                        "#38BDF8",
                        PlayChime: false));
                }
            }
        }
        _lastPluggedIn = snapshot.IsPluggedIn;

        // 2. High / Target Charge Reached alert (plugged in)
        if (snapshot.IsPluggedIn)
        {
            _lowAlertFired = false;

            if (percent >= target)
            {
                bool shouldFireHigh = !isHardwareControlled || settings.NotifyChargeReached;
                if (shouldFireHigh && !_highAlertFired)
                {
                    _highAlertFired = true;

                    if (!isHardwareControlled)
                    {
                        events.Add(new BatteryAlertEvent(
                            BatteryAlertKind.ChargeTargetReached,
                            "Charge Limit Reached",
                            $"Battery reached {percent}% (limit: {target}%). Unplug charger to preserve lifespan.",
                            "#F59E0B",
                            PlayChime: true));
                    }
                    else if (target >= 100)
                    {
                        events.Add(new BatteryAlertEvent(
                            BatteryAlertKind.ChargeTargetReached,
                            "Battery Full (100%)",
                            "Battery reached 100% full charge. You can safely unplug your charger.",
                            "#10B981",
                            PlayChime: true));
                    }
                    else
                    {
                        events.Add(new BatteryAlertEvent(
                            BatteryAlertKind.ChargeTargetReached,
                            "Charge Limit Reached",
                            $"Battery reached {percent}% (held at {target}% limit). Ready whenever you need to unplug.",
                            "#10B981",
                            PlayChime: true));
                    }
                }
            }
            else if (percent <= target - 5)
            {
                _highAlertFired = false;
            }
        }
        else
        {
            // 3. Low / Minimum Battery alert (discharging / on battery)
            _highAlertFired = false;

            if (percent > 0 && percent <= lowThreshold)
            {
                if (settings.NotifyLowBattery && !_lowAlertFired)
                {
                    _lowAlertFired = true;
                    events.Add(new BatteryAlertEvent(
                        BatteryAlertKind.LowBattery,
                        "Low Battery Warning",
                        $"Battery dropped to {percent}% (minimum: {lowThreshold}%). Plug in your charger to avoid deep discharge.",
                        "#EF4444",
                        PlayChime: true));
                }
            }
            else if (percent >= lowThreshold + 5)
            {
                _lowAlertFired = false;
            }
        }

        return events;
    }
}
