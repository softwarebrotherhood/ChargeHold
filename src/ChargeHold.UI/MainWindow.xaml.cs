using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using ChargeHold.Core.Services;
using Hardcodet.Wpf.TaskbarNotification;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace ChargeHold.UI;

public partial class MainWindow : FluentWindow
{
    private bool _isExplicitExit = false;
    private Icon? _currentTrayIcon;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public MainWindow()
    {
        ExtendsContentIntoTitleBar = true;
        WindowBackdropType = WindowBackdropType.None;
        InitializeComponent();

        try
        {
            var iconUri = new Uri("pack://application:,,,/Resources/app.ico", UriKind.RelativeOrAbsolute);
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(iconUri);
        }
        catch { }

        try
        {
            TrayIcon.Icon = SystemIcons.Application;
        }
        catch { }

        var vmInit = DataContext as ViewModels.MainViewModel;
        ApplyTheme(vmInit?.CurrentTheme ?? "System");

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        Loaded += OnWindowLoaded;
        StateChanged += OnWindowStateChanged;

        // First launch ALWAYS displays the window; subsequent launches respect --minimized / StartMinimized
        bool shouldStartMinimized = false;
        if (vmInit != null && !vmInit.WasFirstLaunch)
        {
            shouldStartMinimized = App.StartMinimizedFromArgs || vmInit.StartMinimized;
        }

        if (shouldStartMinimized)
        {
            ShowInTaskbar = false;
            WindowState = WindowState.Minimized;
            Visibility = Visibility.Hidden;
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            source.AddHook(WndProc);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Single-instance wakeup when user clicks app icon while ChargeHold is already running in tray
        if (msg == App.ShowExistingWindowMessage)
        {
            RestoreFromTray();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle)
        {
            Dispatcher.Invoke(() =>
            {
                if (DataContext is ViewModels.MainViewModel vm && vm.CurrentTheme == "System")
                {
                    ApplyTheme("System");
                }
            });
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.StatusChange)
        {
            Dispatcher.BeginInvoke(async () =>
            {
                if (DataContext is ViewModels.MainViewModel vm)
                {
                    await vm.HandlePowerModeChangedAsync();
                }
            });
        }
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.MainViewModel vm)
        {
            vm.PropertyChanged += (s, args) =>
            {
                if (args.PropertyName is nameof(vm.BatteryPercentage) or nameof(vm.IsPluggedIn) or nameof(vm.IsCharging) or nameof(vm.SelectedThreshold) or nameof(vm.LowBatteryThreshold))
                {
                    Dispatcher.Invoke(() => UpdateTrayIcon(vm.BatteryPercentage, vm.IsPluggedIn, vm.IsCharging, vm.SelectedThreshold, vm.LowBatteryThreshold));
                }
            };

            vm.TrayNotificationRequested += (title, message) =>
            {
                Dispatcher.Invoke(() =>
                {
                    try { TrayIcon.ShowBalloonTip(title, message, BalloonIcon.Info); } catch { }
                });
            };

            UpdateTrayIcon(vm.BatteryPercentage, vm.IsPluggedIn, vm.IsCharging, vm.SelectedThreshold, vm.LowBatteryThreshold);

            // Polite support prompt check only when the window is visibly shown (never while hidden in tray)
            if (Visibility == Visibility.Visible)
            {
                SchedulePoliteSupportCheck(vm);
            }
        }
    }

    private void SchedulePoliteSupportCheck(ViewModels.MainViewModel vm)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(2500);
            Dispatcher.Invoke(() =>
            {
                if (Visibility == Visibility.Visible && WindowState != WindowState.Minimized)
                {
                    vm.CheckAutoSupportPrompt();
                }
            });
        });
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        // When user clicks minimize button (_) and tray mode is enabled, tuck cleanly into the taskbar tray
        if (WindowState == WindowState.Minimized &&
            (DataContext as ViewModels.MainViewModel)?.MinimizeToTrayOnClose == true)
        {
            Hide();
            ShowInTaskbar = false;
        }
    }

    private void UpdateTrayIcon(int percentage, bool isPluggedIn, bool isCharging, int threshold, int lowThreshold = 20)
    {
        try
        {
            using var bitmap = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

                Color borderColor = (isPluggedIn && !isCharging)
                    ? Color.FromArgb(16, 185, 129) // Held (Emerald)
                    : isCharging
                        ? Color.FromArgb(56, 189, 248) // Charging (Sky Blue)
                        : percentage <= lowThreshold
                            ? Color.FromArgb(239, 68, 68) // Low (Red)
                            : Color.FromArgb(245, 158, 11); // Discharging (Amber)

                using var bgBrush = new SolidBrush(Color.FromArgb(235, 15, 23, 42));
                g.FillEllipse(bgBrush, 1, 1, 29, 29);

                using var pen = new Pen(borderColor, 3.0f);
                g.DrawEllipse(pen, 2.0f, 2.0f, 27.5f, 27.5f);

                string text = percentage > 0 ? (percentage >= 100 ? "FL" : percentage.ToString()) : "CH";
                using var font = new System.Drawing.Font("Segoe UI", 11.5f, System.Drawing.FontStyle.Bold);
                using var textBrush = new SolidBrush(Color.White);
                using var fmt = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center
                };
                g.DrawString(text, font, textBrush, new RectangleF(0, 1, 32, 31), fmt);
            }

            IntPtr hIcon = bitmap.GetHicon();
            try
            {
                using var tempIcon = System.Drawing.Icon.FromHandle(hIcon);
                var cloned = (System.Drawing.Icon)tempIcon.Clone();

                var previous = _currentTrayIcon;
                _currentTrayIcon = cloned;
                TrayIcon.Icon = cloned;
                previous?.Dispose();
            }
            finally
            {
                DestroyIcon(hIcon);
            }

            string stateWord = isCharging ? "Charging" : (isPluggedIn ? $"Held at {threshold}%" : "On Battery");
            TrayIcon.ToolTipText = $"ChargeHold: {percentage}% • {stateWord}";
        }
        catch { }
    }

    // Single left-click on tray icon immediately shows/restores ChargeHold!
    private void OnTrayLeftClick(object sender, RoutedEventArgs e) => RestoreFromTray();

    private void OnTrayDoubleClick(object sender, RoutedEventArgs e) => RestoreFromTray();

    private void OnTrayOpenClick(object sender, RoutedEventArgs e) => RestoreFromTray();

    private void OnTraySettingsClick(object sender, RoutedEventArgs e)
    {
        RestoreFromTray();
        if (DataContext is ViewModels.MainViewModel vm)
        {
            vm.SwitchTab("Settings");
        }
    }

    private async void OnTrayQuick80Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.MainViewModel vm)
        {
            await vm.SetThresholdAsync(80);
        }
    }

    private async void OnTrayQuick100Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.MainViewModel vm)
        {
            await vm.SetThresholdAsync(100);
        }
    }

    private async void OnTrayTravelModeClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.MainViewModel vm)
        {
            await vm.ToggleTravelModeAsync();
        }
    }

    private void OnTrayExitClick(object sender, RoutedEventArgs e)
    {
        _isExplicitExit = true;
        CleanupAndExit();
    }

    private void CleanupAndExit()
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        if (DataContext is ViewModels.MainViewModel vm)
        {
            vm.Dispose();
        }
        TrayIcon.Dispose();
        _currentTrayIcon?.Dispose();
        _currentTrayIcon = null;
        Application.Current.Shutdown();
    }

    public void ApplyTheme(string themeMode)
    {
        App.ApplyThemeByName(themeMode);
        TelemetryGraph?.InvalidateVisual();
    }

    private void RestoreFromTray()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = WindowState.Normal;
        // Brief Topmost toggle guarantees Windows brings the window to front above other apps
        Topmost = true;
        Activate();
        Topmost = false;

        if (DataContext is ViewModels.MainViewModel vm)
        {
            SchedulePoliteSupportCheck(vm);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        bool minimizeToTray = (DataContext as ViewModels.MainViewModel)?.MinimizeToTrayOnClose ?? true;

        if (!_isExplicitExit && minimizeToTray)
        {
            e.Cancel = true;
            Hide();
            ShowInTaskbar = false;
            if ((DataContext as ViewModels.MainViewModel)?.EnableNotifications ?? true)
            {
                try
                {
                    TrayIcon.ShowBalloonTip("ChargeHold", "Running quietly in the system tray. Click the tray icon anytime to reopen.", BalloonIcon.Info);
                }
                catch { }
            }
        }
        else
        {
            _isExplicitExit = true;
            CleanupAndExit();
            base.OnClosing(e);
        }
    }
}
