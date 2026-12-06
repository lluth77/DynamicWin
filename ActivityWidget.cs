using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace DynamicIsland;

/// <summary>Separate companion panel shown while the island settings are open.</summary>
public sealed class ActivityWindow : Window
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly StackPanel content = new();
    readonly TextBlock cpu = new(), ram = new(), battery = new(), brightness = new(), summary = new();
    readonly Button systemTab, downloadsTab;
    IReadOnlyList<DownloadInfo> downloads = Array.Empty<DownloadInfo>();
    bool showDownloads;
    bool dragging;
    Point dragPoint;
    readonly Stopwatch cpuClock = Stopwatch.StartNew();
    long previousCpu;
    readonly Dictionary<string, StackPanel> deviceLists = new();

    [StructLayout(LayoutKind.Sequential)]
    struct FILETIME { public uint Low, High; public long Value => ((long)High << 32) | Low; }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);
    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX memory);

    public ActivityWindow()
    {
        Width = 340; Height = 500; MinWidth = 320; MinHeight = 380;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var shell = new Border { CornerRadius = new CornerRadius(30), BorderThickness = new Thickness(1), Padding = new Thickness(7), ClipToBounds = true };
        shell.SetResourceReference(Border.BackgroundProperty, "IslandBg");
        shell.SetResourceReference(Border.BorderBrushProperty, "Rim");
        shell.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 28, ShadowDepth = 5, Opacity = .38, Color = Colors.Black };

        var root = new DockPanel();
        var headerShell = new Border { CornerRadius = new CornerRadius(24), Padding = new Thickness(13, 10, 10, 10), Margin = new Thickness(2, 2, 2, 10), Cursor = Cursors.SizeAll };
        headerShell.SetResourceReference(Border.BackgroundProperty, "Tile");
        headerShell.SetResourceReference(Border.BorderBrushProperty, "Hair");
        headerShell.BorderThickness = new Thickness(1);
        var header = new Grid { Cursor = Cursors.SizeAll };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleStack = new StackPanel();
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var liveDot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 8, 0), Background = new SolidColorBrush(Color.FromRgb(48, 209, 88)) };
        titleRow.Children.Add(liveDot);
        titleRow.Children.Add(new TextBlock { Text = "DYNAMIC ISLAND", FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, LetterSpacing = 0.7 });
        titleStack.Children.Add(titleRow);
        summary.Text = "Состояние системы";
        summary.FontSize = 10.5; summary.Margin = new Thickness(0, 3, 0, 0);
        summary.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        titleStack.Children.Add(summary);
        header.Children.Add(titleStack);
        var close = new Button { Content = "×", FontSize = 18, Width = 30, Height = 28, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        close.SetResourceReference(Control.ForegroundProperty, "FgDim");
        close.Click += (_, _) => Hide();
        Grid.SetColumn(close, 1); header.Children.Add(close);
        header.MouseLeftButtonDown += (_, e) => { if (e.ChangedButton == MouseButton.Left) { dragging = true; dragPoint = e.GetPosition(this); header.CaptureMouse(); } };
        header.MouseMove += (_, e) => { if (dragging) { Point p = e.GetPosition(this); Left += p.X - dragPoint.X; Top += p.Y - dragPoint.Y; } };
        header.MouseLeftButtonUp += (_, _) => { dragging = false; header.ReleaseMouseCapture(); };
        headerShell.Child = header;
        DockPanel.SetDock(headerShell, Dock.Top); root.Children.Add(headerShell);

        var tabs = new Grid { Margin = new Thickness(5, 0, 5, 10), Height = 36 };
        tabs.ColumnDefinitions.Add(new ColumnDefinition()); tabs.ColumnDefinitions.Add(new ColumnDefinition());
        systemTab = TabButton("Система", false);
        downloadsTab = TabButton("Загрузки", true);
        systemTab.Click += (_, _) => { showDownloads = false; BuildContent(); };
        downloadsTab.Click += (_, _) => { showDownloads = true; BuildContent(); };
        tabs.Children.Add(systemTab); Grid.SetColumn(downloadsTab, 1); tabs.Children.Add(downloadsTab);
        DockPanel.SetDock(tabs, Dock.Top); root.Children.Add(tabs);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(5, 0, 3, 7) };
        scroll.Content = content;
        root.Children.Add(scroll);
        shell.Child = root;
        Content = shell;

        previousCpu = GetCpuTimes();
        try { SetDownloads(App.Downloads?.GetActiveDownloads() ?? Array.Empty<DownloadInfo>()); } catch { }
        timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => { Refresh(); timer.Start(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) { timer.Start(); Refresh(); } else timer.Stop(); };
        Closed += (_, _) => timer.Stop();
        BuildContent();
    }

    Button TabButton(string label, bool selected)
    {
        var b = new Button { Content = label, FontSize = 12, FontWeight = FontWeights.SemiBold, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(2), BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
        b.SetResourceReference(Control.ForegroundProperty, "Fg");
        b.SetResourceReference(Control.BackgroundProperty, selected ? "TileOn" : "Tile");
        b.SetResourceReference(Control.BorderBrushProperty, "Rim");
        return b;
    }

    static TextBlock Text(string value, double size = 12, bool bold = false)
    {
        var t = new TextBlock { Text = value, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        return t;
    }

    Border Card(UIElement child)
    {
        var b = new Border { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Padding = new Thickness(13), Margin = new Thickness(0, 0, 0, 9), Child = child };
        b.SetResourceReference(Border.BackgroundProperty, "Tile");
        b.SetResourceReference(Border.BorderBrushProperty, "Hair");
        return b;
    }

    void BuildContent()
    {
        content.Children.Clear();
        systemTab.SetResourceReference(Control.BackgroundProperty, showDownloads ? "Tile" : "TileOn");
        downloadsTab.SetResourceReference(Control.BackgroundProperty, showDownloads ? "TileOn" : "Tile");
        if (showDownloads) BuildDownloads(); else BuildSystem();
    }

    void BuildSystem()
    {
        content.Children.Add(Text("Показатели компьютера", 11, true));
        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 8, 0, 12) };
        grid.Children.Add(Metric("Процессор", cpu));
        grid.Children.Add(Metric("Оперативная память", ram));
        grid.Children.Add(Metric("Батарея", battery));
        grid.Children.Add(Metric("Яркость экрана", brightness));
        content.Children.Add(grid);
        content.Children.Add(Text("Подключённые устройства", 11, true));
        AddDeviceSection("Bluetooth", "Bluetooth");
        AddDeviceSection("USB и накопители", "USB");
        AddDeviceSection("Камеры", "Camera");
        AddDeviceSection("Аудиоустройства", "Audio");
        content.Children.Add(Text("Конфиденциальность", 11, true));
        content.Children.Add(Card(Text("Активность камеры и микрофона определяется системными механизмами Windows. Приложение не подменяет эти данные предположениями.", 11)));
    }

    Border Metric(string label, TextBlock value)
    {
        var stack = new StackPanel();
        var l = Text(label, 10);
        l.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        stack.Children.Add(l); stack.Children.Add(value);
        return Card(stack);
    }

    void AddDeviceSection(string label, string key)
    {
        var outer = new StackPanel { Margin = new Thickness(0, 5, 0, 7) };
        var button = new Button { Content = label + "   ＋", HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 9, 10, 9), BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
        button.SetResourceReference(Control.ForegroundProperty, "Fg");
        button.SetResourceReference(Control.BackgroundProperty, "Tile");
        button.SetResourceReference(Control.BorderBrushProperty, "Hair");
        var list = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(10, 4, 4, 4) };
        button.Click += async (_, _) =>
        {
            bool open = list.Visibility != Visibility.Visible;
            list.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            button.Content = label + (open ? "   −" : "   ＋");
            if (!open || list.Children.Count > 0) return;
            list.Children.Add(Muted("Поиск…"));
            try
            {
                IReadOnlyList<Windows.Devices.Enumeration.DeviceInformation> found = key switch
                {
                    "Bluetooth" => await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(Windows.Devices.Bluetooth.BluetoothDevice.GetDeviceSelectorFromConnectionStatus(Windows.Devices.Bluetooth.BluetoothConnectionStatus.Connected)),
                    "USB" => await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(Windows.Devices.Enumeration.DeviceClass.PortableStorageDevice),
                    "Camera" => await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(Windows.Devices.Enumeration.DeviceClass.VideoCapture),
                    _ => await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(Windows.Devices.Enumeration.DeviceClass.AudioRender)
                };
                list.Children.Clear();
                if (found.Count == 0) list.Children.Add(Muted("Подключённых устройств не найдено"));
                foreach (var item in found) list.Children.Add(Muted("•  " + item.Name));
            }
            catch (Exception ex) { list.Children.Clear(); list.Children.Add(Muted("Список недоступен: " + ex.Message)); }
        };
        outer.Children.Add(button); outer.Children.Add(list);
        content.Children.Add(Card(outer));
    }

    void BuildDownloads()
    {
        content.Children.Add(Text("Активные загрузки", 11, true));
        if (downloads.Count == 0)
        {
            content.Children.Add(Card(Text("Сейчас активных загрузок не обнаружено.", 12)));
            content.Children.Add(Muted("Отслеживаются временные файлы загрузок в папках «Загрузки», «Рабочий стол», «Документы» и Temp. Не все программы сообщают Windows свой процент или источник.", 10.5));
            return;
        }
        foreach (var d in downloads)
        {
            var stack = new StackPanel();
            stack.Children.Add(Text(d.FileName, 12, true));
            var app = Muted(d.App + "  ·  " + FormatBytes(d.Bytes));
            stack.Children.Add(app);
            if (!string.IsNullOrWhiteSpace(d.SourceUrl) && Uri.TryCreate(d.SourceUrl, UriKind.Absolute, out var sourceUri))
                stack.Children.Add(Muted("Источник: " + sourceUri.Host));
            if (!string.IsNullOrWhiteSpace(d.Path))
                stack.Children.Add(Muted("Папка: " + (Path.GetDirectoryName(d.Path) ?? d.Path)));
            var rate = d.BytesPerSecond > 0 ? FormatBytes(d.BytesPerSecond) + "/с" : "Скорость измеряется…";
            stack.Children.Add(Muted(rate + (d.TotalBytes.HasValue ? "  ·  " + (100.0 * d.Bytes / Math.Max(1, d.TotalBytes.Value)).ToString("0") + "%" : "  ·  размер целиком неизвестен")));
            if (d.TotalBytes.HasValue && d.BytesPerSecond > 0 && d.TotalBytes.Value > d.Bytes)
                stack.Children.Add(Muted("Осталось примерно " + TimeSpan.FromSeconds((d.TotalBytes.Value - d.Bytes) / (double)d.BytesPerSecond).ToString(@"m\:ss")));
            else stack.Children.Add(Muted("Оставшееся время недоступно от источника"));
            content.Children.Add(Card(stack));
        }
    }

    TextBlock Muted(string value, double size = 11)
    {
        var t = Text(value, size);
        t.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        return t;
    }

    void Refresh()
    {
        try
        {
            var now = GetCpuTimes();
            var old = previousCpu;
            previousCpu = now;
            double elapsed = Math.Max(.1, cpuClock.Elapsed.TotalSeconds);
            cpuClock.Restart();
            double percent = Math.Clamp((now - old) / (elapsed * 10_000_000.0 * Environment.ProcessorCount) * 100.0, 0, 100);
            cpu.Text = percent.ToString("0") + "%";
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            ram.Text = GlobalMemoryStatusEx(ref m) ? m.dwMemoryLoad + "%" : "Недоступно";
            if (BatteryService.HasBattery)
            {
                var ps = WF.SystemInformation.PowerStatus;
                battery.Text = Math.Round(ps.BatteryLifePercent * 100) + "%" + (ps.PowerLineStatus == WF.PowerLineStatus.Online ? " · зарядка" : "");
            }
            else battery.Text = "Нет батареи";
            brightness.Text = App.Bright.Get() is int b ? b + "%" : "Недоступно";
            summary.Text = downloads.Count == 0 ? "Состояние системы обновляется" : "Активных загрузок: " + downloads.Count;
            if (showDownloads) BuildContent();
        }
        catch (Exception ex) { Log.Write("activity window refresh: " + ex.Message); }
    }

    long GetCpuTimes()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        return kernel.Value + user.Value - idle.Value;
    }

    public void SetDownloads(IReadOnlyList<DownloadInfo> value)
    {
        downloads = value ?? Array.Empty<DownloadInfo>();
        if (IsVisible && showDownloads) BuildContent();
        summary.Text = downloads.Count == 0 ? "Состояние системы" : "Активных загрузок: " + downloads.Count;
    }

    static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return (bytes / 1024d / 1024 / 1024).ToString("0.0") + " ГБ";
        if (bytes >= 1024 * 1024) return (bytes / 1024d / 1024).ToString("0.0") + " МБ";
        return Math.Max(0, bytes / 1024) + " КБ";
    }
}
