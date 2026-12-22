using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yreader.App.Services;
using Yreader.App.Views;
using Yreader.Core.Models;

namespace Yreader.Tests;

public sealed class EpubCoverTests
{
    [Theory]
    [InlineData("""<manifest><item href="../images/plate.png"/></manifest>""")]
    [InlineData("""<guide><reference type="cover" href="../../../Book/images/plate.png"/></guide>""")]
    [InlineData("""<guide><reference type="cover" href="https://example.invalid/Book/images/plate.png"/></guide>""")]
    [InlineData("""<manifest><item properties="cover-image" href="content.opf"/></manifest>""")]
    public async Task Unmarked_illustrations_and_invalid_references_use_the_fallback(string package)
    {
        Assert.Null(await EpubCoverLoader.LoadAsync(MakeBook(package), true, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_cover_page_can_skip_a_broken_image_and_find_the_local_jpeg()
    {
        var book = MakeBook("""
            <guide><reference type="cover" href="../xhtml/cover.xhtml"/></guide>
            """, """<html><body><img src="../opf/content.opf"/><img src="../images/front.jpg"/></body></html>""");
        Assert.Equal(9, (await EpubCoverLoader.LoadAsync(book, true, TestContext.Current.CancellationToken))?.PixelWidth);
    }

    private const string Manifest = """<manifest><item id="cover" href="../images/封 面.png"/></manifest>""";

    internal static async Task VerifyShelfCoverAsync()
    {
        using var source = new HwndSource(new HwndSourceParameters("ShelfCoverTest", 200, 272) { WindowStyle = 0 });
        var book = MakeBook(Manifest);
        var cover = new ShelfCover { Book = book, Width = 200, Height = 272 };
        var panel = new StackPanel();
        panel.Children.Add(cover);
        panel.Children.Add(new Border { Height = 1200 });
        var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        source.RootVisual = scroll;
        ImageDrawing? Image()
        {
            cover.UpdateLayout();
            return VisualTreeHelper.GetDrawing(cover)?.Children.OfType<ImageDrawing>().SingleOrDefault();
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (Image() is null && !timeout.IsCancellationRequested) await Task.Delay(16);
        var drawing = Assert.IsType<ImageDrawing>(Image());
        Assert.Equal(13d / 19, drawing.Rect.Width / drawing.Rect.Height, 4);
        Assert.InRange(drawing.Rect.Width, 185, 187);
        scroll.ScrollToBottom();
        while (Image() is not null && !timeout.IsCancellationRequested) await Task.Delay(16);
        Assert.Null(Image());
        scroll.ScrollToTop();
        while (Image() is null && !timeout.IsCancellationRequested) await Task.Delay(16);
        Assert.NotNull(Image());
        cover.Book = book with { Format = BookFormat.Txt };
        Assert.Null(Image());
        Assert.NotEmpty(VisualTreeHelper.GetDrawing(cover)!.Children);
    }

    [Fact]
    public async Task Large_images_are_downsampled_and_a_replaced_book_refreshes_its_thumbnail()
    {
        var token = TestContext.Current.CancellationToken;
        var book = MakeBook(Manifest, width: 1088);
        var cover = await EpubCoverLoader.LoadAsync(book, true, token);
        Assert.NotNull(cover);
        Assert.Equal(544, cover.PixelWidth);
        Assert.InRange(cover.PixelHeight, 9, 10);
        Assert.Same(cover, await EpubCoverLoader.LoadAsync(book, true, token));
        MakeBook(Manifest, path: book.SourcePath, width: 11);
        File.SetLastWriteTimeUtc(book.SourcePath, book.FileModifiedAt.UtcDateTime.AddMinutes(1));
        Assert.Equal(11, (await EpubCoverLoader.LoadAsync(book, true, token))?.PixelWidth);
    }

    [Fact]
    public async Task Ineligible_books_and_disabled_covers_skip_even_cached_images()
    {
        var token = TestContext.Current.CancellationToken;
        var book = MakeBook(Manifest);
        Assert.NotNull(await EpubCoverLoader.LoadAsync(book, true, token));
        Assert.Null(await EpubCoverLoader.LoadAsync(book, false, token));
        Assert.Null(await EpubCoverLoader.LoadAsync(book with { Format = BookFormat.Txt }, true, token));
        Assert.Null(await EpubCoverLoader.LoadAsync(book with { SourceAvailable = false }, true, token));
    }

    [Theory]
    [InlineData("""<metadata><meta name="cover" content="i"/></metadata><manifest><item id="i" href="../images/plate.png"/></manifest>""", null)]
    [InlineData("""<guide><reference type="cover" href="../xhtml/cover.xhtml#top"/></guide>""",
        """<!DOCTYPE html><html><body><svg xmlns:xlink="http://www.w3.org/1999/xlink"><image xlink:href="../images/plate.png"/></svg></body></html>""")]
    [InlineData("""<manifest><item id="cover" href="../xhtml/cover.xhtml"/></manifest>""",
        """<html><body><img src="../images/plate.png?ver=1"/></body></html>""")]
    [InlineData("""<manifest><item properties="cover-image" href="../images/missing.png"/></manifest><guide><reference type="cover" href="../images/plate.png"/></guide>""", null)]
    public async Task Legacy_cover_declarations_and_local_cover_pages_are_supported(string package, string? page)
    {
        var cover = await EpubCoverLoader.LoadAsync(MakeBook(package, page), true, TestContext.Current.CancellationToken);
        Assert.Equal(5, cover?.PixelWidth);
    }

    [Fact]
    public async Task Epub3_selects_the_designated_cover_and_releases_the_source()
    {
        var book = MakeBook("""
            <manifest>
              <item id="front" href="../images/plate.png" media-type="image/png"/>
              <item id="art" href="../images/%E5%B0%81%20%E9%9D%A2.png#front" media-type="image/png" properties="other cover-image"/>
            </manifest>
            """);
        var cover = await EpubCoverLoader.LoadAsync(book, true, TestContext.Current.CancellationToken);
        Assert.NotNull(cover);
        Assert.True(cover.IsFrozen);
        Assert.Equal(13, cover.PixelWidth);
        Assert.Equal(19, cover.PixelHeight);
        using var exclusive = File.Open(book.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.Length > 0);
    }

    private static BookRecord MakeBook(string package, string? page = null, string? path = null, int width = 13)
    {
        path ??= Path.Combine(Path.GetTempPath(), $"cover-{Guid.NewGuid():N}.epub");
        using (var zip = new ZipArchive(File.Create(path), ZipArchiveMode.Create))
        {
            void Text(string name, string content)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
            void Image(string name, int w, BitmapEncoder encoder)
            {
                var image = BitmapSource.Create(w, 19, 96, 96, PixelFormats.Bgr32, null, new byte[w * 19 * 4], w * 4);
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var encoded = new MemoryStream();
                encoder.Save(encoded);
                using var target = zip.CreateEntry(name).Open();
                encoded.WriteTo(target);
            }
            Text("META-INF/container.xml", """
                <container xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
                  <rootfiles><rootfile full-path="Book/opf/content.opf" media-type="application/oebps-package+xml"/></rootfiles>
                </container>
                """);
            Text("Book/opf/content.opf", $"<package xmlns=\"http://www.idpf.org/2007/opf\">{package}</package>");
            Image("Book/images/plate.png", 5, new PngBitmapEncoder());
            Image("Book/images/封 面.png", width, new PngBitmapEncoder());
            if (page is not null)
            {
                Text("Book/xhtml/cover.xhtml", page);
                Image("Book/images/front.jpg", 9, new JpegBitmapEncoder());
            }
        }
        var file = new FileInfo(path);
        return new BookRecord(Guid.NewGuid(), path, "测试", BookFormat.Epub, file.Length, file.LastWriteTimeUtc,
            null, DateTimeOffset.UtcNow, null, ReadingStatus.NotStarted, 0, true);
    }
}
