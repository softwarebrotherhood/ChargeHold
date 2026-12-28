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
}
