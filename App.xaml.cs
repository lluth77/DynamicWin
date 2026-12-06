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
        AddonManager.Instance.Start();
        _ = Task.Run(async () => { await Task.Delay(TimeSpan.FromSeconds(8)); await UpdateService.CheckAsync(false); });

        tray = new Tray(ShowSettings, () => Island?.ToggleUserHidden(), () => Island?.PostTest(), ExitApp);
    }

    /// <summary>Настройки открываются внутри островка (трей, двойной клик, шестерёнка).</summary>
    public static void ShowSettings() => Island?.OpenSettings();

    public void ExitApp()
    {
        tray?.Dispose(); tray = null;
        Island?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { AddonManager.Instance.Stop(); } catch { }
        try { tray?.Dispose(); } catch { }
        try { Audio?.Dispose(); Bright?.Dispose(); Battery?.Dispose(); Devices?.Dispose(); Toasts?.Dispose(); Downloads?.Dispose(); } catch { }
        try { mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
