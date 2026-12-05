using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace DynamicIsland;

/// <summary>
/// Содержимое настроек. Строится прямо внутри раскрытого островка (отдельного окна больше нет),
/// все изменения применяются сразу и сохраняются в settings.json с задержкой 0,5 с.
/// </summary>
public sealed class SettingsPanel
{
    static AppSettings S => AppSettings.Current;

    readonly StackPanel root;
    readonly Action applied;
    readonly DispatcherTimer saveTimer;
    StackPanel? card;
    int groupId;

    public SettingsPanel(StackPanel root, Action applied)
    {
        this.root = root;
        this.applied = applied;
        saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); S.Save(); };
    }

    /// <summary>Немедленно сохранить (при закрытии панели и выходе).</summary>
    public void Flush()
    {
        saveTimer.Stop();
        S.Save();
    }

    void Changed()
    {
        saveTimer.Stop();
        saveTimer.Start();
        applied();
    }

    static Style Res(string key) => (Style)Application.Current.FindResource(key);
    static Brush Hex(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;

    // ───── построение интерфейса ─────

    public void Build()
    {
        root.Children.Clear();
        card = null;
        groupId = 0;

        Section("Функции");
        Toggle("Музыка", "Трек, обложка, управление", S.EnableMusic, v => S.EnableMusic = v);
        Toggle("Уведомления", "Системные уведомления Windows", S.EnableNotifications, v => S.EnableNotifications = v);
        Toggle("Батарея", "Зарядка, низкий заряд", S.EnableBattery, v => S.EnableBattery = v);
        Toggle("Устройства", "Bluetooth, USB, флешки, камеры", S.EnableDevices, v => S.EnableDevices = v);
        Toggle("Громкость", "Индикатор и ползунок", S.EnableVolume, v => S.EnableVolume = v);
        Toggle("Яркость", "Для встроенного экрана", S.EnableBrightness, v => S.EnableBrightness = v);
        Toggle("Микрофон", "Выкл/вкл и «используется»", S.EnableMic, v => S.EnableMic = v);
        Toggle("Скачивания", "Загрузки браузеров в папке «Загрузки»", S.EnableDownloads, v => S.EnableDownloads = v);

        Section("Внешний вид");
        Toggle("Снег", "Анимированные снежинки поверх островка", S.EnableSnow, v => S.EnableSnow = v);
        Segment("Тема", new[] { "Тёмная", "Светлая" }, S.LightTheme ? 1 : 0, i => S.LightTheme = i == 1);
        Segment("Стиль уведомлений", new[] { "Баннер", "Компактный", "Минимальный" },
            S.NotificationStyle switch { "Compact" => 1, "Minimal" => 2, _ => 0 },
            i => S.NotificationStyle = i switch { 1 => "Compact", 2 => "Minimal", _ => "Banner" });
        SliderRow("Прозрачность", 40, 100, S.BackgroundOpacity * 100, v => (int)v + "%", v => S.BackgroundOpacity = v / 100, 1);
        SliderRow("Скорость анимаций", 0.5, 2.5, S.AnimationSpeed, v => v.ToString("0.0") + "×", v => S.AnimationSpeed = v, 0.1);
        SliderRow("Ширина островка", 110, 300, S.CompactWidth, v => (int)v + " px", v => S.CompactWidth = v, 2);
        SliderRow("Высота островка", 26, 56, S.CompactHeight, v => (int)v + " px", v => S.CompactHeight = v, 1);
        SliderRow("Ширина в раскрытом виде", 340, 560, S.ExpandedWidth, v => (int)v + " px", v => S.ExpandedWidth = v, 5);

        Section("Положение");
        var screens = WF.Screen.AllScreens;
        var labels = new string[screens.Length];
        int sel = 0;
        for (int i = 0; i < screens.Length; i++)
        {
            labels[i] = "Монитор " + (i + 1) + (screens[i].Primary ? " (основной)" : "");
            if (S.MonitorIndex == i || (S.MonitorIndex < 0 && screens[i].Primary)) sel = i;
        }
        Segment("Монитор", labels, sel, i => S.MonitorIndex = screens[i].Primary ? -1 : i);
        SliderRow("Отступ сверху", 0, 80, S.OffsetY, v => (int)v + " px", v => S.OffsetY = v, 1);
        SliderRow("Сдвиг по горизонтали", -600, 600, S.OffsetX, v => (int)v + " px", v => S.OffsetX = v, 5);

        Section("Поведение");
        Toggle("Запускать вместе с Windows", null, StartupService.IsEnabled(), v => { S.RunAtStartup = v; StartupService.Set(v); });
        Toggle("Сворачивать раскрытый плеер", "Автоматически, когда курсор ушёл", S.AutoCollapse, v => S.AutoCollapse = v);
        Toggle("Прятать в полноэкранных играх и видео", null, S.HideInFullscreen, v => S.HideInFullscreen = v);
        Toggle("Прятать, когда нет событий", "Иначе чёрная капсула всегда на месте", S.HideWhenIdle, v => S.HideWhenIdle = v);
        SliderRow("Время показа уведомления", 2, 15, S.NotificationSeconds, v => (int)v + " с", v => S.NotificationSeconds = (int)v, 1);

        Actions();
    }

    void Actions()
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 6)
        };

        var reset = new Button { Style = Res("PillBtn"), Content = "Сбросить", Tag = Hex("#3A3A3C"), Margin = new Thickness(0, 0, 10, 0) };
        reset.Click += (_, _) =>
        {
            bool startup = StartupService.IsEnabled();
            AppSettings.Current = new AppSettings { RunAtStartup = startup };
            Changed();
            Build();
        };

        var test = new Button { Style = Res("PillBtn"), Content = "Проверить уведомление" };
        test.Click += (_, _) =>
        {
            // панель закрываем, иначе уведомление не будет видно
            App.Island?.CloseSettings();
            App.Island?.PostTest();
        };

        row.Children.Add(reset);
        row.Children.Add(test);
        root.Children.Add(row);
    }

    void Section(string title)
    {
        var t = new TextBlock
        {
            Text = title.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(8, 16, 0, 7)
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        root.Children.Add(t);

        card = new StackPanel();
        var b = new Border { CornerRadius = new CornerRadius(14), Child = card };
        b.SetResourceReference(Border.BackgroundProperty, "Track");
        root.Children.Add(b);
    }

    void AddRow(UIElement row)
    {
        if (card!.Children.Count > 0)
        {
            var sep = new Border { Height = 1, Margin = new Thickness(16, 0, 0, 0) };
            sep.SetResourceReference(Border.BackgroundProperty, "Rim");
            card.Children.Add(sep);
        }
        card.Children.Add(row);
    }

    void Toggle(string title, string? sub, bool value, Action<bool> set)
    {
        var g = new Grid { Margin = new Thickness(16, 10, 14, 10) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        sp.Children.Add(new TextBlock { Text = title, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!string.IsNullOrEmpty(sub))
        {
            var st = new TextBlock { Text = sub, FontSize = 11.5, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            st.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
            sp.Children.Add(st);
        }

        var cb = new CheckBox { Style = Res("Toggle"), IsChecked = value, VerticalAlignment = VerticalAlignment.Center };
        cb.Checked += (_, _) => { set(true); Changed(); };
        cb.Unchecked += (_, _) => { set(false); Changed(); };
        Grid.SetColumn(cb, 1);

        g.Children.Add(sp);
        g.Children.Add(cb);
        AddRow(g);
    }

    void SliderRow(string title, double min, double max, double value, Func<double, string> fmt, Action<double> set, double step)
    {
        var g = new Grid { Margin = new Thickness(16, 10, 16, 8) };
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var t = new TextBlock { Text = title, FontSize = 14 };
        var val = new TextBlock { Text = fmt(value), FontSize = 12.5 };
        val.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        Grid.SetColumn(val, 1);

        var sl = new Slider
        {
            Style = Res("SliderStyle"), Minimum = min, Maximum = max, Value = value,
            Margin = new Thickness(0, 6, 0, 0)
        };
        Grid.SetRow(sl, 1);
        Grid.SetColumnSpan(sl, 2);
        sl.ValueChanged += (_, e) =>
        {
            double v = step > 0 ? Math.Round(e.NewValue / step) * step : e.NewValue;
            val.Text = fmt(v);
            set(v);
            Changed();
        };

        g.Children.Add(t);
        g.Children.Add(val);
        g.Children.Add(sl);
        AddRow(g);
    }

    void Segment(string title, string[] labels, int selected, Action<int> set)
    {
        var sp = new StackPanel { Margin = new Thickness(16, 10, 16, 4) };
        sp.Children.Add(new TextBlock { Text = title, FontSize = 14, Margin = new Thickness(0, 0, 0, 8) });
        var wrap = new WrapPanel();
        string group = "g" + (groupId++);
        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            var rb = new RadioButton { Style = Res("Seg"), Content = labels[i], GroupName = group, IsChecked = i == selected };
            rb.Checked += (_, _) => { set(idx); Changed(); };
            wrap.Children.Add(rb);
        }
        sp.Children.Add(wrap);
        AddRow(sp);
    }
}
