using System.IO.Pipes;
using System.Threading;
using System.Windows;
using Yreader.App.ViewModels;
using Yreader.Infrastructure.Parsing;
using Yreader.Infrastructure.Services;
using Yreader.Infrastructure.Storage;

namespace Yreader.App;

public partial class App : System.Windows.Application
{
    private const string MutexName = @"Local\Yreader.SingleInstance";
    private const string PipeName = "Yreader.Activation";
    private Mutex? _singleInstanceMutex;
    private CancellationTokenSource? _pipeCancellation;
    private MainWindow? _mainWindow;

    protected override async void OnStartup(StartupEventArgs args)
    {
        base.OnStartup(args);
        if (args.Args.SequenceEqual(new[] { "--verify-font-model" }))
        {
            try { await Fonts.FontModelDiagnostics.RunAsync(); Shutdown(0); }
            catch (Exception e) { Console.Error.WriteLine("Font model diagnostic failed: " + e.Message); Shutdown(1); }
            return;
        }
        _singleInstanceMutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            await NotifyExistingInstanceAsync();
            Shutdown();
            return;
        }

        try
        {
            var paths = new DataPathProvider(AppContext.BaseDirectory);
            paths.EnsureWritable();
            Fonts.ReaderFontCatalog.Configure(paths.RootPath);
            var repository = new SqliteReadingRepository(paths);
            await repository.InitializeAsync();
            var settingsStore = new AtomicJsonSettingsStore(paths);
            var settings = await settingsStore.LoadAsync();
            var missingFont = settings.Appearance.FontAssetId is { } fontAsset
                && !await Task.Run(() => Fonts.ReaderFontCatalog.Current.IsAssetAvailable(fontAsset));
            var parser = new CompositeBookParser(
                new TextBookParser(() => settings.CustomChapterRegex),
                new EpubBookParser());
            var index = new SqliteTextIndexService(paths);
            var session = new ReaderSession(parser, repository);
            var importer = new LibraryImportService(repository, parser);
            var workspace = new WorkspaceViewModel(repository, index, settingsStore, session, importer, settings);
            await workspace.InitializeAsync();
            if (missingFont)
                workspace.StatusMessage = "上次使用的软件字体文件不可用，暂用系统替代字体。可重新匹配下载，或在设置中选择本机字体。";
            _mainWindow = new MainWindow(workspace);
            MainWindow = _mainWindow;
            _mainWindow.Show();
            StartActivationPipe();

            if (args.Args.Length > 0)
            {
                await workspace.ImportPathsAsync(args.Args);
            }
        }
        catch (Exception exception)
        {
            MessageBox.Show($"Yreader 无法启动：{exception.Message}", "启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs args)
    {
        _pipeCancellation?.Cancel();
        _pipeCancellation?.Dispose();
        if (_singleInstanceMutex is not null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }

            _singleInstanceMutex.Dispose();
        }

        base.OnExit(args);
    }

    private void StartActivationPipe()
    {
        _pipeCancellation = new CancellationTokenSource();
        var token = _pipeCancellation.Token;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(token);
                    using var reader = new StreamReader(server);
                    if (await reader.ReadLineAsync(token) == "activate")
                    {
                        _mainWindow?.ActivateFromSecondaryInstance();
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(300, token);
                }
            }
        }, token);
    }

    private static async Task NotifyExistingInstanceAsync()
    {
        try
        {
            await using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.Asynchronous);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(800));
            await client.ConnectAsync(timeout.Token);
            await using var writer = new StreamWriter(client) { AutoFlush = true };
            await writer.WriteLineAsync("activate");
        }
        catch
        {
        }
    }
}
