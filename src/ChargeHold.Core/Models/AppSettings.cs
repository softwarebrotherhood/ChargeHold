namespace ChargeHold.Core.Models;

public class AppSettings
{
    public string Theme { get; set; } = "System";
    public bool StartMinimized { get; set; } = false;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool EnableNotifications { get; set; } = true;
    public bool EnableAlertSound { get; set; } = true;
    public int SavedThresholdPercentage { get; set; } = 80;
    public int SavedStartThresholdPercentage { get; set; } = 75;
    /// <summary>
    /// 0 = All / Both batteries, 1 = Battery 1 (Internal), 2 = Battery 2 (External)
    /// </summary>
    public int BatteryTargetIndex { get; set; } = 0;
    public bool IsTravelModeActive { get; set; } = false;
    public int TravelRestoreThreshold { get; set; } = 80;
    public string PreferredGraphMode { get; set; } = "Watts";
}
