using System;
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;

namespace DynamicIsland;

public readonly record struct BatteryEvent(int Percent, bool Plugged, string Reason);

public sealed class BatteryService : IDisposable
{
    readonly Dispatcher disp = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(4) };
    bool plugged, lowShown, fullShown, first = true;

    public event Action<BatteryEvent>? Event;

    public static bool HasBattery =>
        !WF.SystemInformation.PowerStatus.BatteryChargeStatus.HasFlag(WF.BatteryChargeStatus.NoSystemBattery);

    public void Start()
    {
        if (!HasBattery) return;
        timer.Tick += (_, _) => Check();
        timer.Start();
        SystemEvents.PowerModeChanged += OnPower;
        Check();
    }

    void OnPower(object? s, PowerModeChangedEventArgs e) => disp.InvokeAsync(Check);

    void Check()
    {
        try
        {
            var ps = WF.SystemInformation.PowerStatus;
            bool pl = ps.PowerLineStatus == WF.PowerLineStatus.Online;
            float lp = ps.BatteryLifePercent;
            if (lp < 0 || lp > 1) return;
            int pct = (int)Math.Round(lp * 100);

            if (first)
            {
                first = false; plugged = pl;
                lowShown = pct <= 20 && !pl;
                fullShown = pct >= 100 && pl;
                return;
            }
            if (plugged != pl)
            {
                plugged = pl;
                if (pl) lowShown = false;
                Event?.Invoke(new BatteryEvent(pct, pl, pl ? "plugged" : "unplugged"));
            }
            if (!pl && pct <= 20 && !lowShown) { lowShown = true; Event?.Invoke(new BatteryEvent(pct, false, "low")); }
            if (pct > 25) lowShown = false;
            if (pl && pct >= 100 && !fullShown) { fullShown = true; Event?.Invoke(new BatteryEvent(pct, true, "full")); }
            if (pct < 95) fullShown = false;
        }
        catch (Exception ex) { Log.Write("battery: " + ex.Message); }
    }

    public void Dispose()
    {
        timer.Stop();
        try { SystemEvents.PowerModeChanged -= OnPower; } catch { }
    }
}
