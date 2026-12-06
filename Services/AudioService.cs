using System;
using System.Threading.Tasks;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace DynamicIsland;

/// <summary>Громкость, состояние микрофона, уровень звука (для анимации волны) через Core Audio.</summary>
public sealed class AudioService : IMMNotificationClient, IDisposable
{
    readonly MMDeviceEnumerator en = new();
    MMDevice? render, capture;
    float lastVol = -1;
    bool lastMute, lastMicMute;

    public event Action<float, bool>? VolumeChanged;
    public event Action<bool>? MicMuteChanged;

    public void Start()
    {
        try { en.RegisterEndpointNotificationCallback(this); } catch { }
        BindRender();
        BindCapture();
    }

    void BindRender()
    {
        try
        {
            if (render != null)
            {
                try { render.AudioEndpointVolume.OnVolumeNotification -= OnRender; } catch { }
                render.Dispose(); render = null;
            }
            render = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            lastVol = render.AudioEndpointVolume.MasterVolumeLevelScalar;
            lastMute = render.AudioEndpointVolume.Mute;
            render.AudioEndpointVolume.OnVolumeNotification += OnRender;
        }
        catch (Exception ex) { Log.Write("render bind: " + ex.Message); render = null; }
    }

    void BindCapture()
    {
        try
        {
            if (capture != null)
            {
                try { capture.AudioEndpointVolume.OnVolumeNotification -= OnCapture; } catch { }
                capture.Dispose(); capture = null;
            }
            capture = en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
            lastMicMute = capture.AudioEndpointVolume.Mute;
            capture.AudioEndpointVolume.OnVolumeNotification += OnCapture;
        }
        catch (Exception ex) { Log.Write("capture bind: " + ex.Message); capture = null; }
    }

    void OnRender(AudioVolumeNotificationData d)
    {
        if (Math.Abs(d.MasterVolume - lastVol) < 0.001f && d.Muted == lastMute) return;
        lastVol = d.MasterVolume; lastMute = d.Muted;
        VolumeChanged?.Invoke(d.MasterVolume, d.Muted);
    }

    void OnCapture(AudioVolumeNotificationData d)
    {
        if (d.Muted == lastMicMute) return;
        lastMicMute = d.Muted;
        MicMuteChanged?.Invoke(d.Muted);
    }

    public float GetVolume() { try { return render?.AudioEndpointVolume.MasterVolumeLevelScalar ?? 0f; } catch { return 0f; } }

    public void SetVolume(float v)
    {
        try
        {
            if (render == null) return;
            v = Math.Clamp(v, 0f, 1f);
            if (v > 0 && render.AudioEndpointVolume.Mute) render.AudioEndpointVolume.Mute = false;
            render.AudioEndpointVolume.MasterVolumeLevelScalar = v;
        }
        catch { }
    }

    public void ToggleMic()
    {
        try { if (capture != null) capture.AudioEndpointVolume.Mute = !capture.AudioEndpointVolume.Mute; } catch { }
    }

    public bool IsMicMuted() { try { return capture?.AudioEndpointVolume.Mute ?? false; } catch { return false; } }

    /// <summary>Мгновенный пиковый уровень выходного звука 0..1.</summary>
    public float GetPeak() { try { return render?.AudioMeterInformation.MasterPeakValue ?? 0f; } catch { return 0f; } }

    /// <summary>Использование микрофона и камеры по данным Windows Privacy / CapabilityAccessManager.</summary>
    public static (bool inUse, string app) MicInUse() => CapabilityInUse("microphone");
    public static (bool inUse, string app) CameraInUse() => CapabilityInUse("webcam");

    static (bool inUse, string app) CapabilityInUse(string capability)
    {
        string path = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\" + capability;
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(path);
            if (root == null) return (false, "");
            foreach (var name in root.GetSubKeyNames())
            {
                if (name == "NonPackaged")
                {
                    using var np = root.OpenSubKey(name);
                    if (np == null) continue;
                    foreach (var sub in np.GetSubKeyNames())
                    {
                        using var k = np.OpenSubKey(sub);
                        if (Active(k)) return (true, Pretty(sub));
                    }
                }
                else
                {
                    using var k = root.OpenSubKey(name);
                    if (Active(k)) return (true, Pretty(name));
                }
            }
        }
        catch { }
        return (false, "");
    }

    static bool Active(RegistryKey? k)
    {
        if (k == null) return false;
        var start = k.GetValue("LastUsedTimeStart") as long?;
        var stop = k.GetValue("LastUsedTimeStop") as long?;
        return start.HasValue && start.Value > 0 && stop.HasValue && stop.Value == 0;
    }

    static string Pretty(string key)
    {
        var s = key.Replace('#', '\\');
        s = s.Split('\\')[^1];
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        if (s.Contains('_')) s = s.Split('_')[0];
        if (s.Contains('.')) s = s.Split('.')[^1];
        return s;
    }

    // IMMNotificationClient — смена устройства по умолчанию
    public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
    public void OnDeviceAdded(string pwstrDeviceId) { }
    public void OnDeviceRemoved(string deviceId) { }
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (role != Role.Multimedia) return;
        Task.Run(() => { if (flow == DataFlow.Render) BindRender(); else if (flow == DataFlow.Capture) BindCapture(); });
    }

    public void Dispose()
    {
        try { en.UnregisterEndpointNotificationCallback(this); } catch { }
        try { render?.Dispose(); capture?.Dispose(); en.Dispose(); } catch { }
    }
}
