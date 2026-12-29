namespace ChargeHold.Core.Models;

public class AppSettings
{
    public string Theme { get; set; } = "System";
    public bool StartMinimized { get; set; } = false;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool EnableNotifications { get; set; } = true;
    public bool EnableAlertSound { get; set; } = true;
    public bool NotifyLowBattery { get; set; } = true;
    public int LowBatteryThreshold { get; set; } = 20;
    public bool NotifyChargeReached { get; set; } = true;
    public bool NotifyPlugUnplug { get; set; } = true;
    public int SavedThresholdPercentage { get; set; } = 80;
    public int SavedStartThresholdPercentage { get; set; } = 75;
    /// <summary>
    /// 0 = All / Both batteries, 1 = Battery 1 (Internal), 2 = Battery 2 (External)
    /// </summary>
    public int BatteryTargetIndex { get; set; } = 0;
    public bool IsTravelModeActive { get; set; } = false;
    public int TravelRestoreThreshold { get; set; } = 80;
    public string PreferredGraphMode { get; set; } = "Watts";

    // First-launch & polite community support prompt state
    public bool HasCompletedFirstLaunch { get; set; } = false;
    public int LaunchCount { get; set; } = 0;
    public bool SupportPromptDismissed { get; set; } = false;
    public DateTime? LastSupportPromptUtc { get; set; }

    public bool ShouldShowSupportPrompt(DateTime utcNow)
    {
        if (SupportPromptDismissed) return false;
        if (LaunchCount < 2) return false;
        if (LastSupportPromptUtc.HasValue && (utcNow - LastSupportPromptUtc.Value).TotalDays < 14)
        {
            return false;
        }
        return true;
    }
}
