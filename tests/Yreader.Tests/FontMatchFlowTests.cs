using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using Yreader.App.Windows;
using Yreader.Core.Abstractions;
using Yreader.App.Fonts;
using Yreader.App.ViewModels;
using Yreader.Core.Models;
using Yreader.Core.Services;

namespace Yreader.Tests;

internal static class FontMatchFlowTests
{
    internal static void VerifyHiddenAndMinimizedShortcut()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        foreach (var state in new[] { "minimized", "boss", "minimized-boss", "tray" })
        {
            var workspace = new WorkspaceViewModel(null!, null!, null!, new EmptySession(), null!, new AppSettings());
            var host = new Yreader.App.MainWindow(workspace) { Left = -20000, Top = -20000,
                WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
            var initialized = typeof(Yreader.App.MainWindow).GetMethod("OnSourceInitialized", flags | BindingFlags.DeclaredOnly)!;
            host.SourceInitialized -= (EventHandler)initialized.CreateDelegate(typeof(EventHandler), host);
            var handle = new WindowInteropHelper(host).EnsureHandle();
            using var hotkeys = new GlobalHotkeyService(host);
            var modes = new WindowModeController(host, workspace, new MonitorService(host), hotkeys);
            typeof(Yreader.App.MainWindow).GetField("_modes", flags)!.SetValue(host, modes);
            var (sample, _, _) = LineSpacingTests.Fixture([20, 50, 80, 110]);
            var captures = 0;
            FontMatchController? currentController = null;
            using var controller = new FontMatchController(host, new((_, _, _) =>
            {
                captures++;
                Assert.False(host.IsVisible, state);
                Assert.False(host.ShowInTaskbar);
                Assert.True((bool)typeof(FontMatchController).GetMethod("IsIntentValid", flags)!.Invoke(currentController, null)!,
                    "Starting matching while hidden must also permit applying its results.");
                return Task.FromResult(sample);
            }, (_, _) => null, (_, _) => Task.FromResult<NativeFontHint?>(null)));
            currentController = controller;
            typeof(Yreader.App.MainWindow).GetField("_fontMatch", flags)!.SetValue(host, controller);
            Task? request = null;
            hotkeys.Triggered += (_, action) => { if (action == HotkeyAction.MatchFont) request = host.RequestFontMatchAsync(); };
            try
            {
                // A private test binding avoids taking over the user's real Ctrl+Alt+F.
                var registered = hotkeys.TryRegister(new(HotkeyAction.MatchFont,
                    HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x87), out var error);
                var nextId = (int)typeof(GlobalHotkeyService).GetField("_nextId", flags)!.GetValue(hotkeys)!;
                if (!registered)
                {
                    // Restricted test desktops deny RegisterHotKey. Still exercise the real HWND
                    // notification route; an unrestricted run additionally checks registration.
                    Assert.Contains("错误码 5", error);
                    var actions = (Dictionary<int, HotkeyAction>)typeof(GlobalHotkeyService).GetField("_actionsById", flags)!.GetValue(hotkeys)!;
                    actions[nextId - 1] = HotkeyAction.MatchFont;
                }
                host.Show();
                if (state.Contains("minimized")) host.WindowState = WindowState.Minimized;
                if (state.Contains("boss")) Pump(modes.ToggleBossAsync());
                if (state == "tray") { host.ShowInTaskbar = false; host.Hide(); }
                var hidden = modes.IsBossHidden;
                var windowState = host.WindowState;
                for (var repeat = 0; repeat < 2; repeat++)
                {
                    request = null;
                    SendMessage(handle, 0x0312, new IntPtr(nextId - 1), IntPtr.Zero);
                    Pump(host.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task);
                    Assert.NotNull(request);
                    Pump(request!);
                    var card = (FontMatchWindow?)typeof(FontMatchController).GetField("_card", flags)!.GetValue(controller);
                    Assert.True(captures == repeat + 1, $"{state} repeat {repeat}: captures={captures}, feedback={card?.FeedbackText}");
                    Assert.False(host.IsVisible);
                    Assert.Equal(hidden, modes.IsBossHidden);
                    Assert.Equal(windowState, host.WindowState);
                }
            }
            finally
            {
                controller.Dispose(); hotkeys.Dispose();
                host.Closed -= (EventHandler)typeof(Yreader.App.MainWindow).GetMethod("OnClosed", flags | BindingFlags.DeclaredOnly)!.CreateDelegate(typeof(EventHandler), host);
                typeof(Yreader.App.MainWindow).GetField("_allowClose", flags)!.SetValue(host, true);
                host.Close();
            }
        }
    }

    private sealed class EmptySession : IReaderSession
    {
        public BookRecord? CurrentBook => null;
        public BookDocument? CurrentDocument => null;
        public ReadingLocator? CurrentLocator => null;
        public Task OpenAsync(BookRecord book, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task MoveToAsync(string chapterKey, int characterOffset = 0, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    internal static void VerifyMatchingHidesReaderWithoutRestoringIt()
    {
        Application.Current.Resources["PageVisibilityConverter"] = new Yreader.App.Converters.PageVisibilityConverter();
        var workspace = new WorkspaceViewModel(null!, null!, null!, null!, null!, new AppSettings());
        var host = new Yreader.App.MainWindow(workspace) { Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var initialized = typeof(Yreader.App.MainWindow).GetMethod("OnSourceInitialized", flags)!;
        host.SourceInitialized -= (EventHandler)initialized.CreateDelegate(typeof(EventHandler), host);
        var (sample, _, _) = LineSpacingTests.Fixture([20, 50, 80, 110]);
        var captures = 0;
        using var controller = new FontMatchController(host, new((_, _, _) =>
        {
            captures++;
            Assert.False(host.IsVisible, "The reader must be hidden before desktop capture, even when it was initially visible.");
            Assert.False(host.ShowInTaskbar);
            return Task.FromResult(sample);
        }, (_, _) => null, (_, _) => Task.FromResult<NativeFontHint?>(null)));
        try
        {
            host.Show();
            Assert.True(host.IsVisible);
            Pump(controller.TriggerAsync());
            Assert.Equal(1, captures);
            Assert.False(host.IsVisible, "Cancelling font selection must not bring the reader back.");
            Pump(controller.TriggerAsync());
            Assert.Equal(2, captures);
            Assert.False(host.IsVisible, "Invoking matching with a hidden reader must leave it hidden.");
        }
        finally
        {
            controller.Dispose();
            var closed = typeof(Yreader.App.MainWindow).GetMethod("OnClosed", flags)!;
            host.Closed -= (EventHandler)closed.CreateDelegate(typeof(EventHandler), host);
            typeof(Yreader.App.MainWindow).GetField("_allowClose", flags)!.SetValue(host, true);
            host.Close();
        }
    }

    // Called on the integration fixture's one WPF dispatcher. Desktop capture and selection are replaced.
    internal static void VerifyShortcutSelectionAndCancellation()
    {
        var workspace = new WorkspaceViewModel(null!, null!, null!, null!, null!, new AppSettings());
        var host = new Yreader.App.MainWindow(workspace);
        var (sample, _, _) = LineSpacingTests.Fixture([20, 50, 80, 110]);
        var captures = 0; var selections = 0; var attributes = 0; var applications = 0;
        FontMatchController? controller = null;
        var input = new FontMatchInput((_, _, _) => { captures++; return Task.FromResult(sample); }, (_, _) =>
        {
            selections++;
            // A repeat while the selection is active must be ignored rather than creating a second task.
            Assert.True(controller!.IsSampling);
            Assert.True(controller.TriggerAsync().IsCompletedSuccessfully);
            return null; // Esc / cancelled region.
        }, (_, _) => { attributes++; return Task.FromResult<NativeFontHint?>(null); });
        controller = new FontMatchController(host, input);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object? Get(string name) => typeof(FontMatchController).GetField(name, flags)!.GetValue(controller);
        void Set(string name, object value) => typeof(FontMatchController).GetField(name, flags)!.SetValue(controller, value);
        var original = workspace.ReadingMatchStyle;
        try
        {
            Pump(controller.TriggerAsync());
            Assert.Equal(1, captures);
            Assert.Equal(1, selections);
            Assert.Equal(0, attributes);
            Assert.Null(Get("_card"));
            Assert.Null(Get("_session"));
            Assert.Equal(original, workspace.ReadingMatchStyle);

            // An existing ready card used to interpret the shortcut as Apply.
            var card = new FontMatchWindow { Left = -30000, Top = -30000 };
            var local = new ReaderFont("Arial", "Arial", "Arial", true);
            var group = new FontTextGroup("Example", new(10, 50, 110, 16), [new("Example", new(10, 50, 110, 16))]);
            card.SetGroups([group], group); card.SetCandidates([new(local, 20, 0, false)], [local]);
            card.SetReady("Ready", true, false);
            card.ApplyRequested += () => applications++;
            Set("_card", card); Set("_sample", sample); Set("_session", new CancellationTokenSource());
            Set("_intent", new FontMatchIntent(null, original.Font, original.LineHeight));
            Pump(controller.TriggerAsync());
            Assert.Equal(2, captures);
            Assert.Equal(2, selections);
            Assert.Equal(0, applications);
            Assert.Equal(original, workspace.ReadingMatchStyle);
            Assert.Same(card, Get("_card"));
            Assert.Same(sample, Get("_sample"));

            // A busy card ignores repeats; it never applies stale or unfinished results.
            card.SetBusy("Working");
            Pump(controller.TriggerAsync());
            Assert.Equal(2, captures);
            Assert.Equal(0, applications);
        }
        finally
        {
            controller.Dispose();
            var closed = typeof(Yreader.App.MainWindow).GetMethod("OnClosed", flags | BindingFlags.DeclaredOnly)!;
            host.Closed -= (EventHandler)closed.CreateDelegate(typeof(EventHandler), host);
            typeof(Yreader.App.MainWindow).GetField("_allowClose", flags)!.SetValue(host, true);
            host.Close();
        }
    }

    internal static void VerifySingleLetterGroupStillOffersLineSpacing()
    {
        var settings = new AppSettings();
        settings.Appearance.FontFamily = "Arial";
        settings.Appearance.FontSize = 20;
        var workspace = new WorkspaceViewModel(null!, null!, null!, null!, null!, settings);
        var host = new Yreader.App.MainWindow(workspace);
        using var controller = new FontMatchController(host);
        var card = new FontMatchWindow();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        try
        {
            var (sample, lines, group) = LineSpacingTests.Fixture([20, 80, 140, 200]);
            typeof(FontSample).GetProperty(nameof(FontSample.Lines))!.SetValue(sample, lines);
            var singleLetter = group with { Text = "一" };
            card.SetGroups([singleLetter], singleLetter);
            typeof(FontMatchController).GetField("_card", flags)!.SetValue(controller, card);
            typeof(FontMatchController).GetField("_sample", flags)!.SetValue(controller, sample);
            typeof(FontMatchController).GetField("_session", flags)!.SetValue(controller, new CancellationTokenSource());
            typeof(FontMatchController).GetField("_fonts", flags)!.SetValue(controller, new ReaderFont[] { new("Arial", "Arial", "Arial", true) });
            card.ChoiceChanged += () => typeof(FontMatchController).GetMethod("RefreshChoice", flags)!.Invoke(controller, null);
            Pump((Task)typeof(FontMatchController).GetMethod("AnalyzeGroupAsync", flags)!.Invoke(controller, null)!);
            Assert.True(card.CanMatchLineSpacing, card.SpacingText);
            Assert.Equal(ReadingMatchFields.None, card.SelectedFields);
            card.SelectSpacingOnly();
            Assert.True(card.CanApply, card.FeedbackText);
            Assert.Equal("仅应用行距", card.PrimaryText);
        }
        finally
        {
            controller.Dispose(); card.Close();
            var closed = typeof(Yreader.App.MainWindow).GetMethod("OnClosed", flags | BindingFlags.DeclaredOnly)!;
            host.Closed -= (EventHandler)closed.CreateDelegate(typeof(EventHandler), host);
            typeof(Yreader.App.MainWindow).GetField("_allowClose", flags)!.SetValue(host, true);
            host.Close();
        }
    }

    private static void Pump(Task task)
    {
        var frame = new DispatcherFrame();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) => { if (task.IsCompleted || watch.Elapsed > TimeSpan.FromSeconds(10)) frame.Continue = false; };
        timer.Start(); Dispatcher.PushFrame(frame); timer.Stop();
        Assert.True(task.IsCompleted, "The capture/selection workflow failed to finish.");
        task.GetAwaiter().GetResult();
    }
}
