using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace DynamicIsland;

/// <summary>
/// Настройки внутри раскрытого островка: сверху вкладки-иконки (выбранная — «таблетка» с названием),
/// ниже страница с плитками и карточками. Всё применяется сразу, сохранение в settings.json — с задержкой 0,5 с.
/// </summary>
public sealed class SettingsPanel
{
    static AppSettings S => AppSettings.Current;

    static readonly (string Icon, string Title)[] Pages =
    {
        ("\uE71D", "Функции"),
        ("\uE790", "Вид"),
        ("\uE707", "Положение"),
        ("\uE713", "Поведение"),
        ("\uE7B8", "Аддоны"),
        ("\uE712", "Ещё"),
    };

    readonly StackPanel root;
    readonly StackPanel tabs;
    readonly Action applied;
    readonly Action relayout;
    readonly DispatcherTimer saveTimer;
    readonly FontFamily icons;
    StackPanel? card;
    int groupId;
    int page;
    int stamp;
    List<AddonInfo>? catalog;
    bool catalogFailed;
    ActivityWidget? activityWidget;

    public SettingsPanel(StackPanel root, StackPanel tabs, Action applied, Action relayout)
    {
        this.relayout = relayout;
        this.root = root;
        this.tabs = tabs;
        this.applied = applied;
        icons = (FontFamily)Application.Current.FindResource("IconFont");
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

    /// <summary>Высота содержимого текущей страницы — остров подстраивается под неё (без пустого места).</summary>
    public double ContentHeight(double width)
    {
        root.Measure(new Size(width, double.PositiveInfinity));
        return root.DesiredSize.Height;
    }

    static Style Res(string key) => (Style)Application.Current.FindResource(key);
    static Brush Hex(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;

    // ───── вкладки ─────

    public void Build()
    {
        catalog = null;
        catalogFailed = false;
        BuildTabs();
        BuildPage(false);
    }

    void BuildTabs()
    {
        tabs.Children.Clear();
        for (int i = 0; i < Pages.Length; i++)
        {
            int idx = i;
            bool sel = i == page;

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var ic = new TextBlock
            {
                Text = Pages[i].Icon, FontFamily = icons, FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(ic);
            if (sel)
            {
                row.Children.Add(new TextBlock
                {
                    Text = Pages[i].Title, FontSize = 13, FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center
                });
            }

            var b = new Border
            {
                CornerRadius = new CornerRadius(15), Height = 30, MinWidth = 36,
                Padding = new Thickness(sel ? 12 : 10, 0, sel ? 14 : 10, 0),
                Margin = new Thickness(0, 0, 4, 0), Cursor = System.Windows.Input.Cursors.Hand,
                Child = row, Background = Brushes.Transparent, ToolTip = Pages[i].Title
            };
            if (sel) b.SetResourceReference(Border.BackgroundProperty, "TileOn");
            else ic.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");

            b.MouseEnter += (_, _) => { if (idx != page) b.Opacity = 0.7; };
            b.MouseLeave += (_, _) => b.Opacity = 1;
            b.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (idx == page) return;
                page = idx;
                BuildTabs();
                BuildPage(true);
                relayout();
            };
            tabs.Children.Add(b);
        }
    }

    void BuildPage(bool animate)
    {
        activityWidget?.Dispose();
        activityWidget = null;
        root.Children.Clear();
        card = null;
        groupId = 0;
        stamp++;

        switch (page)
        {
            case 0: PageFeatures(); break;
            case 1: PageLook(); break;
            case 2: PagePosition(); break;
            case 3: PageBehavior(); break;
            case 4: PageAddons(); break;
            default: PageMore(); break;
        }

        if (animate)
        {
            root.Opacity = 0;
            root.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    // ───── страницы ─────

    void PageFeatures()
    {
        Label("Что показывать в островке");
        var grid = new UniformGrid { Columns = 4 };
        Tile(grid, "\uE8D6", "Музыка", S.EnableMusic, v => S.EnableMusic = v);
        Tile(grid, "\uE7E7", "Уведомления", S.EnableNotifications, v => S.EnableNotifications = v);
        Tile(grid, "\uE83F", "Батарея", S.EnableBattery, v => S.EnableBattery = v);
        Tile(grid, "\uE772", "Устройства", S.EnableDevices, v => S.EnableDevices = v);
        Tile(grid, "\uE767", "Громкость", S.EnableVolume, v => S.EnableVolume = v);
        Tile(grid, "\uE706", "Яркость", S.EnableBrightness, v => S.EnableBrightness = v);
        Tile(grid, "\uE720", "Микрофон", S.EnableMic, v => S.EnableMic = v);
        Tile(grid, "\uE722", "Камера", S.EnableCamera, v => S.EnableCamera = v);
        Tile(grid, "\uE896", "Скачивания", S.EnableDownloads, v => S.EnableDownloads = v);
        root.Children.Add(grid);
        activityWidget = new ActivityWidget();
        root.Children.Add(activityWidget.View);
    }

    void PageLook()
    {
        Section("Оформление");
        Segment("Цвет акцента", new[] { "По обложке", "Свой цвет" }, S.AccentMode == "Custom" ? 1 : 0, i => { S.AccentMode = i == 1 ? "Custom" : "Album"; });
        var hexRow = new TextBox { Text = S.CustomAccentHex, Width = 100, Margin = new Thickness(12, 4, 0, 8), MaxLength = 7, Padding = new Thickness(8, 5, 8, 5) };
        hexRow.SetResourceReference(TextBox.ForegroundProperty, "Fg");
        hexRow.SetResourceReference(TextBox.BackgroundProperty, "Tile");
        hexRow.SetResourceReference(TextBox.BorderBrushProperty, "Rim");
        hexRow.ToolTip = "Цвет HEX, например #64D2FF";
        hexRow.LostFocus += (_, _) => { S.CustomAccentHex = hexRow.Text; Changed(); };
        root.Children.Add(hexRow);
        Segment("Тема", new[] { "Тёмная", "Светлая" }, S.LightTheme ? 1 : 0, i => S.LightTheme = i == 1);
        Segment("Стиль уведомлений", new[] { "Баннер", "Компактный", "Минимальный" },
            S.NotificationStyle switch { "Compact" => 1, "Minimal" => 2, _ => 0 },
            i => S.NotificationStyle = i switch { 1 => "Compact", 2 => "Minimal", _ => "Banner" });
        Toggle("Снег", "Снежинки поверх островка", S.EnableSnow, v => S.EnableSnow = v);
        SliderRow("Прозрачность", 40, 100, S.BackgroundOpacity * 100, v => (int)v + "%", v => S.BackgroundOpacity = v / 100, 1);
        SliderRow("Скорость анимаций", 0.5, 2.5, S.AnimationSpeed, v => v.ToString("0.0") + "×", v => S.AnimationSpeed = v, 0.1);

        Section("Размеры");
        SliderRow("Ширина островка", 110, 300, S.CompactWidth, v => (int)v + " px", v => S.CompactWidth = v, 2);
        SliderRow("Высота островка", 26, 56, S.CompactHeight, v => (int)v + " px", v => S.CompactHeight = v, 1);
        SliderRow("Ширина в раскрытом виде", 340, 560, S.ExpandedWidth, v => (int)v + " px", v => S.ExpandedWidth = v, 5);
    }

    void PagePosition()
    {
        Section("Монитор");
        var screens = WF.Screen.AllScreens;
        var labels = new string[screens.Length];
        int sel = 0;
        for (int i = 0; i < screens.Length; i++)
        {
            labels[i] = "Монитор " + (i + 1) + (screens[i].Primary ? " (основной)" : "");
            if (S.MonitorIndex == i || (S.MonitorIndex < 0 && screens[i].Primary)) sel = i;
        }
        Segment("Где показывать остров", labels, sel, i => S.MonitorIndex = screens[i].Primary ? -1 : i);

        Section("Смещение");
        SliderRow("Отступ сверху", 0, 80, S.OffsetY, v => (int)v + " px", v => S.OffsetY = v, 1);
        SliderRow("Сдвиг по горизонтали", -600, 600, S.OffsetX, v => (int)v + " px", v => S.OffsetX = v, 5);
    }

    void PageBehavior()
    {
        Section("Запуск и поведение");
        Toggle("Запускать вместе с Windows", null, StartupService.IsEnabled(), v => { S.RunAtStartup = v; StartupService.Set(v); });
        Toggle("Сворачивать раскрытый плеер", "Когда курсор ушёл с островка", S.AutoCollapse, v => S.AutoCollapse = v);
        Toggle("Прятать в полноэкранных играх и видео", null, S.HideInFullscreen, v => S.HideInFullscreen = v);
        Toggle("Прятать, когда нет событий", "Иначе капсула всегда на месте", S.HideWhenIdle, v => S.HideWhenIdle = v);

        Section("Уведомления");
        SliderRow("Время показа", 2, 15, S.NotificationSeconds, v => (int)v + " с", v => S.NotificationSeconds = (int)v, 1);
    }

    // ───── аддоны ─────

    async void PageAddons()
    {
        int my = stamp;
        Label("Каталог аддонов — устанавливаются одним нажатием");
        bool awaited = false;

        if (catalog == null && !catalogFailed)
        {
            var loading = new TextBlock { Text = "Загрузка каталога…", FontSize = 13, Margin = new Thickness(8, 6, 0, 0) };
            loading.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
            root.Children.Add(loading);
            var list = await AddonManager.Instance.FetchCatalogAsync();
            awaited = true;
            if (my != stamp) return;               // пользователь уже ушёл на другую вкладку
            if (list == null) catalogFailed = true; else catalog = list;
            root.Children.Remove(loading);
        }

        if (catalogFailed)
        {
            var msg = new TextBlock
            {
                Text = "Не удалось загрузить каталог. Проверьте интернет и что репозиторий публичный.",
                FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 6, 8, 12)
            };
            msg.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
            root.Children.Add(msg);
            var retry = new Button { Style = Res("PillBtn"), Content = "Повторить", Tag = Hex("#3A3A3C"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 0, 0) };
            retry.Click += (_, _) => { catalogFailed = false; catalog = null; BuildPage(false); };
            root.Children.Add(retry);
        }
        else if (catalog != null && catalog.Count == 0)
        {
            var msg = new TextBlock { Text = "В каталоге пока нет аддонов.", FontSize = 13, Margin = new Thickness(8, 6, 0, 0) };
            msg.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
            root.Children.Add(msg);
        }
        else if (catalog != null)
        {
            foreach (var a in catalog) root.Children.Add(AddonRow(a));
        }

        if (awaited) relayout();
    }

    Border AddonRow(AddonInfo a)
    {
        var mgr = AddonManager.Instance;
        bool installed = mgr.IsInstalled(a.Id);

        var g = new Grid { Margin = new Thickness(14, 12, 12, 12) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var ico = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        ico.SetResourceReference(Border.BackgroundProperty, "TileOn");
        ico.Child = new TextBlock { Text = a.Icon, FontSize = 19, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        g.Children.Add(ico);

        var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new TextBlock { Text = a.Name, FontSize = 14, FontWeight = FontWeights.Medium });
        var ver = new TextBlock { Text = "  v" + a.Version, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) };
        ver.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        head.Children.Add(ver);
        tx.Children.Add(head);
        var desc = new TextBlock { Text = a.Description, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        desc.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        tx.Children.Add(desc);
        var err = new TextBlock { FontSize = 11.5, Foreground = Hex("#FF6B6B"), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap };
        tx.Children.Add(err);
        Grid.SetColumn(tx, 1);
        g.Children.Add(tx);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (!installed)
        {
            var btn = new Button { Style = Res("PillBtn"), Content = "Установить", Tag = Hex("#4C5BD4") };
            btn.Click += async (_, _) =>
            {
                btn.IsEnabled = false;
                btn.Content = "…";
                string? e = await mgr.InstallAsync(a);
                if (e == null) { BuildPage(false); relayout(); return; }
                btn.IsEnabled = true;
                btn.Content = "Установить";
                err.Text = e;
                err.Visibility = Visibility.Visible;
            };
            right.Children.Add(btn);
        }
        else
        {
            var cb = new CheckBox { Style = Res("Toggle"), IsChecked = mgr.IsEnabled(a.Id), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            cb.Checked += (_, _) => mgr.SetEnabled(a.Id, true);
            cb.Unchecked += (_, _) => mgr.SetEnabled(a.Id, false);
            var del = new Button { Style = Res("PillBtn"), Content = "Удалить", Tag = Hex("#3A3A3C") };
            del.Click += (_, _) => { mgr.Remove(a.Id); BuildPage(false); relayout(); };
            right.Children.Add(cb);
            right.Children.Add(del);
        }
        Grid.SetColumn(right, 2);
        g.Children.Add(right);

        var row = new Border { CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 0, 8, 8), BorderThickness = new Thickness(1), Child = g };
        row.SetResourceReference(Border.BackgroundProperty, "Tile");
        row.SetResourceReference(Border.BorderBrushProperty, "Hair");
        return row;
    }

    void PageMore()
    {
        Label("Действия");
        Label("Версия приложения: v" + UpdateService.CurrentVersion);
        var check = new Button { Style = Res("PillBtn"), Content = "Проверить обновления", Tag = Hex("#4C5BD4"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 0, 8) };
        check.Click += async (_, _) => { check.IsEnabled = false; check.Content = "Проверка…"; var result = await UpdateService.CheckAsync(true); check.Content = result.Available ? "Обновление v" + result.Version + " найдено" : result.Message; check.IsEnabled = true; };
        root.Children.Add(check);
        Toggle("Показывать музыку в островке", "Можно снова включить здесь", S.ShowMusicInIsland, v =>
        {
            S.ShowMusicInIsland = v;
            if (v)
            {
                S.MusicHiddenUntil = DateTime.MinValue;
                if (App.Island?.CurrentMedia is { } current) App.Island.RefreshMedia(current);
            }
            else App.Island?.RemoveCard("music");
        });
        var grid = new UniformGrid { Columns = 3 };
        ActionTile(grid, "\uE7E7", "Проверить уведомление", () =>
        {
            App.Island?.CloseSettings();   // панель закрываем, иначе уведомление не будет видно
            App.Island?.PostTest();
        });
        ActionTile(grid, "\uE72C", "Сбросить настройки", () =>
        {
            bool startup = StartupService.IsEnabled();
            AppSettings.Current = new AppSettings { RunAtStartup = startup };
            Changed();
            Build();
        });
        ActionTile(grid, "\uE7E8", "Выйти из приложения", () => ((App)Application.Current).ExitApp());
        root.Children.Add(grid);
    }

    // ───── элементы ─────

    void Label(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(6, 4, 0, 8) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        root.Children.Add(t);
    }

    void Section(string title)
    {
        var t = new TextBlock
        {
            Text = title.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(8, root.Children.Count == 0 ? 4 : 16, 0, 7)
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        root.Children.Add(t);

        card = new StackPanel();
        var b = new Border { CornerRadius = new CornerRadius(16), Child = card, BorderThickness = new Thickness(1) };
        b.SetResourceReference(Border.BackgroundProperty, "Tile");
        b.SetResourceReference(Border.BorderBrushProperty, "Hair");
        root.Children.Add(b);
    }

    Border MakeTile(string glyph, string title, out TextBlock icon, out TextBlock name, out Border dot)
    {
        icon = new TextBlock
        {
            Text = glyph, FontFamily = icons, FontSize = 21,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        name = new TextBlock
        {
            Text = title, FontSize = 12.5, FontWeight = FontWeights.Medium, Margin = new Thickness(0, 9, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };
        var sp = new StackPanel { Margin = new Thickness(8, 17, 8, 15), VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(icon);
        sp.Children.Add(name);

        dot = new Border
        {
            Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 9, 9, 0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top
        };
        dot.SetResourceReference(Border.BackgroundProperty, "Accent");

        var grid = new Grid();
        grid.Children.Add(sp);
        grid.Children.Add(dot);

        var tile = new Border
        {
            CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 0, 8, 8), BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand, Child = grid
        };
        tile.SetResourceReference(Border.BackgroundProperty, "Tile");
        tile.SetResourceReference(Border.BorderBrushProperty, "Hair");
        return tile;
    }

    void Tile(UniformGrid grid, string glyph, string title, bool value, Action<bool> set)
    {
        bool on = value;
        var tile = MakeTile(glyph, title, out var icon, out var name, out var dot);
        void Paint()
        {
            tile.SetResourceReference(Border.BackgroundProperty, on ? "TileOn" : "Tile");
            icon.SetResourceReference(TextBlock.ForegroundProperty, on ? "Accent" : "FgDim");
            name.SetResourceReference(TextBlock.ForegroundProperty, on ? "Fg" : "FgDim");
            dot.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }
        Paint();
        tile.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            on = !on;
            set(on);
            Paint();
            Changed();
        };
        grid.Children.Add(tile);
    }

    void ActionTile(UniformGrid grid, string glyph, string title, Action run)
    {
        var tile = MakeTile(glyph, title, out var icon, out var name, out var dot);
        dot.Visibility = Visibility.Collapsed;
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        name.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        tile.MouseEnter += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "TileOn");
        tile.MouseLeave += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "Tile");
        tile.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
        grid.Children.Add(tile);
    }

    void AddRow(UIElement row)
    {
        if (card == null) Section("");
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
