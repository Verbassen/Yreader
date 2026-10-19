using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Documents;
using Yreader.App.Views;
using Yreader.Core.Models;

namespace Yreader.Tests;

public sealed class ReaderTextPositionTests
{
    [Fact]
    public void Text_offsets_ignore_formatting_and_list_bullets()
    {
        RunOnSta(() =>
        {
            var chapter = CreateChapter();
            var document = CreateDocument(chapter);
            var offset = 0;
            foreach (var block in chapter.Blocks)
            {
                for (var character = 0; character <= block.PlainText.Length; character++)
                {
                    var expected = offset + character;
                    Assert.Equal(expected, ReaderTextPosition.ToOffset(document, chapter,
                        ReaderTextPosition.AtOffset(document, chapter, expected)));
                }
                offset += block.PlainText.Length + Environment.NewLine.Length;
            }
        });
    }

    [Fact]
    public void Offsets_are_clamped_and_paragraph_breaks_resolve_to_previous_paragraph_end()
    {
        RunOnSta(() =>
        {
            var chapter = CreateChapter();
            var document = CreateDocument(chapter);
            Assert.Equal(0, ReaderTextPosition.ToOffset(document, chapter, ReaderTextPosition.AtOffset(document, chapter, -100)));
            Assert.Equal(chapter.PlainText.Length, ReaderTextPosition.ToOffset(document, chapter,
                ReaderTextPosition.AtOffset(document, chapter, int.MaxValue)));
            var breakOffset = chapter.Blocks[0].PlainText.Length + 1;
            Assert.Equal(chapter.Blocks[0].PlainText.Length, ReaderTextPosition.ToOffset(document, chapter,
                ReaderTextPosition.AtOffset(document, chapter, breakOffset)));
        });
    }

    [Fact]
    public void Reflow_preserves_text_anchor_and_resolves_to_new_page_instead_of_chapter_start()
    {
        RunOnSta(() =>
        {
            var chapter = new BookChapter("long", "长章节", 0,
                Enumerable.Range(0, 100).Select(index => new StyledBlock(StyledBlockKind.Paragraph,
                    [new StyledTextSpan($"第{index}段，" + new string('文', 100))])).ToArray());
            var document = CreateDocument(chapter);
            var paginator = (DynamicDocumentPaginator)((IDocumentPaginatorSource)document).DocumentPaginator;
            paginator.PageSize = new Size(640, 400);
            paginator.ComputePageCount();
            var anchor = ReaderTextPosition.AtOffset(document, chapter, chapter.PlainText.Length / 2);
            var originalPage = paginator.GetPageNumber(anchor);
            Assert.True(originalPage > 0);

            paginator.PageSize = new Size(350, 200);
            paginator.ComputePageCount();
            var restoredPage = paginator.GetPageNumber(anchor);
            Assert.True(restoredPage > originalPage);
            Assert.Equal(chapter.PlainText.Length / 2, ReaderTextPosition.ToOffset(document, chapter, anchor));
            var pageAnchor = (TextPointer)paginator.GetPagePosition(paginator.GetPage(restoredPage));
            Assert.True(ReaderTextPosition.ToOffset(document, chapter, pageAnchor) > 0);
            Assert.Equal(paginator.PageCount - 1,
                paginator.GetPageNumber(ReaderTextPosition.AtOffset(document, chapter, chapter.PlainText.Length)));
        });
    }

    private static BookChapter CreateChapter() => new("test", "测试", 0,
    [
        new(StyledBlockKind.Heading1, [new("标题")]),
        new(StyledBlockKind.Paragraph, [new("正文"), new("加粗", Bold: true), new("结尾")]),
        new(StyledBlockKind.ListItem, [new("列表"), new("项目", Italic: true)])
    ]);

    private static FlowDocument CreateDocument(BookChapter chapter)
    {
        var document = new FlowDocument { FontSize = 18, PagePadding = new Thickness(20), ColumnWidth = 1000 };
        foreach (var block in chapter.Blocks)
        {
            var paragraph = new Paragraph();
            if (block.Kind == StyledBlockKind.ListItem) paragraph.Inlines.Add(new Run("• "));
            foreach (var span in block.Spans) paragraph.Inlines.Add(new Run(span.Text));
            document.Blocks.Add(paragraph);
        }
        return document;
    }

    // WPF text layout requires STA, but these tests never create/show a desktop window.
    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
