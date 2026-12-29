using System.Diagnostics;
using System.Text.Json;
using ChargeHold.Core.Models;

namespace ChargeHold.Core.Services;

public class AppSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _settingsPath;
    private readonly object _lock = new();

    public AppSettingsService(string? customPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            _settingsPath = customPath;
        }
        else
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _settingsPath = Path.Combine(appData, "ChargeHold", "settings.json");
        }
    }

    public string SettingsPath => _settingsPath;

    public AppSettings Load()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(_settingsPath))
                {
                    string json = File.ReadAllText(_settingsPath);
                    var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                    if (loaded != null)
                    {
                        Sanitize(loaded);
                        return loaded;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppSettingsService] Load error: {ex.Message}");
            }

            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        lock (_lock)
        {
            try
            {
                Sanitize(settings);
                string? dir = Path.GetDirectoryName(_settingsPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string tempPath = _settingsPath + ".tmp";
                string json = JsonSerializer.Serialize(settings, JsonOptions);
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, _settingsPath, overwrite: true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppSettingsService] Save error: {ex.Message}");
            }
        }
    }

    private static void Sanitize(AppSettings settings)
    {
        settings.Theme = settings.Theme is "System" or "Dark" or "Light" ? settings.Theme : "System";
        settings.PreferredGraphMode = settings.PreferredGraphMode is "Watts" or "Percentage" ? settings.PreferredGraphMode : "Watts";
        settings.SavedThresholdPercentage = Math.Clamp(settings.SavedThresholdPercentage, 40, 100);
        settings.SavedStartThresholdPercentage = Math.Clamp(settings.SavedStartThresholdPercentage, 30, Math.Max(30, settings.SavedThresholdPercentage - 5));
        settings.TravelRestoreThreshold = Math.Clamp(settings.TravelRestoreThreshold, 40, 95);
        settings.BatteryTargetIndex = Math.Clamp(settings.BatteryTargetIndex, 0, 2);
        settings.LowBatteryThreshold = Math.Clamp(settings.LowBatteryThreshold, 10, 40);
    }
}
