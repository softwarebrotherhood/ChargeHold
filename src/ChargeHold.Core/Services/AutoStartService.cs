using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Win32;

namespace ChargeHold.Core.Services;

public static class AutoStartService
{
    private const string AppName = "ChargeHold";
    private const string LegacyAppName = "ChargeGate";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string MinimizedArgument = "--minimized";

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

    public static bool IsAutoStartMinimized()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            string? val = key?.GetValue(AppName)?.ToString();
            return !string.IsNullOrEmpty(val) && val.Contains(MinimizedArgument, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static bool SetAutoStart(bool enable, bool startMinimized = false)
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
                    string command = startMinimized
                        ? $"\"{exePath}\" {MinimizedArgument}"
                        : $"\"{exePath}\"";
                    key.SetValue(AppName, command);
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

    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool RestartAsAdministrator(string? arguments = null)
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath)) return false;

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = arguments ?? string.Empty,
                UseShellExecute = true,
                Verb = "runas"
            };

            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
