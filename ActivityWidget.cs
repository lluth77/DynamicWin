using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Interop;
using Microsoft.Win32;
using WF = System.Windows.Forms;
using Windows.Devices.Enumeration;
using Windows.Devices.Bluetooth;

namespace DynamicIsland;

/// <summary>
/// Live system activity card used only on the Functions settings page.
/// Expandable sections stay in normal layout flow, so they never overlap.
/// </summary>
public sealed class ActivityWidget : IDisposable
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly TextBlock cpuValue = MetricValue();
    readonly TextBlock ramValue = MetricValue();
    readonly TextBlock batteryValue = MetricValue();
    readonly TextBlock brightnessValue = MetricValue();
    readonly TextBlock privacyValue = MetricValue();
    readonly TextBlock status = new() { FontSize = 11, Margin = new Thickness(0, 3, 0, 0) };
    readonly StackPanel sections = new();
    readonly TranslateTransform drag = new();
    readonly Stopwatch cpuClock = Stopwatch.StartNew();
    TimeSpan previousCpu;
    bool detailsOpen;
    bool disposed;
    bool dragging;
    Point dragStart;
    double startX, startY;
    readonly Border card;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    public FrameworkElement View => card;

    public ActivityWidget()
    {
        var header = new Grid { Margin = new Thickness(14, 12, 12, 8), Cursor = Cursors.SizeAll };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var heading = new StackPanel();
        heading.Children.Add(new TextBlock { Text = "АКТИВНОСТЬ СИСТЕМЫ", FontSize = 11, FontWeight = FontWeights.SemiBold });
        heading.Children.Add(status);
        heading.Children.Add(new TextBlock { Text = "Зажми здесь, чтобы переместить", FontSize = 10, Margin = new Thickness(0, 3, 0, 0), Opacity = .55 });
        header.Children.Add(heading);
        var expand = new Button { Content = "Подробнее  ﹀", Padding = new Thickness(10, 5, 10, 5), FontSize = 11, MinWidth = 94, VerticalAlignment = VerticalAlignment.Center };
        StyleButton(expand);
        Grid.SetColumn(expand, 1);
        header.Children.Add(expand);

        var metrics = new UniformGrid { Columns = 2, Margin = new Thickness(12, 0, 12, 10) };
        metrics.Children.Add(Metric("Процессор", cpuValue));
        metrics.Children.Add(Metric("ОЗУ", ramValue));
        metrics.Children.Add(Metric("Батарея", batteryValue));
        metrics.Children.Add(Metric("Яркость", brightnessValue));

        var details = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(12, 0, 12, 12) };
        details.Children.Add(new Border { Height = 1, Margin = new Thickness(2, 2, 2, 8), Background = Brush("Rim") });
        details.Children.Add(new TextBlock { Text = "УСТРОЙСТВА И КОНФИДЕНЦИАЛЬНОСТЬ", FontSize = 10, FontWeight = FontWeights.SemiBold, Margin = new Thickness(3, 2, 0, 7), Foreground = Brush("FgDim") });
        details.Children.Add(Section("Bluetooth", "\uE702", "Bluetooth"));
        details.Children.Add(Section("USB и накопители", "\uE88E", "Storage"));
        details.Children.Add(Section("Камера и микрофон", "\uE720", "Privacy"));
        details.Children.Add(privacyValue);
        details.Children.Add(new TextBlock { Text = "Индикатор использования камеры и микрофона Windows остаётся главным источником сведений о доступе приложений.", FontSize = 10.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 5, 3, 2), Foreground = Brush("FgDim") });

        var body = new StackPanel();
        body.Children.Add(header);
        body.Children.Add(metrics);
        body.Children.Add(details);
        card = new Border { CornerRadius = new CornerRadius(17), BorderThickness = new Thickness(1), Margin = new Thickness(0, 12, 8, 8), Child = body, RenderTransform = drag, RenderTransformOrigin = new Point(.5, .5) };
        card.SetResourceReference(Border.BackgroundProperty, "Tile");
        card.SetResourceReference(Border.BorderBrushProperty, "Hair");

        expand.Click += (_, _) =>
        {
            detailsOpen = !detailsOpen;
            details.Visibility = detailsOpen ? Visibility.Visible : Visibility.Collapsed;
            expand.Content = detailsOpen ? "Свернуть  ︿" : "Подробнее  ﹀";
        };
        header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left || e.OriginalSource is Button) return;
            dragging = true;
            dragStart = e.GetPosition(card);
            startX = drag.X; startY = drag.Y;
            header.CaptureMouse();
            e.Handled = true;
        };
        header.MouseMove += (_, e) =>
        {
            if (!dragging) return;
            Point p = e.GetPosition(card);
            drag.X = Math.Clamp(startX + p.X - dragStart.X, -55, 55);
            drag.Y = Math.Clamp(startY + p.Y - dragStart.Y, -65, 65);
        };
        header.MouseLeftButtonUp += (_, _) => { dragging = false; header.ReleaseMouseCapture(); };

        previousCpu = Process.GetCurrentProcess().TotalProcessorTime;
        timer.Tick += (_, _) => RefreshMetrics();
        RefreshMetrics();
        timer.Start();
    }

    static TextBlock MetricValue() => new() { Text = "—", FontSize = 16, FontWeight = FontWeights.SemiBold };
    static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);
    static Border Metric(string title, TextBlock value)
    {
        var box = new Border { CornerRadius = new CornerRadius(11), Margin = new Thickness(3), Padding = new Thickness(10, 8, 8, 8) };
        box.SetResourceReference(Border.BackgroundProperty, "TileOn");
        var stack = new StackPanel();
        var label = new TextBlock { Text = title, FontSize = 10.5, Foreground = Brush("FgDim") };
        stack.Children.Add(label);
        stack.Children.Add(value);
        box.Child = stack;
        return box;
    }

    static void StyleButton(Button b)
    {
        b.Background = Brush("TileOn");
        b.Foreground = Brush("Fg");
        b.BorderBrush = Brush("Rim");
        b.BorderThickness = new Thickness(1);
        b.Cursor = Cursors.Hand;
    }

    UIElement Section(string title, string glyph, string kind)
    {
        var outer = new StackPanel { Margin = new Thickness(0, 2, 0, 4) };
        var button = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(9, 8, 9, 8), Margin = new Thickness(0, 2, 0, 2) };
        StyleButton(button);
        var line = new DockPanel();
        var name = new TextBlock { Text = glyph + "   " + title, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(name, Dock.Left);
        line.Children.Add(name);
        var chevron = new TextBlock { Text = "＋", FontSize = 14, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(chevron, Dock.Right);
        line.Children.Add(chevron);
        button.Content = line;
        var list = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(8, 0, 4, 7) };
        var loading = false;
        button.Click += async (_, _) =>
        {
            bool open = list.Visibility != Visibility.Visible;
            list.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            chevron.Text = open ? "−" : "＋";
            if (!open || loading || list.Children.Count > 0) return;
            loading = true;
            list.Children.Add(Muted("Поиск устройств…"));
            try
            {
                if (kind == "Bluetooth")
                {
                    var found = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
                    list.Children.Clear();
                    if (found.Count == 0) list.Children.Add(Muted("Подключённых Bluetooth-устройств нет"));
                    foreach (var device in found) list.Children.Add(DeviceRow(device.Name, "Bluetooth"));
                }
                else if (kind == "Storage")
                {
                    var found = await DeviceInformation.FindAllAsync(DeviceClass.PortableStorageDevice);
                    list.Children.Clear();
                    if (found.Count == 0) list.Children.Add(Muted("USB-накопители не обнаружены"));
                    foreach (var device in found) list.Children.Add(DeviceRow(device.Name, "Накопитель"));
                }
                else
                {
                    list.Children.Clear();
                    list.Children.Add(Muted("Использование камеры и микрофона отображается системными индикаторами Windows"));
                }
            }
            catch (Exception ex)
            {
                list.Children.Clear();
                list.Children.Add(Muted("Не удалось получить список: " + ex.Message));
            }
            finally { loading = false; }
        };
        outer.Children.Add(button);
        outer.Children.Add(list);
        return outer;
    }

    static UIElement DeviceRow(string name, string type)
    {
        var row = new TextBlock { Text = "•  " + (string.IsNullOrWhiteSpace(name) ? type : name), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(5, 4, 5, 4) };
        row.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        return row;
    }

    static TextBlock Muted(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(5, 5, 5, 5) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "FgDim");
        return t;
    }

    void RefreshMetrics()
    {
        if (disposed) return;
        try
        {
            var process = Process.GetCurrentProcess();
            TimeSpan cpu = process.TotalProcessorTime;
            double elapsed = Math.Max(.001, cpuClock.Elapsed.TotalSeconds);
            double usage = Math.Clamp((cpu - previousCpu).TotalSeconds / elapsed / Environment.ProcessorCount * 100, 0, 100);
            previousCpu = cpu;
            cpuClock.Restart();
            cpuValue.Text = usage.ToString("0") + "%";

            var memory = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            ramValue.Text = GlobalMemoryStatusEx(ref memory) && memory.ullTotalPhys > 0
                ? ((memory.ullTotalPhys - memory.ullAvailPhys) * 100.0 / memory.ullTotalPhys).ToString("0") + "%"
                : "Недоступно";

            if (BatteryService.HasBattery)
            {
                var ps = WF.SystemInformation.PowerStatus;
                int percent = (int)Math.Round(ps.BatteryLifePercent * 100);
                batteryValue.Text = percent + "%" + (ps.PowerLineStatus == WF.PowerLineStatus.Online ? " · зарядка" : "");
            }
            else batteryValue.Text = "Нет батареи";

            using var search = new System.Management.ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            var item = search.Get().Cast<System.Management.ManagementBaseObject>().FirstOrDefault();
            brightnessValue.Text = item == null ? "Недоступно" : Convert.ToInt32(item["CurrentBrightness"]) + "%";
            privacyValue.Text = "Системный индикатор Windows";
            status.Text = "Обновление данных каждые 2 секунды";
        }
        catch (Exception ex) { status.Text = "Часть данных недоступна"; Log.Write("activity widget: " + ex.Message); }
    }

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
    }
}
