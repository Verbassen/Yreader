using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Yreader.App.ViewModels;
using Yreader.App.Models;
using Yreader.App.Views;
using Yreader.Core.Models;
using Yreader.Core.Abstractions;

namespace Yreader.Tests;

internal static class TransparentHeadingTests
{
    internal static void VerifyDefaultHeadingSizes()
    {
        var chapter = new BookChapter("headings", "标题测试", 0,
        [
            new(StyledBlockKind.Heading1, [new("一级标题")]),
            new(StyledBlockKind.Heading2, [new("二级标题")]),
            new(StyledBlockKind.Heading3, [new("三级标题")]),
            new(StyledBlockKind.Paragraph, [new("正文文字")])
        ]);
        var settings = new AppSettings();
        settings.Appearance.FontSize = 20;
        var document = new BookDocument("标题测试", BookFormat.Txt, [chapter], chapter.PlainText.Length);
        var workspace = new WorkspaceViewModel(null!, null!, null!, new HeadingSession(document), null!, settings)
            { CurrentChapter = chapter, CurrentDocument = document, CurrentPage = PageKind.Reader };
        var view = new ReaderView { DataContext = workspace };
        var reader = (FlowDocumentReader)view.FindName("Reader");
        Assert.Equal(new[] { 20 * 1.55, 20 * 1.32, 20 * 1.16, 20 }, reader.Document.Blocks.OfType<Paragraph>().Select(p => p.FontSize));
        view.SetTransparentTextMode(true);
        Assert.All(reader.Document.Blocks.OfType<Paragraph>(), paragraph => Assert.Equal(20, paragraph.FontSize));
        var originalDocument = reader.Document;
        settings.Appearance.TransparentHeadingSameSizeAsBody = false;
        view.RefreshAppearance();
        Assert.Same(originalDocument, reader.Document);
        Assert.Equal(new[] { 20 * 1.55, 20 * 1.32, 20 * 1.16, 20 }, reader.Document.Blocks.OfType<Paragraph>().Select(p => p.FontSize));
        settings.Appearance.TransparentHeadingSameSizeAsBody = true;
        view.RefreshAppearance();
        Assert.All(reader.Document.Blocks.OfType<Paragraph>(), paragraph => Assert.Equal(20, paragraph.FontSize));
        Assert.All(reader.Document.Blocks.OfType<Paragraph>().Take(3), paragraph => Assert.Equal(FontWeights.SemiBold, paragraph.FontWeight));
        view.SetTransparentTextMode(false);
        Assert.Equal(new[] { 20 * 1.55, 20 * 1.32, 20 * 1.16, 20 }, reader.Document.Blocks.OfType<Paragraph>().Select(p => p.FontSize));
    }

    internal static void VerifyDenseBodyAndWeightReflow()
    {
        var chapter = new BookChapter("dense", "密集正文", 0,
            [new(StyledBlockKind.Paragraph, [new("第一行\n第二行\n第三行\n第四行"), new("强调", Bold: true)])]);
        var book = new BookDocument("密集正文", BookFormat.Txt, [chapter], chapter.PlainText.Length);
        var settings = new AppSettings();
        settings.Appearance.FontFamily = "Arial";
        settings.Appearance.FontSize = 20;
        settings.Appearance.FirstLineIndent = 0;
        var workspace = new WorkspaceViewModel(null!, null!, null!, new HeadingSession(book), null!, settings)
            { CurrentChapter = chapter, CurrentDocument = book, CurrentPage = PageKind.Reader };
        var view = new ReaderView { DataContext = workspace };
        var reader = (FlowDocumentReader)view.FindName("Reader");
        var document = reader.Document;
        var paragraph = (Paragraph)document.Blocks.FirstBlock;
        var body = paragraph.Inlines.OfType<Run>().First();
        foreach (var transparent in new[] { false, true })
        {
            view.SetTransparentTextMode(transparent);
            foreach (var weight in new[] { 300, 700, 400 })
            {
                settings.Appearance.FontWeight = weight;
                settings.Appearance.LineHeight = .8;
                view.RefreshAppearance();
                view.Measure(new Size(640, 500)); view.Arrange(new Rect(0, 0, 640, 500)); view.UpdateLayout();
                Assert.Same(document, reader.Document);
                Assert.Same(body, paragraph.Inlines.FirstInline);
                Assert.Equal(weight, body.FontWeight.ToOpenTypeWeight());
                Assert.Equal(Math.Max(700, weight), paragraph.Inlines.OfType<Run>().Last().FontWeight.ToOpenTypeWeight());
                var first = body.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                var second = body.ContentStart.GetLineStartPosition(1)!.GetCharacterRect(LogicalDirection.Forward);
                Assert.InRange(second.Y - first.Y, 15, 17);
            }
        }
    }

    private sealed class HeadingSession(BookDocument document) : IReaderSession
    {
        public BookRecord? CurrentBook => null;
        public BookDocument? CurrentDocument => document;
        public ReadingLocator? CurrentLocator => null;
        public Task OpenAsync(BookRecord book, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task MoveToAsync(string chapterKey, int characterOffset = 0, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
