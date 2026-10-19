using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Yreader.App.Converters;
using Yreader.App.Models;
using Yreader.App.ViewModels;
using Yreader.App.Views;
using Yreader.Core.Abstractions;
using Yreader.Core.Models;
using Yreader.App.Fonts;
using System.Windows.Documents;

internal static class Program
{
    // Detached WPF layout only: no app startup, native popup, user data, or desktop input.
    [STAThread]
    private static void Main(string[] args)
    {
        var count = args.Length > 0 ? int.Parse(args[0]) : 1200;
        var results = new Dictionary<string, object> { ["chapters"] = count };
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        foreach (var name in new[] { "Colors", "Controls" })
            application.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri($"/Yreader;component/Themes/{name}.xaml", UriKind.Relative) });
        application.Resources["ProgressConverter"] = new ProgressConverter();
        application.Resources["BookmarkCardHeightConverter"] = new BookmarkCardHeightConverter();
        application.Resources["BookmarkLineHeightConverter"] = new BookmarkLineHeightConverter();
        application.Resources["BookmarkExcerptConverter"] = new BookmarkExcerptConverter();
        application.Resources["BooleanToVisibilityConverter"] = new BooleanToVisibilityConverter();
        var fontProbe = args.Contains("--font");
        var characters = fontProbe ? 5000 : 500;
        var chapters = Enumerable.Range(0, count).Select(index => new BookChapter($"chapter-{index}", $"第{index + 1}章 测试章节", index,
            [new StyledBlock(StyledBlockKind.Paragraph, [new StyledTextSpan(new string('文', characters))])])).ToArray();
        var document = new BookDocument("性能测试", BookFormat.Txt, chapters, count * characters);
        var workspace = new WorkspaceViewModel(null!, null!, null!, new Session(document), null!, new AppSettings())
            { CurrentDocument = document, CurrentChapter = chapters[count / 2], CurrentPage = PageKind.Reader };
        ReaderView view = null!;
        Time("constructMs", () => view = new ReaderView { DataContext = workspace });
        Time("initialLayoutMs", () => { view.SetReadingMode(true); Layout(view); });
        var list = (ListBox)view.FindName("ContentsList");
        results["realizedChapters"] = Descendants<ListBoxItem>(list).Count();
        var toolbar = (Border)view.FindName("ToolbarPanel");
        results["hiddenToolbarChildren"] = Descendants<Button>(toolbar).Count();
        Time("firstRevealMs", () => { view.ToolbarVisible = true; Layout(view); });
        Time("secondRevealMs", () => { view.ToolbarVisible = false; Layout(view); view.ToolbarVisible = true; Layout(view); });
        Time("firstTooltipLayoutMs", () => LayoutTooltip());
        Time("secondTooltipLayoutMs", () => LayoutTooltip());
        var factory = typeof(ReaderView).GetMethod("CreateReaderMoreMenu", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var cachedMenu = typeof(ReaderView).GetMethod("GetReaderMoreMenu", BindingFlags.NonPublic | BindingFlags.Instance);
        ContextMenu BuildMenu() => cachedMenu is null
            ? (ContextMenu)factory.Invoke(view, [workspace, null])!
            : (ContextMenu)cachedMenu.Invoke(view, null)!;
        Time("firstMenuLayoutMs", () => LayoutMenu(BuildMenu()));
        Time("secondMenuLayoutMs", () => LayoutMenu(BuildMenu()));
        if (fontProbe)
        {
            var reader = (FlowDocumentReader)view.FindName("Reader");
            var current = reader.Document;
            var times = new List<double>();
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var watch = Stopwatch.StartNew();
                using (view.PreservePosition())
                {
                    workspace.Settings.Appearance.FontFamily = attempt % 2 == 0 ? "SimSun" : "Microsoft YaHei";
                    workspace.Settings.Appearance.FontSize = 18 + attempt * .5;
                    view.RefreshAppearance(); Layout(view);
                }
                Layout(view);
                times.Add(Math.Round(watch.Elapsed.TotalMilliseconds, 2));
            }
            results["chapterCharacters"] = characters;
            results["fontApplyLayoutMs"] = times;
            results["fontApplyLayoutMedianMs"] = times.Order().ElementAt(times.Count / 2);
            results["reusesCurrentDocument"] = ReferenceEquals(current, reader.Document);
            results["preservesBookAndChapter"] = ReferenceEquals(workspace.CurrentDocument, document) && ReferenceEquals(workspace.CurrentChapter, chapters[count / 2]);
            FontMatchProbe.Run(results);
        }
        Console.WriteLine(JsonSerializer.Serialize(results));
        application.Shutdown();

        void Time(string key, Action action)
        {
            var stopwatch = Stopwatch.StartNew();
            action();
            results[key] = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 2);
        }
        void LayoutTooltip()
        {
            var tip = new ToolTip { Content = workspace.ReadingViewModeToolTip };
            tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            tip.Arrange(new Rect(tip.DesiredSize));
        }
        void LayoutMenu(ContextMenu menu)
        {
            menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            menu.Arrange(new Rect(menu.DesiredSize));
        }
    }

    private static void Layout(FrameworkElement root)
    {
        root.Measure(new Size(640, 400));
        root.Arrange(new Rect(0, 0, 640, 400));
        root.UpdateLayout();
        var frame = new DispatcherFrame();
        root.Dispatcher.BeginInvoke(() => frame.Continue = false, DispatcherPriority.ApplicationIdle);
        Dispatcher.PushFrame(frame);
        root.UpdateLayout();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    private sealed class Session(BookDocument document) : IReaderSession
    {
        public BookRecord? CurrentBook => null;
        public BookDocument? CurrentDocument => document;
        public ReadingLocator? CurrentLocator => null;
        public Task OpenAsync(BookRecord book, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task MoveToAsync(string chapterKey, int characterOffset = 0, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
