using System.Windows.Automation;

namespace Yreader.App.Views;

/// <summary>Keep a page's section links in sync with its continuous, pixel-scrolled content.</summary>
internal static class SectionNavigator
{
    public static void Attach(ScrollViewer viewer, TextBlock title, Panel links, Func<int, FrameworkElement?> sectionAt)
    {
        const double topInset = 14;
        var buttons = links.Children.OfType<Button>().ToArray();
        Button? selected = null;
        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var button = buttons[i];
            button.ToolTip = button.Content;
            AutomationProperties.SetName(button, (string)button.Content);
            button.Click += (_, _) =>
            {
                if (sectionAt(index) is { } target)
                    viewer.ScrollToVerticalOffset(viewer.VerticalOffset + target.TranslatePoint(default, viewer).Y - topInset);
            };
        }

        void UpdateCaptions()
        {
            var page = System.Windows.Media.VisualTreeHelper.GetParent(viewer) as FrameworkElement;
            var compact = page is { ActualWidth: < 735 };
            title.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            foreach (var button in buttons)
            {
                button.Content = compact ? button.Tag : button.ToolTip;
                button.Padding = new Thickness(compact ? 6 : 9, 6, compact ? 6 : 9, 6);
            }
        }
        viewer.SizeChanged += (_, _) => UpdateCaptions();
        links.SizeChanged += (_, _) => UpdateCaptions();

        viewer.ScrollChanged += (_, args) =>
        {
            if (!ReferenceEquals(args.OriginalSource, viewer)) return;
            var index = 0;
            for (var i = 1; i < buttons.Length; i++)
                if (sectionAt(i) is { } heading && heading.TranslatePoint(default, viewer).Y <= topInset + 1)
                    index = i;
            if (viewer.ScrollableHeight > 0 && viewer.VerticalOffset >= viewer.ScrollableHeight - 1)
                index = buttons.Length - 1;

            if (ReferenceEquals(selected, buttons[index])) return;
            selected?.ClearValue(Control.BackgroundProperty);
            selected?.ClearValue(Control.ForegroundProperty);
            selected = buttons[index];
            selected.SetResourceReference(Control.BackgroundProperty, "TintBrush");
            selected.SetResourceReference(Control.ForegroundProperty, "ActionBrush");
        };
    }
}
