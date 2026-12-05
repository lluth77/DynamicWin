using System;
using System.Management;
using System.Threading;
using System.Threading.Tasks;

namespace DynamicIsland;

/// <summary>Яркость встроенного дисплея через WMI (ноутбуки/моноблоки). На внешних мониторах WMI недоступен.</summary>
public sealed class BrightnessService : IDisposable
{
    ManagementEventWatcher? watcher;
    int pending = -1;
    int busy;

    public bool Supported { get; private set; }
    public event Action<int>? Changed;

    public void Start()
    {
        Task.Run(() =>
        {
            try
            {
                if (Get() == null) return;
                Supported = true;
                watcher = new ManagementEventWatcher(new ManagementScope(@"root\wmi"),
                    new WqlEventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
                watcher.EventArrived += (_, e) =>
                {
                    try { Changed?.Invoke(Convert.ToInt32(e.NewEvent["Brightness"])); } catch { }
                };
                watcher.Start();
            }
            catch (Exception ex) { Log.Write("brightness: " + ex.Message); }
        });
    }

    public int? Get()
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (ManagementBaseObject o in s.Get()) return Convert.ToInt32(o["CurrentBrightness"]);
        }
        catch { }
        return null;
    }

    /// <summary>Асинхронно, с «последнее значение побеждает», чтобы ползунок не тормозил.</summary>
    public void SetAsync(int percent)
    {
        if (!Supported) return;
        Interlocked.Exchange(ref pending, Math.Clamp(percent, 0, 100));
        if (Interlocked.Exchange(ref busy, 1) == 1) return;
        Task.Run(() =>
        {
            try
            {
                while (true)
                {
                    int v = Interlocked.Exchange(ref pending, -1);
                    if (v < 0) break;
                    SetNow(v);
                }
            }
            finally { Interlocked.Exchange(ref busy, 0); }
        });
    }

    static void SetNow(int v)
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods");
            foreach (ManagementObject o in s.Get())
                o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)v });
        }
        catch (Exception ex) { Log.Write("set brightness: " + ex.Message); }
    }

    public void Dispose() { try { watcher?.Stop(); watcher?.Dispose(); } catch { } }
}
