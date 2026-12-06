using System;
using System.IO;
using System.Text.Json;

namespace DynamicIsland;

public sealed class AppSettings
{
    // Функции
    public bool EnableMusic { get; set; } = true;
    public bool EnableNotifications { get; set; } = true;
    public bool EnableBattery { get; set; } = true;
    public bool EnableDevices { get; set; } = true;
    public bool EnableVolume { get; set; } = true;
    public bool EnableBrightness { get; set; } = true;
    public bool EnableMic { get; set; } = true;
    public bool EnableCamera { get; set; } = true;
    public bool EnableSnow { get; set; } = false;
    public bool EnableDownloads { get; set; } = true;
    public bool ShowMusicInIsland { get; set; } = true;
    public int MusicDismissCount { get; set; } = 0;
    public DateTime MusicDismissWindowStart { get; set; } = DateTime.MinValue;
    public DateTime MusicHiddenUntil { get; set; } = DateTime.MinValue;
    public string AccentMode { get; set; } = "Album"; // Album | Custom
    public string CustomAccentHex { get; set; } = "#64D2FF";
    public DateTime LastUpdateCheckUtc { get; set; } = DateTime.MinValue;

    // Положение и размер
    public int MonitorIndex { get; set; } = -1;          // -1 = основной
    public double OffsetX { get; set; } = 0;
    public double OffsetY { get; set; } = 8;
    public double CompactWidth { get; set; } = 170;
    public double CompactHeight { get; set; } = 34;
    public double ExpandedWidth { get; set; } = 420;

    // Внешний вид
    public bool LightTheme { get; set; } = false;
    public double BackgroundOpacity { get; set; } = 1.0;
    public double AnimationSpeed { get; set; } = 1.0;
    public string NotificationStyle { get; set; } = "Banner"; // Banner | Compact | Minimal
    public int NotificationSeconds { get; set; } = 5;

    // Поведение
    public bool RunAtStartup { get; set; } = false;
    public bool AutoCollapse { get; set; } = true;
    public bool HideInFullscreen { get; set; } = true;
    public bool HideWhenIdle { get; set; } = false;

    public static AppSettings Current { get; set; } = new();

    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland");
    static string FilePath => Path.Combine(Dir, "settings.json");

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                if (s != null) Current = s;
            }
        }
        catch (Exception ex) { Log.Write("settings load: " + ex.Message); }
        Current.Clamp();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { Log.Write("settings save: " + ex.Message); }
    }

    public void Clamp()
    {
        CompactWidth = Math.Clamp(CompactWidth, 110, 300);
        CompactHeight = Math.Clamp(CompactHeight, 26, 56);
        ExpandedWidth = Math.Clamp(ExpandedWidth, 340, 560);
        BackgroundOpacity = Math.Clamp(BackgroundOpacity, 0.4, 1);
        AnimationSpeed = Math.Clamp(AnimationSpeed, 0.4, 3);
        OffsetY = Math.Clamp(OffsetY, 0, 200);
        OffsetX = Math.Clamp(OffsetX, -1500, 1500);
        NotificationSeconds = Math.Clamp(NotificationSeconds, 2, 20);
        if (NotificationStyle is not ("Banner" or "Compact" or "Minimal")) NotificationStyle = "Banner";
        if (AccentMode is not ("Album" or "Custom")) AccentMode = "Album";
        if (string.IsNullOrWhiteSpace(CustomAccentHex) || CustomAccentHex.Length != 7 || CustomAccentHex[0] != '#') CustomAccentHex = "#64D2FF";
        MusicDismissCount = Math.Clamp(MusicDismissCount, 0, 3);
    }
}
