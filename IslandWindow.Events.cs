using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DynamicIsland;

public partial class IslandWindow
{
    MediaInfo? media;
    public MediaInfo? CurrentMedia => media;
    public void RefreshMedia(MediaInfo info) => OnMedia(info);
    string lastTrack = "";
    System.Windows.Media.ImageSource? lastCover;
    bool musicDismissed, firstMedia = true, micShown, cameraShown;
    bool previousPlaying;
    readonly DispatcherTimer micTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    static SolidColorBrush MakeBrush(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b)); br.Freeze(); return br;
    }
    static readonly SolidColorBrush Red = MakeBrush(0xFF, 0x45, 0x3A);
    static readonly SolidColorBrush Green = MakeBrush(0x30, 0xD1, 0x58);
    static readonly SolidColorBrush Orange = MakeBrush(0xFF, 0x9F, 0x0A);

    /// <summary>Подписка на все системные источники и их запуск.</summary>
    public void Start()
    {
        var d = Dispatcher;
        App.Media.Changed += m => d.InvokeAsync(() => OnMedia(m));
        App.Audio.VolumeChanged += (v, mu) => d.InvokeAsync(() => OnVolume(v, mu));
        App.Audio.MicMuteChanged += m => d.InvokeAsync(() => OnMicMute(m));
        App.Bright.Changed += b => d.InvokeAsync(() => OnBrightness(b));
        App.Battery.Event += e => OnBattery(e);
        App.Devices.Changed += (n, c, g) => d.InvokeAsync(() => OnDevice(n, c, g));
        App.Toasts.Received += t => d.InvokeAsync(() => OnToast(t));
        App.Downloads.Changed += info => d.InvokeAsync(() => OnDownload(info));
        App.Downloads.SnapshotChanged += list => d.InvokeAsync(() => activityWindow?.SetDownloads(list));

        App.Audio.Start();
        App.Bright.Start();
        App.Battery.Start();
        App.Devices.Start();
        App.Toasts.Start();
        App.Downloads.Start();
        Task.Run(async () =>
        {
            try { await App.Media.StartAsync(); }
            catch (Exception ex) { Log.Write("media start: " + ex.Message); }
        });

        micTimer.Tick += (_, _) => MicTick();
        micTimer.Start();
    }


    void OnDownload(DownloadInfo? info)
    {
        if (info?.Completed == true && S.EnableDownloads)
        {
            currentDownload = null;
            DownloadBubble.Visibility = Visibility.Collapsed;
            downloadSpinTimer.Stop();
            Post(new Card { Key = "download-complete:" + Guid.NewGuid(), Kind = CardKind.Notification,
                Title = "Загрузка завершена", Subtitle = info.FileName, AppName = info.App,
                Image = !string.IsNullOrWhiteSpace(info.AppPath) ? LoadIcon(info.AppPath) : null,
                Glyph = FileGlyph(info.FileName), GlyphIsText = true,
                AvatarColor = Palette.Avatar(info.App), Seconds = 4.5 });
            return;
        }

        currentDownload = S.EnableDownloads ? info : null;
        DownloadBubble.Visibility = currentDownload == null ? Visibility.Collapsed : Visibility.Visible;
        if (currentDownload == null)
        {
            downloadSpinTimer.Stop();
            RemoveCard("download");
            return;
        }

        DownloadGlyph.Text = FileGlyph(currentDownload.FileName);
        if (!downloadSpinTimer.IsEnabled) downloadSpinTimer.Start();
    }

    static string FileGlyph(string fileName)
    {
        string ext = System.IO.Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "ZIP",
            ".exe" or ".msi" or ".msix" or ".appx" => "EXE",
            ".pdf" => "PDF",
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg" => "IMG",
            ".mp4" or ".mkv" or ".avi" or ".mov" => "VID",
            ".mp3" or ".wav" or ".flac" or ".m4a" => "♪",
            ".doc" or ".docx" or ".txt" or ".rtf" => "DOC",
            ".xls" or ".xlsx" or ".csv" => "XLS",
            ".ppt" or ".pptx" => "PPT",
            _ => "↓"
        };
    }

    void DownloadBubble_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        var info = currentDownload;
        if (info == null)
        {
            int updateIndex = cards.FindIndex(x => x.Key == "update-progress");
            if (updateIndex >= 0) { active = updateIndex; expanded = false; Render(); }
            return;
        }
        System.Windows.Media.ImageSource? img = null;
        if (!string.IsNullOrWhiteSpace(info.AppPath)) img = LoadIcon(info.AppPath);
        Post(new Card
        {
            Key = "download", Kind = CardKind.Download,
            Title = info.FileName, Subtitle = "Загружается из " + info.App,
            AppName = info.App,
            RightText = info.Bytes >= 1024 * 1024 ? $"{info.Bytes / 1024d / 1024d:0.0} МБ" : $"{Math.Max(1, info.Bytes / 1024)} КБ",
            Image = img, Glyph = FileGlyph(info.FileName), GlyphIsText = true,
            AvatarColor = Palette.Avatar(info.App), Seconds = 0
        });
    }

    public void ShowUpdateStatus(string title, string subtitle, string rightText = "", double progress = -1)
    {
        bool failed = title.StartsWith("Ошибка", StringComparison.OrdinalIgnoreCase);
        if (failed)
        {
            DownloadBubble.Visibility = Visibility.Collapsed;
            downloadSpinTimer.Stop();
        }
        else
        {
            DownloadBubble.Visibility = Visibility.Visible;
            DownloadGlyph.Text = "↓";
            if (progress >= 0)
            {
                downloadSpinTimer.Stop();
                DownloadRingRotation.Angle = 0;
                double ratio = Math.Clamp(progress, 0, 1);
                const double circumferenceUnits = 46.5;
                DownloadRing.StrokeDashArray = new DoubleCollection
                {
                    Math.Max(0.001, circumferenceUnits * ratio),
                    Math.Max(0.001, circumferenceUnits * (1 - ratio))
                };
            }
            else
            {
                DownloadRing.StrokeDashArray = new DoubleCollection { 8, 38.5 };
                if (!downloadSpinTimer.IsEnabled) downloadSpinTimer.Start();
            }
        }

        var card = new Card { Key = "update-progress", Kind = CardKind.Notification,
            Title = title, Subtitle = subtitle, AppName = "DynamicWin",
            RightText = rightText, Glyph = "↓", GlyphIsText = true,
            AvatarColor = Palette.Default, Seconds = 0 };

        // Обновляем карточку напрямую. Повторный Render/Pulse на каждом чанке ZIP
        // перезапускал анимации и вызывал дрожание всего островка.
        int index = cards.FindIndex(x => x.Key == "update-progress");
        if (index < 0)
        {
            cards.Insert(0, card);
            active = 0;
            expanded = false;
            Render();
        }
        else
        {
            cards[index] = card;
            if (index == active && ReferenceEquals(curView, VInfo))
            {
                InfoTitle.Text = title;
                InfoBody.Text = subtitle;
                InfoRight.Text = rightText;
                InfoGlyph.Text = "↓";
                InfoImg.Visibility = Visibility.Collapsed;
            }
        }
    }

    // ───────── музыка ─────────

    void OnMedia(MediaInfo m)
    {
        media = m;
        bool wasFirst = firstMedia;
        firstMedia = false;

        if (!S.EnableMusic || !S.ShowMusicInIsland || DateTime.Now < S.MusicHiddenUntil || !m.HasSession)
        {
            lastTrack = ""; musicDismissed = false; lastMediaSig = "";
            RemoveCard("music");
            return;
        }

        string track = m.Title + "|" + m.Artist;
        bool changed = track != lastTrack;
        bool playStateChanged = m.IsPlaying != previousPlaying;
        previousPlaying = m.IsPlaying;
        if (changed || (playStateChanged && m.IsPlaying)) { lastTrack = track; musicDismissed = false; }
        if (S.AccentMode == "Custom") ApplyAccent(ParseAccent(S.CustomAccentHex));
        else if (m.Cover != null && !ReferenceEquals(m.Cover, lastCover))
        {
            lastCover = m.Cover;
            ApplyAccent(Palette.Dominant(m.Cover));
        }
        else if (S.AccentMode != "Custom" && m.Cover == null && changed)
        {
            lastCover = null;
            ApplyAccent(Palette.Default);
        }

        if (musicDismissed) return;

        // Windows присылает события чаще, чем что-то реально меняется (позиция, громкость, shuffle…).
        // Перерисовываем остров только когда изменился трек, статус воспроизведения или обложка.
        string sig = track + "|" + m.IsPlaying + "|" + m.Source + "|"
                     + (m.Cover == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(m.Cover));
        if (sig == lastMediaSig && cards.Exists(x => x.Key == "music")) return;
        lastMediaSig = sig;

        Post(new Card
        {
            Key = "music", Kind = CardKind.Music,
            Title = m.Title, Subtitle = m.Artist, AppName = m.Source, Image = m.Cover
        });

        // при смене трека островок ненадолго раскрывается
        if (changed && m.IsPlaying && !wasFirst && Active?.Kind == CardKind.Music)
        {
            expanded = true;
            Render();
            StartCollapse(1.2);
        }
    }

    static Color ParseAccent(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex)!; }
        catch { return Palette.Default; }
    }

    void ShowMusicMutePrompt()
    {
        Post(new Card { Key = "music-mute-prompt", Kind = CardKind.Notification,
            Title = "Скрыть музыку на время?", Subtitle = "Выберите, когда вернуть её в островок.",
            AppName = "Dynamic Island", Glyph = "♫", GlyphIsText = true,
            AvatarColor = Palette.Default, Seconds = 0 });
    }

    void ApplyAccent(Color c)
    {
        var b = new SolidColorBrush(c); b.Freeze();
        Application.Current.Resources["Accent"] = b;
        var contrast = new SolidColorBrush(Theme.ContrastText(c)); contrast.Freeze();
        Application.Current.Resources["AccentText"] = contrast;
        GlowStop.Color = Color.FromArgb(0x66, c.R, c.G, c.B);
        GlowStop2.Color = Color.FromArgb(0, c.R, c.G, c.B);
    }

    // ───────── система ─────────

    void OnVolume(float v, bool muted)
    {
        if (!S.EnableVolume) return;
        string g = muted ? "\uE74F" : v < 0.01f ? "\uE992" : v < 0.34f ? "\uE993" : v < 0.67f ? "\uE994" : "\uE995";
        Post(new Card { Key = "volume", Kind = CardKind.Volume, Value = muted ? 0 : v, Glyph = g, Seconds = 2.2 });
    }

    void OnBrightness(int b)
    {
        if (!S.EnableBrightness) return;
        Post(new Card { Key = "brightness", Kind = CardKind.Brightness, Value = b / 100.0, Glyph = "\uE706", Seconds = 2.2 });
    }

    void OnMicMute(bool muted)
    {
        if (!S.EnableMic) return;
        Post(new Card
        {
            Key = "micmute", Kind = CardKind.Mic,
            Title = muted ? "Микрофон выключен" : "Микрофон включён",
            Subtitle = "Нажмите, чтобы переключить",
            Glyph = muted ? "\uF781" : "\uE720",
            Tint = muted ? Red : Green, Seconds = 3
        });
    }

    void MicTick()
    {
        if (S.MusicHiddenUntil != DateTime.MinValue && DateTime.Now >= S.MusicHiddenUntil)
        {
            S.MusicHiddenUntil = DateTime.MinValue; S.Save();
            if (media != null && media.HasSession) OnMedia(media);
        }
        var (micInUse, micApp) = S.EnableMic ? AudioService.MicInUse() : (false, "");
        var (cameraInUse, cameraApp) = S.EnableCamera ? AudioService.CameraInUse() : (false, "");
        bool micChanged = micInUse != micShown;
        bool cameraChanged = cameraInUse != cameraShown;
        micShown = micInUse;
        cameraShown = cameraInUse;
        MicIndicator.Visibility = micShown ? Visibility.Visible : Visibility.Collapsed;
        CameraIndicator.Visibility = cameraShown ? Visibility.Visible : Visibility.Collapsed;
        if (micChanged || cameraChanged) Render();

        if (micChanged && micInUse)
            Post(new Card
            {
                Key = "micuse", Kind = CardKind.Mic, Title = "Микрофон используется",
                Subtitle = micApp, Glyph = "\uE720", Tint = Orange, Seconds = 3.5
            });
        else if (!micInUse) RemoveCard("micuse");
        if (cameraChanged && cameraInUse)
            Post(new Card
            {
                Key = "camerause", Kind = CardKind.Mic, Title = "Камера используется",
                Subtitle = cameraApp, Glyph = "\uE722", Tint = Orange, Seconds = 3.5
            });
        else if (!cameraInUse) RemoveCard("camerause");
    }

    void OnBattery(BatteryEvent e)
    {
        if (!S.EnableBattery) return;
        string title = e.Reason switch
        {
            "plugged" => "Зарядка подключена",
            "unplugged" => "Работа от батареи",
            "low" => "Низкий заряд батареи",
            "full" => "Батарея заряжена",
            _ => "Батарея"
        };
        bool low = e.Reason == "low";
        Post(new Card
        {
            Key = "battery", Kind = CardKind.Battery, Title = title,
            Subtitle = low ? "Подключите зарядное устройство" : "",
            RightText = e.Percent + "%",
            Glyph = e.Plugged ? "\uE83E" : low ? "\uE850" : "\uE83F",
            Tint = low ? Red : (e.Plugged ? Green : null), Seconds = 4
        });
    }

    void OnDevice(string name, bool connected, string glyph)
    {
        if (!S.EnableDevices) return;
        Post(new Card
        {
            Key = "device:" + name, Kind = CardKind.Device, Title = name,
            Subtitle = connected ? "Подключено" : "Отключено",
            Glyph = glyph, Tint = connected ? Green : null, Seconds = 3.5
        });
    }

    // ───────── уведомления ─────────

    void OnToast(ToastInfo t)
    {
        if (!S.EnableNotifications) return;
        System.Windows.Media.ImageSource? img = null;
        if (t.ImagePath != null) img = LoadBitmap(t.ImagePath);
        if (img == null && t.AppPath != null) img = LoadIcon(t.AppPath);

        string letter = string.IsNullOrWhiteSpace(t.App) ? "!" : t.App.Trim()[..1].ToUpperInvariant();
        Post(new Card
        {
            Key = "n:" + Guid.NewGuid(), Kind = CardKind.Notification,
            Title = t.Title, Subtitle = t.Body, AppName = t.App,
            Image = img, Glyph = letter, GlyphIsText = true,
            AvatarColor = Palette.Avatar(t.App), Seconds = S.NotificationSeconds
        });
    }

    static System.Windows.Media.ImageSource? LoadBitmap(string path)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 96;
            b.UriSource = new Uri(path); b.EndInit(); b.Freeze();
            return b;
        }
        catch { return null; }
    }

    static System.Windows.Media.ImageSource? LoadIcon(string exePath)
    {
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
            if (icon == null) return null;
            var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch { return null; }
    }

    /// <summary>Тест отображения (из трея и из настроек).</summary>
    public void PostTest()
    {
        Post(new Card
        {
            Key = "n:test" + Guid.NewGuid(), Kind = CardKind.Notification,
            Title = "Dynamic Island", Subtitle = "Уведомления работают. Нажмите на островок, чтобы закрыть.",
            AppName = "Dynamic Island", Glyph = "D", GlyphIsText = true,
            AvatarColor = Palette.Avatar("Dynamic Island"), Seconds = S.NotificationSeconds
        });
    }
}
