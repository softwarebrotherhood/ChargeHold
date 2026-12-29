using ChargeHold.Core.Models;
using ChargeHold.Core.Providers;
using ChargeHold.Core.Services;
using Xunit;

namespace ChargeHold.Tests;

public class BatteryCoreTests
{
    [Fact]
    public void ComputeSignedWatts_ReturnsPositiveWatts_WhenChargingAndDischargeRateIsZero()
    {
        // Regression test for WMI DischargeRate == 0 masking ChargeRate
        double watts = WindowsBatteryReader.ComputeSignedWatts(
            chargeRateMw: 32500,
            dischargeRateMw: 0,
            isCharging: true,
            isDischarging: false);

        Assert.Equal(32.5, watts);
    }

    [Fact]
    public void ComputeSignedWatts_ReturnsNegativeWatts_WhenDischarging()
    {
        double watts = WindowsBatteryReader.ComputeSignedWatts(
            chargeRateMw: 0,
            dischargeRateMw: 14200,
            isCharging: false,
            isDischarging: true);

        Assert.Equal(-14.2, watts);
    }

    [Fact]
    public void ComputeSignedWatts_IgnoresOverflowSentinelValues()
    {
        double watts = WindowsBatteryReader.ComputeSignedWatts(
            chargeRateMw: uint.MaxValue,
            dischargeRateMw: uint.MaxValue,
            isCharging: true,
            isDischarging: false);

        Assert.Equal(0, watts);
    }

    [Fact]
    public void AggregateUnits_ComputesDualBatteryWeightedPercentageAndTotals()
    {
        var units = new List<BatteryUnitSnapshot>
        {
            new()
            {
                Index = 1,
                Name = "Battery 1 (Internal)",
                ChargePercentage = 80,
                DesignCapacityMWh = 24000,
                FullChargeCapacityMWh = 20000,
                RemainingCapacityMWh = 16000,
                VoltageVolts = 11.4,
                RateWatts = -5.5,
                CycleCount = 320,
                IsPluggedIn = false,
                IsDischarging = true
            },
            new()
            {
                Index = 2,
                Name = "Battery 2 (External)",
                ChargePercentage = 50,
                DesignCapacityMWh = 48000,
                FullChargeCapacityMWh = 40000,
                RemainingCapacityMWh = 20000,
                VoltageVolts = 11.8,
                RateWatts = -8.5,
                CycleCount = 410,
                IsPluggedIn = false,
                IsDischarging = true
            }
        };

        var snap = WindowsBatteryReader.AggregateUnits(units, currentThreshold: 80, activeModeLabel: "Battery Health (80%)", isHardwareControlled: true);

        Assert.True(snap.HasMultipleBatteries);
        Assert.Equal(2, snap.Batteries.Count);
        Assert.Equal(60, snap.ChargePercentage); // (16000 + 20000) / (20000 + 40000) = 60%
        Assert.Equal(72000, snap.DesignCapacityMWh);
        Assert.Equal(60000, snap.FullChargeCapacityMWh);
        Assert.Equal(-14.0, snap.RateWatts);
        Assert.Equal(410, snap.CycleCount);
        Assert.Equal(80, BatteryManager.GetMonitoredPercentage(snap, 1));
        Assert.Equal(50, BatteryManager.GetMonitoredPercentage(snap, 2));
        Assert.Equal(60, BatteryManager.GetMonitoredPercentage(snap, 0));
    }

    [Fact]
    public void AppSettingsService_PersistsAndSanitizesSettingsAcrossRestarts()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"chargehold_test_{Guid.NewGuid():N}.json");
        try
        {
            var svc = new AppSettingsService(tempFile);
            svc.Save(new AppSettings
            {
                Theme = "Dark",
                StartMinimized = true,
                SavedThresholdPercentage = 90,
                SavedStartThresholdPercentage = 85,
                BatteryTargetIndex = 2,
                IsTravelModeActive = true,
                TravelRestoreThreshold = 80
            });

            var reloaded = svc.Load();
            Assert.Equal("Dark", reloaded.Theme);
            Assert.True(reloaded.StartMinimized);
            Assert.Equal(90, reloaded.SavedThresholdPercentage);
            Assert.Equal(85, reloaded.SavedStartThresholdPercentage);
            Assert.Equal(2, reloaded.BatteryTargetIndex);
            Assert.True(reloaded.IsTravelModeActive);
            Assert.Equal(80, reloaded.TravelRestoreThreshold);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Theory]
    [InlineData(HpBatteryProvider.ValHealth, 80)]
    [InlineData(HpBatteryProvider.ValAdaptive, 85)]
    [InlineData(HpBatteryProvider.ValDuration, 100)]
    [InlineData("80%", 80)]
    [InlineData("100%", 100)]
    public void HpBatteryProvider_MapsBiosStringsCorrectly(string raw, int expected)
    {
        Assert.Equal(expected, HpBatteryProvider.MapValueToPercentage(raw));
    }

    [Fact]
    public void BatteryTelemetryService_TracksPeakChargeAndAverageDrain()
    {
        var svc = new BatteryTelemetryService();
        svc.RecordSnapshot(new BatterySnapshot { ChargePercentage = 75, RateWatts = 28.5, IsCharging = true, IsPluggedIn = true });
        svc.RecordSnapshot(new BatterySnapshot { ChargePercentage = 74, RateWatts = -10.0, IsDischarging = true });
        svc.RecordSnapshot(new BatterySnapshot { ChargePercentage = 73, RateWatts = -14.0, IsDischarging = true });

        Assert.Equal(28.5, svc.PeakChargingWatts);
        Assert.Equal(14.0, svc.PeakDrainWatts);
        Assert.Equal(12.0, svc.AverageDrainWatts);
    }

    [Fact]
    public void AppSettings_SupportPrompt_RespectsLaunchCountSnoozeAndPermanentDismiss()
    {
        var now = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        var s = new AppSettings { LaunchCount = 1 };
        Assert.False(s.ShouldShowSupportPrompt(now)); // Never nags on first launch

        s.LaunchCount = 2;
        Assert.True(s.ShouldShowSupportPrompt(now));

        s.LastSupportPromptUtc = now.AddDays(-5); // Snoozed within 14 days
        Assert.False(s.ShouldShowSupportPrompt(now));

        s.LastSupportPromptUtc = now.AddDays(-15); // Snooze expired
        Assert.True(s.ShouldShowSupportPrompt(now));

        s.SupportPromptDismissed = true; // Permanently dismissed
        Assert.False(s.ShouldShowSupportPrompt(now));
    }

    [Fact]
    public void BatteryAlertEvaluator_FiresPlugAndUnplugOncePerTransition_NotOnStartup()
    {
        var evaluator = new BatteryAlertEvaluator();
        var settings = new AppSettings { NotifyPlugUnplug = true, NotifyLowBattery = false, NotifyChargeReached = false };

        // Initial startup reading should NOT trigger a false plug/unplug notification
        var first = evaluator.Evaluate(
            new BatterySnapshot { ChargePercentage = 60, IsPluggedIn = false, CurrentThresholdPercentage = 80 },
            settings,
            isHardwareControlled: true);
        Assert.Empty(first);

        // Plugging charger in fires ChargerConnected
        var plugged = evaluator.Evaluate(
            new BatterySnapshot { ChargePercentage = 60, IsPluggedIn = true, IsCharging = true, CurrentThresholdPercentage = 80 },
            settings,
            isHardwareControlled: true);
        Assert.Single(plugged);
        Assert.Equal(BatteryAlertKind.ChargerConnected, plugged[0].Kind);

        // Staying plugged in does NOT repeat
        var stillPlugged = evaluator.Evaluate(
            new BatterySnapshot { ChargePercentage = 65, IsPluggedIn = true, IsCharging = true, CurrentThresholdPercentage = 80 },
            settings,
            isHardwareControlled: true);
        Assert.Empty(stillPlugged);

        // Unplugging fires ChargerDisconnected
        var unplugged = evaluator.Evaluate(
            new BatterySnapshot { ChargePercentage = 65, IsPluggedIn = false, IsDischarging = true, CurrentThresholdPercentage = 80 },
            settings,
            isHardwareControlled: true);
        Assert.Single(unplugged);
        Assert.Equal(BatteryAlertKind.ChargerDisconnected, unplugged[0].Kind);
    }

    [Fact]
    public void BatteryAlertEvaluator_FiresLowBatteryOnceWithHysteresisReset()
    {
        var evaluator = new BatteryAlertEvaluator();
        var settings = new AppSettings { NotifyLowBattery = true, LowBatteryThreshold = 20, NotifyPlugUnplug = false };

        // Above minimum -> no alert
        Assert.Empty(evaluator.Evaluate(
            new BatterySnapshot { ChargePercentage = 25, IsPluggedIn = false, CurrentThresholdPercentage = 80 },
            settings,
            isHardwareControlled: true));

        // Drops to 20% -> fires LowBattery
        var low = evaluator.Evaluate(
            new BatterySnapshot { ChargePercentage = 20, IsPluggedIn = false, CurrentThresholdPercentage = 80 },
            settings,
            isHardwareControlled: true);
        Assert.Single(low);
        Assert.Equal(BatteryAlertKind.LowBattery, low[0].Kind);

        // Drops further to 18% -> does NOT spam
        Assert.Empty(evaluator.Evaluate(
            new BatterySnapshot { ChargePercentage = 18, IsPluggedIn = false, CurrentThresholdPercentage = 80 },
            settings,
            isHardwareControlled: true));

        // Plugging in resets cycle; unplugging again at 20% triggers fresh warning
        evaluator.Evaluate(new BatterySnapshot { ChargePercentage = 21, IsPluggedIn = true, CurrentThresholdPercentage = 80 }, settings, true);
        var lowAgain = evaluator.Evaluate(new BatterySnapshot { ChargePercentage = 20, IsPluggedIn = false, CurrentThresholdPercentage = 80 }, settings, true);
        Assert.Single(lowAgain);
        Assert.Equal(BatteryAlertKind.LowBattery, lowAgain[0].Kind);
    }

    [Fact]
    public void BatteryAlertEvaluator_FiresChargeReached_ForHardwareAndFallbackModes()
    {
        var evaluator = new BatteryAlertEvaluator();
        var settings = new AppSettings { NotifyChargeReached = true, NotifyPlugUnplug = false, NotifyLowBattery = false };

        // Hardware-controlled laptop reaches 80%
        var reached80 = evaluator.Evaluate(
            new BatterySnapshot { ChargePercentage = 80, IsPluggedIn = true, CurrentThresholdPercentage = 80 },
            settings,
            isHardwareControlled: true);
        Assert.Single(reached80);
        Assert.Equal(BatteryAlertKind.ChargeTargetReached, reached80[0].Kind);

        // Does not repeat at 80%
        Assert.Empty(evaluator.Evaluate(
            new BatterySnapshot { ChargePercentage = 80, IsPluggedIn = true, CurrentThresholdPercentage = 80 },
            settings,
            isHardwareControlled: true));

        // Reset cycle (e.g. user enabled Travel Mode 100%) and hit 100%
        evaluator.ResetHighAlertCycle();
        var reached100 = evaluator.Evaluate(
            new BatterySnapshot { ChargePercentage = 100, IsPluggedIn = true, CurrentThresholdPercentage = 100 },
            settings,
            isHardwareControlled: true);
        Assert.Single(reached100);
        Assert.Contains("100%", reached100[0].Title);
    }

    [Fact]
    public void AppSettingsService_PersistsAndClampsNewAlertPreferences()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"chargehold_alerts_{Guid.NewGuid():N}.json");
        try
        {
            var svc = new AppSettingsService(tempFile);
            svc.Save(new AppSettings
            {
                NotifyLowBattery = true,
                LowBatteryThreshold = 5, // Below minimum -> should clamp to 10
                NotifyChargeReached = false,
                NotifyPlugUnplug = true
            });

            var reloaded = svc.Load();
            Assert.True(reloaded.NotifyLowBattery);
            Assert.Equal(10, reloaded.LowBatteryThreshold);
            Assert.False(reloaded.NotifyChargeReached);
            Assert.True(reloaded.NotifyPlugUnplug);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
}
