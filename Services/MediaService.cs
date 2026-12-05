using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace DynamicIsland;

public sealed class MediaInfo
{
    public bool HasSession;
    public string Title = "", Artist = "", Source = "";
    public bool IsPlaying;
    public BitmapSource? Cover;
}

/// <summary>Реальные данные плеера из Windows (SMTC): Spotify, Яндекс Музыка, браузеры, Media Player и т.д.</summary>
public sealed class MediaService
{
    GlobalSystemMediaTransportControlsSessionManager? mgr;
    GlobalSystemMediaTransportControlsSession? session;
    readonly object gate = new();
    bool refreshing, again;

    TimeSpan basePos, duration, startTime;
    DateTimeOffset lastUpdated = DateTimeOffset.Now;
    bool playing;
    double rate = 1.0;
    string coverKey = "";
    BitmapSource? cover;

    public event Action<MediaInfo>? Changed;

    public async Task StartAsync()
    {
        mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        mgr.CurrentSessionChanged += (_, _) => Attach();
        mgr.SessionsChanged += (_, _) => Attach();
        Attach();
    }

    void Attach()
    {
        lock (gate)
        {
            if (session != null)
            {
                session.MediaPropertiesChanged -= OnProps;
                session.PlaybackInfoChanged -= OnPlayback;
                session.TimelinePropertiesChanged -= OnTimeline;
            }
            session = mgr?.GetCurrentSession();
            if (session != null)
            {
                session.MediaPropertiesChanged += OnProps;
                session.PlaybackInfoChanged += OnPlayback;
                session.TimelinePropertiesChanged += OnTimeline;
            }
        }
        _ = RefreshAsync();
    }

    void OnProps(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs a) => _ = RefreshAsync();
    void OnPlayback(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs a) => _ = RefreshAsync();
    void OnTimeline(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs a) => ReadTimeline(s);

    async Task RefreshAsync()
    {
        lock (gate)
        {
            if (refreshing) { again = true; return; }
            refreshing = true;
        }
        while (true)
        {
            lock (gate) again = false;
            try { await DoRefresh(); } catch (Exception ex) { Log.Write("media: " + ex.Message); }
            lock (gate)
            {
                if (!again) { refreshing = false; return; }
            }
        }
    }

    async Task DoRefresh()
    {
        GlobalSystemMediaTransportControlsSession? s;
        lock (gate) s = session;
        var info = new MediaInfo();
        if (s == null) { Changed?.Invoke(info); return; }

        var pb = s.GetPlaybackInfo();
        var status = pb.PlaybackStatus;
        playing = status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        rate = pb.PlaybackRate ?? 1.0;

        var props = await s.TryGetMediaPropertiesAsync();
        string title = props.Title ?? "";
        string artist = props.Artist ?? "";
        if (string.IsNullOrWhiteSpace(artist)) artist = props.AlbumArtist ?? "";

        string key = title + "|" + artist + "|" + props.AlbumTitle;
        if (key != coverKey) { coverKey = key; cover = null; }
        if (cover == null) cover = await LoadCover(props);

        ReadTimeline(s);

        info.Title = title;
        info.Artist = artist;
        info.Cover = cover;
        info.IsPlaying = playing;
        info.Source = FriendlySource(s.SourceAppUserModelId);
        info.HasSession = !string.IsNullOrWhiteSpace(title) &&
            (status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ||
             status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused);
        Changed?.Invoke(info);
    }

    void ReadTimeline(GlobalSystemMediaTransportControlsSession s)
    {
        try
        {
            var tl = s.GetTimelineProperties();
            startTime = tl.StartTime;
            duration = tl.EndTime - tl.StartTime;
            if (duration < TimeSpan.Zero) duration = TimeSpan.Zero;
            basePos = tl.Position - tl.StartTime;
            lastUpdated = tl.LastUpdatedTime;
        }
        catch { }
    }

    public (TimeSpan pos, TimeSpan dur) GetTimeline()
    {
        var pos = basePos;
        if (playing) pos += TimeSpan.FromSeconds((DateTimeOffset.Now - lastUpdated).TotalSeconds * rate);
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        if (duration > TimeSpan.Zero && pos > duration) pos = duration;
        return (pos, duration);
    }

    static async Task<BitmapSource?> LoadCover(GlobalSystemMediaTransportControlsSessionMediaProperties p)
    {
        try
        {
            var reference = p.Thumbnail;
            if (reference == null) return null;
            using IRandomAccessStreamWithContentType rs = await reference.OpenReadAsync();
            using var ms = new MemoryStream();
            using (var st = rs.AsStreamForRead()) await st.CopyToAsync(ms);
            if (ms.Length == 0) return null;
            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 128;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    static string FriendlySource(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "";
        var part = id.Split('!').Last();
        if (part.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) part = part[..^4];
        else if (part.Contains('.')) part = part.Split('.').Last();
        return part.ToLowerInvariant() switch
        {
            "zunemusic" or "zunevideo" => "Media Player",
            "msedge" => "Edge",
            "chrome" => "Chrome",
            "firefox" => "Firefox",
            "yandexmusic" or "yandex music" => "Яндекс Музыка",
            _ => part
        };
    }

    // ---- управление ----
    public async Task TogglePlayPauseAsync() { var s = session; if (s != null) { try { await s.TryTogglePlayPauseAsync(); } catch { } } }
    public async Task NextAsync() { var s = session; if (s != null) { try { await s.TrySkipNextAsync(); } catch { } } }
    public async Task PreviousAsync() { var s = session; if (s != null) { try { await s.TrySkipPreviousAsync(); } catch { } } }
    public async Task SeekAsync(TimeSpan pos)
    {
        var s = session;
        if (s == null) return;
        try
        {
            await s.TryChangePlaybackPositionAsync((startTime + pos).Ticks);
            basePos = pos; lastUpdated = DateTimeOffset.Now;
        }
        catch { }
    }
}
