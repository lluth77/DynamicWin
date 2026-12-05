using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace DynamicIsland;

public partial class App : Application
{
    public static MediaService Media = null!;
    public static AudioService Audio = null!;
    public static BrightnessService Bright = null!;
    public static BatteryService Battery = null!;
    public static DeviceService Devices = null!;
    public static NotificationService Toasts = null!;
    public static DownloadService Downloads = null!;
    public static IslandWindow? Island;

    static SettingsWindow? settings;
    Mutex? mutex;
    Tray? tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        mutex = new Mutex(true, @"Local\DynamicIsland.Win11.Single", out bool first);
        if (!first) { Shutdown(); return; }

        DispatcherUnhandledException += (_, a) => { Log.Write(a.Exception.ToString()); a.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Write(a.ExceptionObject?.ToString() ?? "unhandled");
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Write(a.Exception.ToString()); a.SetObserved(); };

        AppSettings.Load();
        AppSettings.Current.RunAtStartup = StartupService.IsEnabled();
        Theme.Apply(AppSettings.Current);

        Media = new MediaService();
        Audio = new AudioService();
        Bright = new BrightnessService();
        Battery = new BatteryService();
        Devices = new DeviceService();
        Toasts = new NotificationService();
        Downloads = new DownloadService();

        Island = new IslandWindow();
        Island.Show();
        Island.Start();

        tray = new Tray(ShowSettings, () => Island?.ToggleUserHidden(), () => Island?.PostTest(), ExitApp);
    }

    public static void ShowSettings()
    {
        if (settings != null) { settings.Activate(); return; }
        settings = new SettingsWindow();
        settings.Closed += (_, _) => settings = null;
        settings.Show();
        settings.Activate();
    }

    void ExitApp()
    {
        tray?.Dispose(); tray = null;
        Island?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { tray?.Dispose(); } catch { }
        try { Audio?.Dispose(); Bright?.Dispose(); Battery?.Dispose(); Devices?.Dispose(); Toasts?.Dispose(); Downloads?.Dispose(); } catch { }
        try { mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
