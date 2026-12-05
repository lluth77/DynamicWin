using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;

namespace DynamicIsland;

public partial class IslandWindow : Window
{
    enum VK { Idle, MusicC, MusicF, Hud, Info, Settings }

    static AppSettings S => AppSettings.Current;

    readonly List<Card> cards = new();
    int active = -1;
    bool expanded, hovered, fullscreenHidden;
    bool settingsOpen;
    SettingsPanel? settingsPanel;
    const double SettingsW = 580;
    FrameworkElement? curView;
    string lastShownKey = "";
    IntPtr hwnd;
    string lastScreen = "";
    int renderVer;
    double speed = 1;

    readonly DispatcherTimer lifeTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly DispatcherTimer collapseTimer = new() { Interval = TimeSpan.FromSeconds(1.8) };
    readonly DispatcherTimer topTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly DispatcherTimer progressTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly DispatcherTimer waveTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly DispatcherTimer snowTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly List<(Ellipse flake, double fall, double drift)> snowflakes = new();
    readonly Random snowRandom = new();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Rectangle[] barsC, barsF;
    readonly double[] lvl = { 0.18, 0.18, 0.18, 0.18 };
    readonly RectangleGeometry clip = new();
    FrameworkElement? dragTrack;

    public bool UserHidden { get; private set; }
    Card? Active => active >= 0 && active < cards.Count ? cards[active] : null;

    public IslandWindow()
    {
        InitializeComponent();
        barsC = MakeBars(WaveC, 4, 3, 16);
        barsF = MakeBars(WaveF, 4, 3, 14);
        Inner.Clip = clip;
        Inner.SizeChanged += (_, _) =>
        {
            double r = Math.Max(0, Island.CornerRadius.TopLeft - 1);
            clip.Rect = new Rect(0, 0, Inner.ActualWidth, Inner.ActualHeight);
            clip.RadiusX = clip.RadiusY = r;
        };
        Island.SizeChanged += (_, _) =>
            Island.CornerRadius = new CornerRadius(Math.Min(Island.ActualHeight / 2, 36));

        Island.Width = S.CompactWidth;
        Island.Height = S.CompactHeight;

        lifeTimer.Tick += (_, _) => LifeTick();
        collapseTimer.Tick += (_, _) =>
        {
            collapseTimer.Stop();
            if (hovered) return;
            if (settingsOpen) CloseSettings();
            else if (expanded) { expanded = false; Render(); }
        };
        topTimer.Tick += (_, _) => TopTick();
        progressTimer.Tick += (_, _) => ProgressTick();
        waveTimer.Tick += (_, _) => WaveTick();
        snowTimer.Tick += (_, _) => SnowTick();

        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            int ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        };
        Loaded += (_, _) =>
        {
            ApplySettings();
            InitializeSnow();
            topTimer.Start();
        };
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.InvokeAsync(() => { lastScreen = ""; EnsureWindow(winW, winH); });
        Closed += (_, _) => { settingsPanel?.Flush(); lifeTimer.Stop(); topTimer.Stop(); waveTimer.Stop(); progressTimer.Stop(); micTimer.Stop(); snowTimer.Stop(); };
    }

    // ───────────────────────── настройки / окно ─────────────────────────

    public void ApplySettings()
    {
        Theme.Apply(S);
        Island.Margin = new Thickness(0, S.OffsetY, 0, 0);
        if (!S.EnableMusic) RemoveCard("music");
        UpdateSnow();
        lastScreen = "";
        Render();
    }

    public void ToggleUserHidden() { UserHidden = !UserHidden; UpdateVisibility(); }

    /// <summary>Настройки раскрываются прямо из островка (без отдельного окна).</summary>
    public void OpenSettings()
    {
        try
        {
            Log.Write("OpenSettings: visible=" + IsVisible + " userHidden=" + UserHidden + " fullscreenHidden=" + fullscreenHidden);
            if (UserHidden) { UserHidden = false; UpdateVisibility(); }
            if (settingsOpen) return;
            settingsPanel ??= new SettingsPanel(SettingsRoot, SettingsTabs, ApplySettings);
            settingsPanel.Build();
            SettingsScroll.ScrollToTop();
            settingsOpen = true;
            expanded = false;
            collapseTimer.Stop();
            Render();
            Log.Write("OpenSettings: done, island " + Island.ActualWidth.ToString("0") + "x" + Island.ActualHeight.ToString("0"));
        }
        catch (Exception ex)
        {
            settingsOpen = false;
            Log.Write("OpenSettings FAILED: " + ex);
            Render();
        }
    }

    public void CloseSettings()
    {
        if (!settingsOpen) return;
        Log.Write("CloseSettings");
        settingsOpen = false;
        settingsPanel?.Flush();
        collapseTimer.Stop();
        Render();
    }

    /// <summary>Максимальная высота панели настроек с учётом высоты текущего монитора.</summary>
    double MaxPanelHeight()
    {
        var screens = WF.Screen.AllScreens;
        var scr = (S.MonitorIndex >= 0 && S.MonitorIndex < screens.Length) ? screens[S.MonitorIndex]
                  : (WF.Screen.PrimaryScreen ?? screens[0]);
        double scale = hwnd != IntPtr.Zero ? Native.GetDpiForWindow(hwnd) / 96.0 : 1.0;
        if (scale <= 0) scale = 1;
        return scr.Bounds.Height / scale - S.OffsetY - 64;
    }

    void UpdateVisibility()
    {
        bool vis = !(UserHidden || fullscreenHidden);
        Log.Write("UpdateVisibility: visible=" + vis + " userHidden=" + UserHidden + " fullscreenHidden=" + fullscreenHidden);
        if (vis && !IsVisible) { Visibility = Visibility.Visible; EnsureWindow(winW, winH); }
        else if (!vis && IsVisible) Visibility = Visibility.Hidden;
        UpdateTimers();
    }

    void TopTick()
    {
        if (hwnd == IntPtr.Zero) return;
        bool fs = false;
        if (S.HideInFullscreen)
        {
            try { fs = IsFullscreenAppActive(); } catch { }
        }
        if (fs != fullscreenHidden) { Log.Write("fullscreen detection changed: " + fs + " (" + fsInfo + ")"); fullscreenHidden = fs; UpdateVisibility(); }
        if (IsVisible)
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    string fsInfo = "";

    /// <summary>
    /// Настоящий полноэкранный режим: эксклюзивный D3D / презентация, либо окно без рамки ровно на весь монитор.
    /// Обычные развёрнутые окна и «безрамочные» плееры (Яндекс Музыка, Spotify и т. п.) сюда не попадают.
    /// </summary>
    bool IsFullscreenAppActive()
    {
        fsInfo = "";
        if (Native.SHQueryUserNotificationState(out int st) == 0 && (st == 3 || st == 4)) { fsInfo = "state " + st; return true; }

        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == hwnd) return false;

        var cls = new System.Text.StringBuilder(64);
        Native.GetClassName(fg, cls, cls.Capacity);
        string c = cls.ToString();
        if (c is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;

        if ((Native.GetWindowLong(fg, Native.GWL_STYLE) & Native.WS_CAPTION) == Native.WS_CAPTION) return false;
        if (!Native.GetWindowRect(fg, out var r)) return false;
        var b = WF.Screen.FromHandle(fg).Bounds;
        bool covers = r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom;
        if (covers) fsInfo = "window " + c;
        return covers;
    }

    double winW = 170, winH = 34;

    /// <summary>Окно всегда ровно по размеру островка + запас под тень (клики мимо проходят насквозь).</summary>
    void EnsureWindow(double needW, double needH)
    {
        if (hwnd == IntPtr.Zero) return;
        winW = needW; winH = needH;
        var screens = WF.Screen.AllScreens;
        var scr = (S.MonitorIndex >= 0 && S.MonitorIndex < screens.Length) ? screens[S.MonitorIndex]
                  : (WF.Screen.PrimaryScreen ?? screens[0]);
        var b = scr.Bounds;
        if (lastScreen != scr.DeviceName)
        {
            // сначала переносим на нужный монитор, чтобы узнать его DPI
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, b.Left + b.Width / 2, b.Top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            lastScreen = scr.DeviceName;
        }
        double scale = Native.GetDpiForWindow(hwnd) / 96.0;
        if (scale <= 0) scale = 1;
        const double padX = 40, padB = 44;
        int pw = (int)Math.Ceiling((needW + padX * 2) * scale);
        int ph = (int)Math.Ceiling((S.OffsetY + needH + padB) * scale);
        int x = b.Left + (b.Width - pw) / 2 + (int)Math.Round(S.OffsetX * scale);
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, b.Top, pw, ph, Native.SWP_NOACTIVATE);
    }

    // ───────────────────────── карточки ─────────────────────────

    public void Post(Card c)
    {
        c.Expires = c.Seconds > 0 ? DateTime.Now.AddSeconds(c.Seconds) : null;
        int idx = cards.FindIndex(x => x.Key == c.Key);
        if (idx >= 0)
        {
            cards[idx] = c;
            if (c.Kind != CardKind.Music && idx != active) { active = idx; expanded = false; }
        }
        else if (c.Kind == CardKind.Music)
        {
            cards.Add(c);
            if (active < 0) active = cards.Count - 1;
        }
        else
        {
            cards.Insert(0, c);
            active = 0;
            expanded = false;
            // не копим больше 6 временных карточек
            var eph = cards.Where(x => x.Kind != CardKind.Music).ToList();
            if (eph.Count > 6) { cards.Remove(eph[^1]); }
        }
        if (c.Expires != null) lifeTimer.Start();
        Render();
        if (c.Kind == CardKind.Notification) Pulse();
    }

    public void RemoveCard(string key)
    {
        int i = cards.FindIndex(x => x.Key == key);
        if (i < 0) return;
        bool wasActive = i == active;
        cards.RemoveAt(i);
        if (cards.Count == 0) active = -1;
        else if (i < active) active--;
        else if (active >= cards.Count) active = cards.Count - 1;
        if (wasActive) expanded = false;
        Render();
    }

    void LifeTick()
    {
        var now = DateTime.Now;
        bool any = false;
        foreach (var c in cards.ToList())
        {
            if (c.Expires == null) continue;
            any = true;
            if (now > c.Expires)
            {
                if (hovered && ReferenceEquals(c, Active)) { c.Expires = now.AddSeconds(1); continue; }
                RemoveCard(c.Key);
            }
        }
        if (!any) lifeTimer.Stop();
    }

    void Cycle(int d)
    {
        if (cards.Count < 2) return;
        active = (active + d + cards.Count) % cards.Count;
        expanded = false;
        Render();
    }

    // ───────────────────────── отрисовка и анимации ─────────────────────────

    TimeSpan Ms(double v) => TimeSpan.FromMilliseconds(v / speed);

    FrameworkElement ViewOf(VK k) => k switch
    {
        VK.MusicC => VMusicC, VK.MusicF => VMusicF, VK.Hud => VHud, VK.Info => VInfo, VK.Settings => VSettings, _ => VIdle
    };

    void Layout(Card? c, out VK vk, out double w, out double h)
    {
        double cw = S.CompactWidth, ch = S.CompactHeight;
        vk = VK.Idle; w = cw; h = ch;
        if (settingsOpen)
        {
            vk = VK.Settings; w = SettingsW;
            h = Math.Clamp(MaxPanelHeight(), 260, 450);
            return;
        }
        if (c == null) return;
        switch (c.Kind)
        {
            case CardKind.Music:
                if (expanded) { vk = VK.MusicF; w = S.ExpandedWidth; h = 156; }
                else { vk = VK.MusicC; w = cw + 70; h = ch; }
                break;
            case CardKind.Volume:
            case CardKind.Brightness:
                vk = VK.Hud; w = Math.Max(cw + 100, 280); h = Math.Max(ch + 16, 48);
                break;
            case CardKind.Notification:
                vk = VK.Info;
                switch (S.NotificationStyle)
                {
                    case "Compact": w = Math.Max(cw + 140, 310); h = Math.Max(ch + 14, 48); break;
                    case "Minimal": w = Math.Max(cw + 60, 230); h = ch + 8; break;
                    default: w = Math.Max(S.ExpandedWidth * 0.92, 340); h = 84; break;
                }
                break;
            default:
                vk = VK.Info; w = Math.Max(cw + 150, 320); h = Math.Max(ch + 20, 54);
                break;
        }
    }

    void Render()
    {
        try { RenderCore(); }
        catch (Exception ex) { Log.Write("Render (settings=" + settingsOpen + "): " + ex); }
    }

    void RenderCore()
    {
        speed = Math.Clamp(S.AnimationSpeed, 0.4, 3.0);
        var c = Active;
        Layout(c, out var vk, out double w, out double h);
        var view = ViewOf(vk);
        view.Width = w; view.Height = h;
        ApplyContent(c, vk, h);
        double pad = ConfigureHover(c, vk);
        double totalW = w + pad;

        bool growW = totalW > Island.ActualWidth + 0.5;
        bool growH = h > Island.ActualHeight + 0.5;
        EnsureWindow(Math.Max(totalW, Island.ActualWidth), Math.Max(h, Island.ActualHeight));

        string key = c?.Key ?? "";
        bool sameView = ReferenceEquals(view, curView);
        SwitchView(view);
        if (sameView && c != null && key != lastShownKey) Nudge(view);
        lastShownKey = key;

        int ver = ++renderVer;
        Animate(WidthProperty, totalW, growW, () => { if (ver == renderVer) EnsureWindow(totalW, h); });
        Animate(HeightProperty, h, growH, null);
        ViewsHost.BeginAnimation(MarginProperty, new ThicknessAnimation(new Thickness(0, 0, pad, 0), Ms(380))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

        bool hide = c == null && !settingsOpen && S.HideWhenIdle && !hovered;
        Island.IsHitTestVisible = !hide;
        Island.BeginAnimation(OpacityProperty, new DoubleAnimation(hide ? 0 : 1, Ms(260)));

        bool glow = (vk == VK.MusicC || vk == VK.MusicF) && media?.IsPlaying == true;
        GlowLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(glow ? 1 : 0, Ms(500)));
        MicDot.BeginAnimation(OpacityProperty, new DoubleAnimation(micShown && (vk == VK.Idle || vk == VK.MusicC) ? 1 : 0, Ms(250)));

        UpdateTimers();
    }

    void Animate(DependencyProperty p, double to, bool grow, Action? done)
    {
        IEasingFunction ease = grow
            ? new BackEase { Amplitude = p == WidthProperty ? 0.28 : 0.42, EasingMode = EasingMode.EaseOut }
            : new QuinticEase { EasingMode = EasingMode.EaseOut };
        var a = new DoubleAnimation(to, Ms(grow ? 480 : 380)) { EasingFunction = ease };
        if (done != null) a.Completed += (_, _) => done();
        Island.BeginAnimation(p, a);
    }

    void SwitchView(FrameworkElement next)
    {
        if (ReferenceEquals(next, curView)) return;
        var old = curView;
        curView = next;
        if (old != null)
        {
            old.IsHitTestVisible = false;
            var fo = new DoubleAnimation(0, Ms(120));
            fo.Completed += (_, _) => { if (!ReferenceEquals(old, curView)) old.Visibility = Visibility.Collapsed; };
            old.BeginAnimation(OpacityProperty, fo);
            var so = new DoubleAnimation(0.9, Ms(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            var st0 = (ScaleTransform)old.RenderTransform;
            st0.BeginAnimation(ScaleTransform.ScaleXProperty, so);
            st0.BeginAnimation(ScaleTransform.ScaleYProperty, so);
        }
        next.BeginAnimation(OpacityProperty, null);
        next.Opacity = 0;
        next.Visibility = Visibility.Visible;
        next.IsHitTestVisible = true;
        var st = (ScaleTransform)next.RenderTransform;
        st.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        st.ScaleX = st.ScaleY = 0.88;
        next.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ms(240))
        { BeginTime = Ms(90), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        var si = new DoubleAnimation(0.88, 1, Ms(420))
        { BeginTime = Ms(70), EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut } };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, si);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, si);
    }

    void Nudge(FrameworkElement v)
    {
        v.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, Ms(260)));
        var st = (ScaleTransform)v.RenderTransform;
        var a = new DoubleAnimation(0.94, 1, Ms(360)) { EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    /// <summary>Лёгкая «пружинка» всего островка при новом уведомлении.</summary>
    void Pulse()
    {
        var a = new DoubleAnimation(1.05, 1, Ms(520)) { EasingFunction = new ElasticEase { Oscillations = 1, Springiness = 5, EasingMode = EasingMode.EaseOut } };
        IslandScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        IslandScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.03, 1, Ms(520))
        { EasingFunction = new ElasticEase { Oscillations = 1, Springiness = 5, EasingMode = EasingMode.EaseOut } });
    }

    static Visibility V(bool b) => b ? Visibility.Visible : Visibility.Collapsed;

    double ConfigureHover(Card? c, VK vk)
    {
        bool show = hovered && vk != VK.Settings;
        bool full = vk == VK.MusicF;
        bool mediaBtns = c?.Kind == CardKind.Music && !full;
        bool pager = cards.Count > 1;
        BtnPrevT.Visibility = V(mediaBtns); BtnPlayT.Visibility = V(mediaBtns); BtnNextT.Visibility = V(mediaBtns);
        BtnPgPrev.Visibility = V(pager); PgLabel.Visibility = V(pager); BtnPgNext.Visibility = V(pager);
        BtnSettings.Visibility = V(show);
        BtnClose.Visibility = V(c != null);
        PgLabel.Text = $"{active + 1}/{cards.Count}";
        HoverBar.VerticalAlignment = full ? VerticalAlignment.Top : VerticalAlignment.Center;
        HoverBar.Margin = full ? new Thickness(0, 10, 10, 0) : new Thickness(0, 0, 8, 0);
        HoverBar.IsHitTestVisible = show;
        HoverBar.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, Ms(show ? 200 : 120))
        { BeginTime = show ? Ms(140) : TimeSpan.Zero });
        if (!show) return 0;
        if (full) return 30;
        int n = (mediaBtns ? 3 : 0) + (pager ? 3 : 0) + 2;
        return n * 26 + 14;
    }

    // ───────────────────────── содержимое ─────────────────────────

    void UpdatePlayGlyph()
    {
        string g = media?.IsPlaying == true ? "\uE769" : "\uE768";
        BtnPlayT.Content = g; BtnPlayF.Content = g;
    }

    static void SetCover(Border img, System.Windows.Media.ImageSource? src)
    {
        if (ReferenceEquals(img.Tag, src)) return;
        img.Tag = src;
        if (src == null) { img.Background = null; return; }
        var b = new ImageBrush(src) { Stretch = Stretch.UniformToFill };
        b.Freeze();
        img.Background = b;
        img.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
    }

    static void SetFill(Grid track, double ratio)
    {
        ratio = Math.Clamp(ratio, 0, 1);
        track.ColumnDefinitions[0].Width = new GridLength(Math.Max(ratio, 0.0001), GridUnitType.Star);
        track.ColumnDefinitions[1].Width = new GridLength(Math.Max(1 - ratio, 0.0001), GridUnitType.Star);
    }

    void ApplyContent(Card? c, VK vk, double h)
    {
        UpdatePlayGlyph();
        if (c == null) return;
        switch (vk)
        {
            case VK.MusicC:
                SetCover(CoverImgC, c.Image);
                break;
            case VK.MusicF:
                SetCover(CoverImgF, c.Image);
                TitleF.Text = c.Title;
                ArtistF.Text = c.Subtitle;
                SrcF.Text = c.AppName;
                ProgressTick();
                break;
            case VK.Hud:
                HudIcon.Text = c.Glyph;
                HudValue.Text = (int)Math.Round(c.Value * 100) + "%";
                if (dragTrack != HudTrack) SetFill(HudTrack, c.Value);
                break;
            case VK.Info:
                ApplyInfo(c, h);
                break;
        }
    }

    void ApplyInfo(Card c, double h)
    {
        double size = h < 44 ? 26 : 34;
        InfoIconBox.Width = InfoIconBox.Height = size;
        InfoIconBox.CornerRadius = new CornerRadius(size * 0.3);
        InfoImg.CornerRadius = new CornerRadius(size * 0.3);
        bool minimal = c.Kind == CardKind.Notification && S.NotificationStyle == "Minimal";
        InfoTitle.Text = minimal && !string.IsNullOrEmpty(c.AppName) ? c.AppName : c.Title;
        string body = c.Subtitle.Length > 160 ? c.Subtitle[..160] + "…" : c.Subtitle;
        InfoBody.Text = body;
        bool showBody = !string.IsNullOrEmpty(body) && !(c.Kind == CardKind.Notification && S.NotificationStyle != "Banner");
        InfoBody.Visibility = V(showBody);
        InfoRight.Text = c.RightText;
        InfoText.Margin = new Thickness(14 + size + 12, 0, string.IsNullOrEmpty(c.RightText) ? 16 : 64, 0);

        if (c.Image != null)
        {
            var b = new ImageBrush(c.Image) { Stretch = Stretch.UniformToFill };
            InfoImg.Background = b; InfoImg.Visibility = Visibility.Visible;
            InfoGlyph.Visibility = Visibility.Collapsed;
            InfoIconBox.Background = Brushes.Transparent;
        }
        else
        {
            InfoImg.Visibility = Visibility.Collapsed;
            InfoGlyph.Visibility = Visibility.Visible;
            InfoGlyph.Text = c.Glyph;
            InfoGlyph.FontFamily = (FontFamily)FindResource(c.GlyphIsText ? "UiFont" : "IconFont");
            InfoGlyph.FontWeight = c.GlyphIsText ? FontWeights.SemiBold : FontWeights.Normal;
            InfoGlyph.FontSize = c.GlyphIsText ? size * 0.5 : size * 0.52;
            if (c.Tint != null) InfoGlyph.Foreground = c.Tint;
            else InfoGlyph.SetResourceReference(TextBlock.ForegroundProperty, c.GlyphIsText ? "Accent" : "Fg");
            if (c.GlyphIsText)
            {
                InfoGlyph.Foreground = Brushes.White;
                InfoIconBox.Background = new SolidColorBrush(c.AvatarColor);
            }
            else InfoIconBox.SetResourceReference(Border.BackgroundProperty, "Track");
        }
    }

    // ───────────────────────── волна и прогресс ─────────────────────────

    static Rectangle[] MakeBars(Panel host, int n, double bw, double bh)
    {
        var arr = new Rectangle[n];
        for (int i = 0; i < n; i++)
        {
            var r = new Rectangle
            {
                Width = bw, Height = bh, RadiusX = bw / 2, RadiusY = bw / 2,
                Margin = new Thickness(i == 0 ? 0 : 2.5, 0, 0, 0),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(1, 0.18),
                VerticalAlignment = VerticalAlignment.Center
            };
            r.SetResourceReference(Shape.FillProperty, "Accent");
            host.Children.Add(r);
            arr[i] = r;
        }
        return arr;
    }

    void SetBars()
    {
        for (int i = 0; i < lvl.Length; i++)
        {
            ((ScaleTransform)barsC[i].RenderTransform).ScaleY = lvl[i];
            ((ScaleTransform)barsF[i].RenderTransform).ScaleY = lvl[i];
        }
    }

    void WaveTick()
    {
        double t = clock.Elapsed.TotalSeconds;
        double peak = App.Audio.GetPeak();
        for (int i = 0; i < lvl.Length; i++)
        {
            double wob = 0.5 + 0.5 * Math.Sin(t * (5.0 + i * 1.7) + i * 1.3);
            double target = Math.Clamp(0.2 + peak * 1.9 * (0.45 + 0.55 * wob), 0.18, 1.0);
            lvl[i] += (target - lvl[i]) * 0.35;
        }
        SetBars();
    }

    void UpdateTimers()
    {
        bool music = Active?.Kind == CardKind.Music && IsVisible && !settingsOpen;
        bool play = music && media?.IsPlaying == true;
        if (play) { if (!waveTimer.IsEnabled) waveTimer.Start(); }
        else
        {
            if (waveTimer.IsEnabled) waveTimer.Stop();
            for (int i = 0; i < lvl.Length; i++) lvl[i] = 0.18;
            SetBars();
        }
        bool prog = music && expanded;
        if (prog) { if (!progressTimer.IsEnabled) progressTimer.Start(); }
        else progressTimer.Stop();
    }

    static string Fmt(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    void ProgressTick()
    {
        if (dragTrack == MusicTrack) return;
        var (pos, dur) = App.Media.GetTimeline();
        TimeL.Text = Fmt(pos);
        TimeR.Text = dur > TimeSpan.Zero ? "-" + Fmt(dur - pos) : "LIVE";
        SetFill(MusicTrack, dur > TimeSpan.Zero ? pos.TotalSeconds / dur.TotalSeconds : 0);
    }

    // ───────────────────────── ввод пользователя ─────────────────────────

    void StartCollapse(double sec)
    {
        collapseTimer.Stop();
        if (hovered) return;
        collapseTimer.Interval = TimeSpan.FromSeconds(sec);
        collapseTimer.Start();
    }

    void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();
    void CloseSettings_Click(object sender, RoutedEventArgs e) => CloseSettings();

    void InitializeSnow()
    {
        SnowCanvas.Children.Clear();
        snowflakes.Clear();
        for (int i = 0; i < 12; i++)
        {
            double size = 1.4 + snowRandom.NextDouble() * 2.8;
            var dot = new Ellipse
            {
                Width = size, Height = size,
                Fill = Brushes.White,
                Opacity = 0.35 + snowRandom.NextDouble() * 0.55,
                IsHitTestVisible = false
            };
            snowflakes.Add((dot, 0.7 + snowRandom.NextDouble() * 1.8,
                (snowRandom.NextDouble() - 0.5) * 0.7));
            SnowCanvas.Children.Add(dot);
            Canvas.SetLeft(dot, snowRandom.NextDouble() * 500);
            Canvas.SetTop(dot, snowRandom.NextDouble() * 150);
        }
        UpdateSnow();
    }

    void UpdateSnow()
    {
        SnowCanvas.Visibility = S.EnableSnow ? Visibility.Visible : Visibility.Collapsed;
        if (S.EnableSnow)
        {
            if (!snowTimer.IsEnabled) snowTimer.Start();
        }
        else snowTimer.Stop();
    }

    void SnowTick()
    {
        double height = Math.Max(120, SnowCanvas.ActualHeight);
        double width = Math.Max(300, SnowCanvas.ActualWidth);
        foreach (var item in snowflakes)
        {
            double x = Canvas.GetLeft(item.flake) + item.drift;
            double y = Canvas.GetTop(item.flake) + item.fall;
            if (y > height + 4) { y = -5; x = snowRandom.NextDouble() * width; }
            if (x < -4) x = width + 2;
            if (x > width + 4) x = -2;
            Canvas.SetLeft(item.flake, x);
            Canvas.SetTop(item.flake, y);
        }
    }

    void Island_MouseEnter(object sender, MouseEventArgs e) { hovered = true; collapseTimer.Stop(); Render(); }

    void Island_MouseLeave(object sender, MouseEventArgs e)
    {
        hovered = false;
        if (settingsOpen) StartCollapse(10);
        else if (expanded && S.AutoCollapse) StartCollapse(1.8);
        Render();
    }

    void Island_Click(object sender, MouseButtonEventArgs e)
    {
        if (settingsOpen) return;
        var c = Active;
        if (c == null) { OpenSettings(); return; }
        switch (c.Kind)
        {
            case CardKind.Music: expanded = !expanded; Render(); break;
            case CardKind.Mic when c.Key == "micmute": App.Audio.ToggleMic(); break;
            default: RemoveCard(c.Key); break;
        }
    }

    void Island_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (settingsOpen) return;   // колесо прокручивает список настроек
        var c = Active;
        if (c == null) return;
        if (c.Kind == CardKind.Brightness)
        {
            int cur = (int)Math.Round(c.Value * 100);
            App.Bright.SetAsync(Math.Clamp(cur + (e.Delta > 0 ? 4 : -4), 0, 100));
        }
        else if (c.Kind == CardKind.Music || c.Kind == CardKind.Volume)
        {
            App.Audio.SetVolume(Math.Clamp(App.Audio.GetVolume() + (e.Delta > 0 ? 0.02f : -0.02f), 0f, 1f));
        }
        e.Handled = true;
    }

    void Prev_Click(object sender, RoutedEventArgs e) => _ = App.Media.PreviousAsync();
    void Play_Click(object sender, RoutedEventArgs e) => _ = App.Media.TogglePlayPauseAsync();
    void Next_Click(object sender, RoutedEventArgs e) => _ = App.Media.NextAsync();
    void PgPrev_Click(object sender, RoutedEventArgs e) => Cycle(-1);
    void PgNext_Click(object sender, RoutedEventArgs e) => Cycle(1);

    void Close_Click(object sender, RoutedEventArgs e)
    {
        var c = Active;
        if (c == null) return;
        if (c.Kind == CardKind.Music) musicDismissed = true;
        RemoveCard(c.Key);
    }

    void Track_Down(object sender, MouseButtonEventArgs e)
    {
        dragTrack = (FrameworkElement)sender;
        dragTrack.CaptureMouse();
        DragTo(e, false);
        e.Handled = true;
    }

    void Track_Move(object sender, MouseEventArgs e)
    {
        if (dragTrack != null && ReferenceEquals(sender, dragTrack)) DragTo(e, false);
    }

    void Track_Up(object sender, MouseButtonEventArgs e)
    {
        if (dragTrack != null)
        {
            DragTo(e, true);
            dragTrack.ReleaseMouseCapture();
            dragTrack = null;
        }
        e.Handled = true;
    }

    void DragTo(MouseEventArgs e, bool commit)
    {
        var t = dragTrack;
        if (t == null || t.ActualWidth <= 0) return;
        double r = Math.Clamp(e.GetPosition(t).X / t.ActualWidth, 0, 1);
        if (ReferenceEquals(t, MusicTrack))
        {
            SetFill(MusicTrack, r);
            var (_, dur) = App.Media.GetTimeline();
            var target = TimeSpan.FromSeconds(dur.TotalSeconds * r);
            TimeL.Text = Fmt(target);
            if (commit && dur > TimeSpan.Zero) _ = App.Media.SeekAsync(target);
        }
        else
        {
            var c = Active;
            if (c == null) return;
            if (c.Kind == CardKind.Volume) App.Audio.SetVolume((float)r);
            else if (c.Kind == CardKind.Brightness) App.Bright.SetAsync((int)Math.Round(r * 100));
            SetFill(HudTrack, r);
            HudValue.Text = (int)Math.Round(r * 100) + "%";
        }
    }
}
