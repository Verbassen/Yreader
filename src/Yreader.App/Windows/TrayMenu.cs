using System.Drawing;
using System.Drawing.Drawing2D;
using Yreader.App.Models;
using Forms = System.Windows.Forms;
using Size = System.Drawing.Size;
using SystemColors = System.Drawing.SystemColors;

namespace Yreader.App.Windows;

public sealed class TrayMenu : Forms.ContextMenuStrip
{
    private enum Symbol { Show, Restore, Pointer, Pause, Match, Guide, Exit }

    private readonly Forms.ToolStripMenuItem _disableClickThrough;
    private readonly Forms.ToolStripMenuItem _pauseReading;
    private Bitmap? _logo;

    public TrayMenu(Func<Task> showReader, Action disableClickThrough, Func<Task> openGuide, Action exit,
        Func<Task> matchFont, Func<Task> restoreReading, Action pauseReading)
    {
        // NotifyIcon can reposition its popup at the work-area edge. A separate system
        // shadow may then remain at the original location. Keep all painting in our HWND.
        DropShadowEnabled = false;

        Forms.ToolStripMenuItem Add(Symbol symbol, string label, EventHandler handler)
        {
            var item = new Forms.ToolStripMenuItem(label, null, handler) { Tag = symbol };
            Items.Add(item);
            return item;
        }

        Add(Symbol.Show, "显示 Yreader Match", async (_, _) => await showReader());
        Add(Symbol.Restore, "恢复正常阅读", async (_, _) => await restoreReading());
        _disableClickThrough = Add(Symbol.Pointer, "关闭点击穿透", (_, _) => disableClickThrough());
        _pauseReading = Add(Symbol.Pause, "暂停自动阅读", (_, _) => pauseReading());
        Items.Add(new Forms.ToolStripSeparator());
        Add(Symbol.Match, "截图匹配排版", async (_, _) => await matchFont());
        Add(Symbol.Guide, "操作指南", async (_, _) => await openGuide());
        Items.Add(new Forms.ToolStripSeparator());
        Add(Symbol.Exit, "退出", (_, _) => exit());
    }

    public void SetLogo(Icon icon)
    {
        _logo?.Dispose();
        Items[0].Image = _logo = icon.ToBitmap();
        UpdateMetrics();
    }

    public void ApplyState(ReaderThemePalette palette, bool clickThrough, bool autoReading)
    {
        _disableClickThrough.Enabled = clickThrough;
        _pauseReading.Enabled = autoReading;
        BackColor = Forms.SystemInformation.HighContrast ? SystemColors.Menu : Parse(palette.Surface);
        ForeColor = Forms.SystemInformation.HighContrast ? SystemColors.MenuText : Parse(palette.PrimaryText);
        if (Renderer is not MenuRenderer renderer || !renderer.Matches(palette))
            Renderer = new MenuRenderer(palette);
    }

    // Reserve the icon column and let WinForms measure text and position the popup before it is shown.
    private void UpdateMetrics()
    {
        ImageScalingSize = LogicalToDeviceUnits(new Size(33, 18));
        var padding = LogicalToDeviceUnits(7);
        var inset = LogicalToDeviceUnits(4);
        foreach (Forms.ToolStripItem item in Items)
        {
            if (item is Forms.ToolStripSeparator)
            {
                item.AutoSize = false;
                item.Height = LogicalToDeviceUnits(9);
                continue;
            }

            item.Padding = new Forms.Padding(0, padding, 0, padding);
            item.Margin = new Forms.Padding(0, item.Tag is Symbol.Show ? inset : 0, 0, item.Tag is Symbol.Exit ? inset : 0);
        }
    }

    protected override void RescaleConstantsForDpi(int oldDpi, int newDpi)
    {
        base.RescaleConstantsForDpi(oldDpi, newDpi);
        UpdateMetrics();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _logo?.Dispose();
        base.Dispose(disposing);
    }

    private static Color Parse(string value) => ColorTranslator.FromHtml("#" + value[^6..]);

    private sealed class MenuRenderer(ReaderThemePalette palette) : Forms.ToolStripRenderer
    {
        private readonly bool _highContrast = Forms.SystemInformation.HighContrast;
        public bool Matches(ReaderThemePalette current) =>
            palette == current && _highContrast == Forms.SystemInformation.HighContrast;

        private readonly Color _border = Forms.SystemInformation.HighContrast ? SystemColors.MenuText : Parse(palette.Border);
        private readonly Color _selection = Forms.SystemInformation.HighContrast ? SystemColors.Highlight : Parse(palette.Tint);
        private readonly Color _muted = Forms.SystemInformation.HighContrast ? SystemColors.GrayText : DisabledText(palette);
        private readonly Color _accent = Forms.SystemInformation.HighContrast ? SystemColors.MenuText : Parse(palette.Action);

        private static Color DisabledText(ReaderThemePalette palette)
        {
            var text = Parse(palette.PrimaryText);
            var surface = Parse(palette.Surface);
            static int Blend(int ink, int paper) => (ink * 3 + paper * 2) / 5;
            return Color.FromArgb(Blend(text.R, surface.R), Blend(text.G, surface.G), Blend(text.B, surface.B));
        }

        protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e) =>
            e.Graphics.Clear(e.ToolStrip.BackColor);

        protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(_border);
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(_border);
            var inset = e.ToolStrip!.LogicalToDeviceUnits(12);
            e.Graphics.DrawLine(pen, inset, e.Item.Height / 2, e.Item.Width - inset, e.Item.Height / 2);
        }

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Enabled || !e.Item.Selected) return;
            var inset = e.ToolStrip!.LogicalToDeviceUnits(5);
            using var brush = new SolidBrush(_selection);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.FillRoundedRectangle(brush, new Rectangle(inset, 0, e.Item.Width - inset * 2, e.Item.Height),
                new Size(inset, inset));
        }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            var item = e.Item;
            var menu = e.ToolStrip!;
            var selected = item.Enabled && item.Selected;
            var color = !item.Enabled ? _muted : !selected ? menu.ForeColor :
                Forms.SystemInformation.HighContrast ? SystemColors.HighlightText :
                item.Tag is Symbol.Exit ? Parse(palette.Warning) : _accent;
            var left = menu.LogicalToDeviceUnits(42);
            var bounds = new Rectangle(left, 0, item.Width - left, item.Height);
            Forms.TextRenderer.DrawText(e.Graphics, item.Text, item.Font, bounds, color, Forms.TextFormatFlags.VerticalCenter |
                Forms.TextFormatFlags.SingleLine | Forms.TextFormatFlags.NoPadding | Forms.TextFormatFlags.NoPrefix);
            if (item.Tag is Symbol symbol && symbol != Symbol.Show)
                DrawSymbol(e.Graphics, symbol, item.Enabled && !selected ? _accent : color, item.Height, menu.DeviceDpi);
        }

        protected override void OnRenderItemImage(Forms.ToolStripItemImageRenderEventArgs e)
        {
            var size = e.ToolStrip!.LogicalToDeviceUnits(18);
            e.Graphics.DrawImage(e.Image!, e.ToolStrip.LogicalToDeviceUnits(13), (e.Item.Height - size) / 2, size, size);
        }

        private static void DrawSymbol(Graphics g, Symbol symbol, Color color, int height, int dpi)
        {
            var state = g.Save();
            var scale = dpi / 96f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(14 * scale, height / 2f - 8 * scale);
            g.ScaleTransform(scale, scale);
            using var pen = new Pen(color, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            switch (symbol)
            {
                case Symbol.Restore:
                    g.DrawLines(pen, new PointF[] { new(8, 4), new(5, 2.5f), new(1, 2.5f), new(1, 12), new(5, 12),
                        new(8, 13.5f), new(11, 12), new(15, 12), new(15, 2.5f), new(11, 2.5f), new(8, 4), new(8, 13.5f) });
                    break;
                case Symbol.Pointer:
                    g.DrawPolygon(pen, new PointF[] { new(2, 1), new(14, 7), new(9, 8.5f), new(12, 13), new(10, 14.5f),
                        new(7, 10), new(4, 14) });
                    break;
                case Symbol.Pause:
                    g.DrawEllipse(pen, 1.5f, 1.5f, 13, 13);
                    g.DrawLine(pen, 6, 5.5f, 6, 10.5f);
                    g.DrawLine(pen, 10, 5.5f, 10, 10.5f);
                    break;
                case Symbol.Match:
                    for (int i = 0; i < 4; i++)
                    {
                        g.DrawLines(pen, new PointF[] { new(1.5f, 5), new(1.5f, 1.5f), new(5, 1.5f) });
                        g.TranslateTransform(16, 0);
                        g.RotateTransform(90);
                    }
                    g.DrawLine(pen, 5, 5, 11, 5);
                    g.DrawLine(pen, 8, 5, 8, 11);
                    break;
                case Symbol.Guide:
                    g.DrawEllipse(pen, 1.5f, 1.5f, 13, 13);
                    g.DrawArc(pen, 6, 4.5f, 4, 4, 195, 255);
                    g.DrawLine(pen, 8, 8.5f, 8, 9);
                    g.DrawLine(pen, 8, 11.5f, 8, 11.6f);
                    break;
                case Symbol.Exit:
                    g.DrawArc(pen, 2, 2, 12, 12, -53, 286);
                    g.DrawLine(pen, 8, 1, 8, 7);
                    break;
            }
            g.Restore(state);
        }
    }
}
