using System.Drawing;
using Forms = System.Windows.Forms;

namespace Yreader.App.Windows;

public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public TrayService(MainWindow window, WindowModeController modes, EdgeHideController edgeHide)
    {
        var executableIcon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? string.Empty) ?? SystemIcons.Application;
        async Task ShowReaderAsync()
        {
            edgeHide.Restore();
            if (modes.IsBossHidden)
            {
                await modes.ToggleBossAsync();
            }
            else
            {
                RestoreWindow(window);
            }
        }
        var menu = CreateMenu(ShowReaderAsync, () => modes.ForceDisableClickThrough(), window.OpenOperationGuideAsync, window.RequestClose, window.RequestFontMatchRegionAsync);
        _icon = new Forms.NotifyIcon
        {
            Text = "Yreader Match " + typeof(TrayService).Assembly.GetName().Version?.ToString(3),
            Icon = executableIcon,
            Visible = true,
            ContextMenuStrip = menu
        };
        _icon.DoubleClick += async (_, _) => await ShowReaderAsync();
    }

    private static Forms.ContextMenuStrip CreateMenu(Func<Task> showReader, Action disableClickThrough, Func<Task> openGuide, Action exit, Func<Task> matchFont)
    {
        var menu = new Forms.ContextMenuStrip
        {
            AutoSize = false,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(36, 50, 71),
            Font = new System.Drawing.Font("Microsoft YaHei UI", 10F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point),
            Padding = new Forms.Padding(6),
            ShowCheckMargin = false,
            ShowImageMargin = false,
            CanOverflow = false,
            GripStyle = Forms.ToolStripGripStyle.Hidden,
            LayoutStyle = Forms.ToolStripLayoutStyle.VerticalStackWithOverflow,
            Renderer = new Forms.ToolStripProfessionalRenderer(new YreaderMenuColors())
        };
        menu.ItemAdded += (_, args) =>
        {
            if (args.Item is null)
            {
                return;
            }

            args.Item.AutoSize = true;
            args.Item.Padding = args.Item is Forms.ToolStripSeparator
                ? new Forms.Padding(0, 2, 0, 2)
                : new Forms.Padding(12, 7, 12, 7);
            args.Item.Margin = new Forms.Padding(0, 1, 0, 1);
        };
        menu.Opening += (_, _) => FitMenuToContent(menu);
        menu.Opened += (_, _) => menu.BeginInvoke(new Action(() => TrimMenuToRenderedItems(menu)));
        menu.Items.Add("显示 Yreader Match", null, async (_, _) => await showReader());
        menu.Items.Add("关闭点击穿透", null, (_, _) => disableClickThrough());
        menu.Items.Add("截图匹配字体与行距", null, async (_, _) => await matchFont());
        menu.Items.Add("操作指南", null, async (_, _) => await openGuide());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => exit());
        return menu;
    }

    private static void FitMenuToContent(Forms.ContextMenuStrip menu)
    {
        var textWidth = menu.Items
            .Cast<Forms.ToolStripItem>()
            .Where(item => item is not Forms.ToolStripSeparator)
            .Select(item => Forms.TextRenderer.MeasureText(item.Text, menu.Font, System.Drawing.Size.Empty,
                Forms.TextFormatFlags.NoPadding | Forms.TextFormatFlags.SingleLine).Width)
            .DefaultIfEmpty(120)
            .Max();
        var rowHeight = Math.Max(36, Forms.TextRenderer.MeasureText("国", menu.Font).Height + 16);
        var menuWidth = textWidth + 36;
        var contentWidth = Math.Max(1, menuWidth - menu.Padding.Horizontal);
        var totalHeight = menu.Padding.Vertical;

        foreach (Forms.ToolStripItem item in menu.Items)
        {
            var height = item is Forms.ToolStripSeparator ? 7 : rowHeight;
            item.AutoSize = false;
            item.Size = new System.Drawing.Size(contentWidth, height);
            totalHeight += height + item.Margin.Vertical;
        }

        menu.Size = new System.Drawing.Size(menuWidth, totalHeight);
    }

    private static void TrimMenuToRenderedItems(Forms.ContextMenuStrip menu)
    {
        var renderedItems = menu.Items.Cast<Forms.ToolStripItem>().Where(item => item.Available).ToArray();
        if (renderedItems.Length == 0)
        {
            return;
        }

        var right = renderedItems.Max(item => item.Bounds.Right);
        var bottom = renderedItems.Max(item => item.Bounds.Bottom);
        menu.Size = new System.Drawing.Size(
            right + menu.Padding.Right + 2,
            bottom + menu.Padding.Bottom + 2);
    }

    private static void RestoreWindow(MainWindow window)
    {
        window.ShowInTaskbar = true;
        if (window.WindowState == System.Windows.WindowState.Minimized)
        {
            window.WindowState = System.Windows.WindowState.Normal;
        }

        window.Show();
        window.Activate();
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }

    private sealed class YreaderMenuColors : Forms.ProfessionalColorTable
    {
        private static readonly Color Border = Color.FromArgb(221, 229, 237);
        private static readonly Color Hover = Color.FromArgb(232, 240, 247);

        public override Color ToolStripDropDownBackground => Color.White;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuItemPressedGradientBegin => Hover;
        public override Color MenuItemPressedGradientMiddle => Hover;
        public override Color MenuItemPressedGradientEnd => Hover;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Color.White;
        public override Color ImageMarginGradientBegin => Color.White;
        public override Color ImageMarginGradientMiddle => Color.White;
        public override Color ImageMarginGradientEnd => Color.White;
    }
}
