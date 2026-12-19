using Microsoft.Win32;

namespace ChargeHold.Core.Services;

public static class AutoStartService
{
    private const string AppName = "ChargeHold";
    private const string LegacyAppName = "ChargeGate";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(AppName) != null;
        }
        catch
        {
            return false;
        }
    }

    public static bool SetAutoStart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            if (key == null) return false;

            // Remove any legacy startup entry from before the ChargeHold rename
            if (key.GetValue(LegacyAppName) != null)
            {
                key.DeleteValue(LegacyAppName, false);
            }

            if (enable)
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath))
                {
                    key.SetValue(AppName, $"\"{exePath}\"");
                    return true;
                }
            }
            else
            {
                if (key.GetValue(AppName) != null)
                {
                    key.DeleteValue(AppName, false);
                }
                return true;
            }
        }
        catch
        {
            return false;
        }

        return false;
    }
}
