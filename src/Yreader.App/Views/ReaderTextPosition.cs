using System.Windows.Documents;
using Yreader.Core.Models;

namespace Yreader.App.Views;

public static class ReaderTextPosition
{
    public static TextPointer AtOffset(FlowDocument document, BookChapter chapter, int offset)
    {
        var remaining = Math.Clamp(offset, 0, chapter.PlainText.Length);
        var paragraphs = document.Blocks.OfType<Paragraph>().ToArray();
        for (var index = 0; index < Math.Min(paragraphs.Length, chapter.Blocks.Count); index++)
        {
            var block = chapter.Blocks[index];
            var paragraph = paragraphs[index];
            if (remaining <= block.PlainText.Length)
            {
                var runs = paragraph.Inlines.OfType<Run>().Skip(block.Kind == StyledBlockKind.ListItem ? 1 : 0);
                foreach (var run in runs)
                {
                    if (remaining <= run.Text.Length)
                    {
                        return run.ContentStart.GetPositionAtOffset(remaining) ?? run.ContentEnd;
                    }
                    remaining -= run.Text.Length;
                }
                return paragraph.ContentEnd;
            }
            remaining -= block.PlainText.Length + Environment.NewLine.Length;
            if (remaining < 0)
            {
                return paragraph.ContentEnd;
            }
        }
        return document.ContentEnd;
    }

    public static int ToOffset(FlowDocument document, BookChapter chapter, TextPointer position)
    {
        var offset = 0;
        var paragraphs = document.Blocks.OfType<Paragraph>().ToArray();
        for (var index = 0; index < Math.Min(paragraphs.Length, chapter.Blocks.Count); index++)
        {
            var paragraph = paragraphs[index];
            var block = chapter.Blocks[index];
            if (position.CompareTo(paragraph.ContentEnd) <= 0)
            {
                foreach (var run in paragraph.Inlines.OfType<Run>().Skip(block.Kind == StyledBlockKind.ListItem ? 1 : 0))
                {
                    if (position.CompareTo(run.ContentStart) <= 0) break;
                    if (position.CompareTo(run.ContentEnd) <= 0)
                    {
                        offset += new TextRange(run.ContentStart, position).Text.Length;
                        break;
                    }
                    offset += run.Text.Length;
                }
                return Math.Clamp(offset, 0, chapter.PlainText.Length);
            }
            offset += block.PlainText.Length + Environment.NewLine.Length;
        }
        return chapter.PlainText.Length;
    }
}
