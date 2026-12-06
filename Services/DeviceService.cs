using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace DynamicIsland;

/// <summary>Подключение/отключение Bluetooth-устройств, USB, флешек и камер (события DeviceWatcher).</summary>
public sealed class DeviceService : IDisposable
{
    readonly List<DeviceWatcher> watchers = new();
    readonly Dictionary<string, DateTime> recent = new();
    static readonly Regex Generic = new(@"composite|hub|input device|root|generic|составное|концентратор|HID", RegexOptions.IgnoreCase);

    /// <summary>name, connected, glyph</summary>
    public event Action<string, bool, string>? Changed;

    public void Start()
    {
        Add(() => DeviceInformation.CreateWatcher(
            BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)), "\uE702", false, "Bluetooth");
        Add(() => DeviceInformation.CreateWatcher(DeviceClass.PortableStorageDevice), "\uE88E", false, "Накопитель");
        Add(() => DeviceInformation.CreateWatcher(DeviceClass.VideoCapture), "\uE714", false, "Камера");
        // USB HID-ресиверы, включая часть беспроводных устройств 2,4 ГГц.
        Add(() => DeviceInformation.CreateWatcher("System.Devices.InterfaceClassGuid:=\"{4D1E55B2-F16F-11CF-88CB-001111000030}\""), "\uE88E", true, "USB-ресивер");
        Add(() => DeviceInformation.CreateWatcher(
            "System.Devices.InterfaceClassGuid:=\"{A5DCBF10-6530-11D2-901F-00C04FB951ED}\" AND System.Devices.InterfaceEnabled:=System.StructuredQueryType.Boolean#True"),
            "\uE88E", true, "USB");
    }

    void Add(Func<DeviceWatcher> make, string glyph, bool usb, string type)
    {
        try
        {
            var w = make();
            bool ready = false;
            var names = new Dictionary<string, string>();
            w.Added += (_, i) =>
            {
                string n = Clean(i.Name, usb);
                lock (names) names[i.Id] = n;
                if (ready) Fire(type + ": " + n, true, glyph);
            };
            w.Removed += (_, u) =>
            {
                string? n;
                lock (names) { names.TryGetValue(u.Id, out n); names.Remove(u.Id); }
                if (ready && n != null) Fire(type + ": " + n, false, glyph);
            };
            w.Updated += (_, _) => { };
            w.EnumerationCompleted += (_, _) => ready = true;
            w.Start();
            watchers.Add(w);
        }
        catch (Exception ex) { Log.Write("device watcher: " + ex.Message); }
    }

    static string Clean(string? name, bool usb)
    {
        if (string.IsNullOrWhiteSpace(name)) return usb ? "USB-устройство" : "Устройство";
        if (usb && Generic.IsMatch(name)) return "USB-устройство";
        return name.Trim();
    }

    void Fire(string name, bool connected, string glyph)
    {
        lock (recent)
        {
            string key = name + connected;
            if (recent.TryGetValue(key, out var t) && (DateTime.Now - t).TotalSeconds < 4) return;
            recent[key] = DateTime.Now;
        }
        Changed?.Invoke(name, connected, glyph);
    }

    public void Dispose()
    {
        foreach (var w in watchers)
        {
            try { if (w.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) w.Stop(); } catch { }
        }
    }
}
