using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace DynamicIsland;

public partial class SettingsWindow : Window
{
    static AppSettings S => AppSettings.Current;
    readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    StackPanel? card;
    int groupId;

    public SettingsWindow()
    {
        InitializeComponent();
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); S.Save(); };
        Closed += (_, _) => S.Save();
        Build();
    }

    void Header_Down(object sender, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); }
    void Close_Click(object sender, RoutedEventArgs e) => Close();
    void Test_Click(object sender, RoutedEventArgs e) => App.Island?.PostTest();

    void Reset_Click(object sender, RoutedEventArgs e)
    {
        bool startup = StartupService.IsEnabled();
        AppSettings.Current = new AppSettings { RunAtStartup = startup };
        Changed();
        Build();
    }

    void Changed()
    {
        saveTimer.Stop(); saveTimer.Start();
        App.Island?.ApplySettings();
    }

    // ───── построение интерфейса ─────

    static Brush B(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;

    void Build()
    {
        Root.Children.Clear();
        groupId = 0;

        Section("Функции");
        Toggle("Музыка", "Трек, обложка, управление", S.EnableMusic, v => S.EnableMusic = v);
        Toggle("Уведомления", "Системные уведомления Windows", S.EnableNotifications, v => S.EnableNotifications = v);
        Toggle("Батарея", "Зарядка, низкий заряд", S.EnableBattery, v => S.EnableBattery = v);
        Toggle("Устройства", "Bluetooth, USB, флешки, камеры", S.EnableDevices, v => S.EnableDevices = v);
        Toggle("Громкость", "Индикатор и ползунок", S.EnableVolume, v => S.EnableVolume = v);
        Toggle("Яркость", "Для встроенного экрана", S.EnableBrightness, v => S.EnableBrightness = v);
        Toggle("Микрофон", "Выкл/вкл и «используется»", S.EnableMic, v => S.EnableMic = v);
        Toggle("Скачивания", "Показывать загрузки браузеров в папке «Загрузки»", S.EnableDownloads, v => S.EnableDownloads = v);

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
    }

    void Section(string title)
    {
        Root.Children.Add(new TextBlock
        {
            Text = title.ToUpperInvariant(), FontSize = 11.5, FontWeight = FontWeights.SemiBold,
            Foreground = B("#8E8E93"), Margin = new Thickness(6, 20, 0, 8)
        });
        card = new StackPanel();
        Root.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = B("#2C2C2E"), Child = card });
    }

    void AddRow(UIElement row)
    {
        if (card!.Children.Count > 0)
            card.Children.Add(new Border { Height = 1, Background = B("#38383A"), Margin = new Thickness(16, 0, 0, 0) });
        card.Children.Add(row);
    }

    void Toggle(string title, string? sub, bool value, Action<bool> set)
    {
        var g = new Grid { Margin = new Thickness(16, 11, 16, 11) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(new TextBlock { Text = title, FontSize = 14.5 });
        if (!string.IsNullOrEmpty(sub))
            sp.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = B("#8E8E93"), Margin = new Thickness(0, 1, 0, 0) });
        var cb = new CheckBox { Style = (Style)FindResource("Toggle"), IsChecked = value };
        cb.Checked += (_, _) => { set(true); Changed(); };
        cb.Unchecked += (_, _) => { set(false); Changed(); };
        Grid.SetColumn(cb, 1);
        g.Children.Add(sp); g.Children.Add(cb);
        AddRow(g);
    }

    void SliderRow(string title, double min, double max, double value, Func<double, string> fmt, Action<double> set, double step)
    {
        var g = new Grid { Margin = new Thickness(16, 11, 16, 8) };
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var t = new TextBlock { Text = title, FontSize = 14.5 };
        var val = new TextBlock { Text = fmt(value), FontSize = 13, Foreground = B("#8E8E93") };
        Grid.SetColumn(val, 1);
        var sl = new Slider { Style = (Style)FindResource("SliderStyle"), Minimum = min, Maximum = max, Value = value, Margin = new Thickness(0, 6, 0, 0) };
        Grid.SetRow(sl, 1); Grid.SetColumnSpan(sl, 2);
        sl.ValueChanged += (_, e) =>
        {
            double v = step > 0 ? Math.Round(e.NewValue / step) * step : e.NewValue;
            val.Text = fmt(v);
            set(v); Changed();
        };
        g.Children.Add(t); g.Children.Add(val); g.Children.Add(sl);
        AddRow(g);
    }

    void Segment(string title, string[] labels, int selected, Action<int> set)
    {
        var sp = new StackPanel { Margin = new Thickness(16, 11, 16, 5) };
        sp.Children.Add(new TextBlock { Text = title, FontSize = 14.5, Margin = new Thickness(0, 0, 0, 8) });
        var wrap = new WrapPanel();
        string group = "g" + (groupId++);
        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            var rb = new RadioButton { Style = (Style)FindResource("Seg"), Content = labels[i], GroupName = group, IsChecked = i == selected };
            rb.Checked += (_, _) => { set(idx); Changed(); };
            wrap.Children.Add(rb);
        }
        sp.Children.Add(wrap);
        AddRow(sp);
    }
}
