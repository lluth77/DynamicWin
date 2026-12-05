using System;
using D = System.Drawing;
using WF = System.Windows.Forms;

namespace DynamicIsland;

/// <summary>Иконка в системном трее + тёмное контекстное меню.</summary>
public sealed class Tray : IDisposable
{
    readonly WF.NotifyIcon ni;
    readonly WF.ToolStripMenuItem startupItem, hideItem;
    readonly D.Icon icon;

    public Tray(Action openSettings, Action toggleIsland, Action test, Action exit)
    {
        icon = MakeIcon();
        var menu = new WF.ContextMenuStrip
        {
            ShowImageMargin = false,
            BackColor = D.Color.FromArgb(30, 30, 32),
            ForeColor = D.Color.White,
            Renderer = new WF.ToolStripProfessionalRenderer(new DarkColors())
        };
        menu.Items.Add("Настройки", null, (_, _) => openSettings());
        hideItem = new WF.ToolStripMenuItem("Скрыть остров", null, (_, _) => toggleIsland());
        menu.Items.Add(hideItem);
        menu.Items.Add("Проверить уведомление", null, (_, _) => test());
        startupItem = new WF.ToolStripMenuItem("", null, (_, _) =>
        {
            bool on = !StartupService.IsEnabled();
            StartupService.Set(on);
            AppSettings.Current.RunAtStartup = on;
            AppSettings.Current.Save();
        });
        menu.Items.Add(startupItem);
        menu.Items.Add(new WF.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => exit());
        menu.Opening += (_, _) =>
        {
            startupItem.Text = StartupService.IsEnabled() ? "Автозапуск: включён" : "Автозапуск: выключен";
            hideItem.Text = (App.Island?.UserHidden ?? false) ? "Показать остров" : "Скрыть остров";
        };

        ni = new WF.NotifyIcon { Icon = icon, Text = "Dynamic Island", Visible = true, ContextMenuStrip = menu };
        ni.DoubleClick += (_, _) => openSettings();
    }

    static D.Icon MakeIcon()
    {
        using var bmp = new D.Bitmap(32, 32);
        using (var g = D.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = D.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(D.Color.Transparent);
            using var path = new D.Drawing2D.GraphicsPath();
            float x = 2, y = 9, w = 28, h = 14, r = h;
            path.AddArc(x, y, r, r, 90, 180);
            path.AddArc(x + w - r, y, r, r, 270, 180);
            path.CloseFigure();
            using var fill = new D.SolidBrush(D.Color.FromArgb(18, 18, 20));
            using var pen = new D.Pen(D.Color.White, 2f);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }
        return D.Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        ni.Visible = false;
        ni.Dispose();
    }

    sealed class DarkColors : WF.ProfessionalColorTable
    {
        public override D.Color ToolStripDropDownBackground => D.Color.FromArgb(30, 30, 32);
        public override D.Color MenuItemSelected => D.Color.FromArgb(60, 60, 64);
        public override D.Color MenuItemSelectedGradientBegin => D.Color.FromArgb(60, 60, 64);
        public override D.Color MenuItemSelectedGradientEnd => D.Color.FromArgb(60, 60, 64);
        public override D.Color MenuItemBorder => D.Color.FromArgb(60, 60, 64);
        public override D.Color MenuBorder => D.Color.FromArgb(70, 70, 74);
        public override D.Color SeparatorDark => D.Color.FromArgb(70, 70, 74);
        public override D.Color SeparatorLight => D.Color.FromArgb(70, 70, 74);
        public override D.Color ImageMarginGradientBegin => D.Color.FromArgb(30, 30, 32);
        public override D.Color ImageMarginGradientMiddle => D.Color.FromArgb(30, 30, 32);
        public override D.Color ImageMarginGradientEnd => D.Color.FromArgb(30, 30, 32);
    }
}
