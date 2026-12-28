using System.Runtime.InteropServices;
using System.Windows;
using ChargeHold.Core.Services;
using Wpf.Ui.Appearance;

namespace ChargeHold.UI;

public partial class App : Application
{
    private const string MutexName = @"Local\ChargeHold_SingleInstance_Mutex_v1";
    private Mutex? _singleInstanceMutex;

    public static bool StartMinimizedFromArgs { get; private set; }
    public static readonly uint ShowExistingWindowMessage = RegisterWindowMessage("ChargeHold_ShowExistingWindow_Msg");

    private static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public App()
    {
        DispatcherUnhandledException += (s, e) =>
        {
            string details = e.Exception.Message;
            if (e.Exception.InnerException != null)
            {
                details += $"\n\nInner: {e.Exception.InnerException.Message}";
            }
            MessageBox.Show(
                $"ChargeHold Error: {details}\n\nStack:\n{e.Exception.StackTrace}",
                "ChargeHold Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            e.Handled = true;
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        StartMinimizedFromArgs = e.Args.Any(a =>
            a.Equals(AutoStartService.MinimizedArgument, StringComparison.OrdinalIgnoreCase) ||
            a.Equals("/minimized", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("-m", StringComparison.OrdinalIgnoreCase));

        // Single-instance guard: if ChargeHold is already running in tray, restore it and exit
        _singleInstanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            if (!StartMinimizedFromArgs)
            {
                PostMessage(HWND_BROADCAST, ShowExistingWindowMessage, IntPtr.Zero, IntPtr.Zero);
            }
            Shutdown();
            return;
        }

        base.OnStartup(e);

        try
        {
            var settings = new AppSettingsService().Load();
            ApplyThemeByName(settings.Theme);
        }
        catch
        {
            try { ApplicationThemeManager.ApplySystemTheme(); } catch { }
        }
    }

    public static void ApplyThemeByName(string themeMode)
    {
        try
        {
            switch (themeMode)
            {
                case "Light":
                    ApplicationThemeManager.Apply(ApplicationTheme.Light);
                    break;
                case "Dark":
                    ApplicationThemeManager.Apply(ApplicationTheme.Dark);
                    break;
                default:
                    ApplicationThemeManager.ApplySystemTheme();
                    break;
            }
        }
        catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
        }
        catch { }

        base.OnExit(e);
    }
}
