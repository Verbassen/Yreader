using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Yreader.Core.Models;

namespace Yreader.Infrastructure.Parsing;

internal static partial class EpubMarkupParser
{
    private static readonly HashSet<string> IgnoredElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "img", "svg", "video", "audio", "iframe", "object", "embed", "form", "input", "button"
    };

    public static IReadOnlyList<StyledBlock> Parse(string markup)
    {
        try
        {
            var sanitized = XmlDeclarationRegex().Replace(markup, string.Empty);
            var root = XDocument.Parse(sanitized, LoadOptions.PreserveWhitespace).Root;
            if (root is null)
            {
                return [];
            }

            var body = root.DescendantsAndSelf().FirstOrDefault(element => element.Name.LocalName.Equals("body", StringComparison.OrdinalIgnoreCase)) ?? root;
            var blocks = new List<StyledBlock>();
            foreach (var element in body.Elements())
            {
                AppendBlock(element, blocks);
            }

            return blocks;
        }
        catch
        {
            var text = WebUtility.HtmlDecode(HtmlTagRegex().Replace(markup, " "));
            var normalized = WhitespaceRegex().Replace(text, " ").Trim();
            return string.IsNullOrWhiteSpace(normalized)
                ? []
                : [new StyledBlock(StyledBlockKind.Paragraph, [new StyledTextSpan(normalized)])];
        }
    }

    private static void AppendBlock(XElement element, List<StyledBlock> blocks)
    {
        var name = element.Name.LocalName.ToLowerInvariant();
        if (IgnoredElements.Contains(name))
        {
            return;
        }

        var kind = name switch
        {
            "h1" => StyledBlockKind.Heading1,
            "h2" => StyledBlockKind.Heading2,
            "h3" or "h4" or "h5" or "h6" => StyledBlockKind.Heading3,
            "li" => StyledBlockKind.ListItem,
            "blockquote" => StyledBlockKind.Quote,
            "hr" => StyledBlockKind.Separator,
            "p" or "div" or "section" or "article" => StyledBlockKind.Paragraph,
            _ => StyledBlockKind.Paragraph
        };

        if (name is "ul" or "ol")
        {
            foreach (var child in element.Elements())
            {
                AppendBlock(child, blocks);
            }

            return;
        }

        var spans = new List<StyledTextSpan>();
        AppendSpans(element, spans, bold: name is "strong" or "b", italic: name is "em" or "i", underline: name == "u");
        var compact = spans.Where(span => !string.IsNullOrWhiteSpace(span.Text)).ToArray();
        if (compact.Length > 0 || kind == StyledBlockKind.Separator)
        {
            var style = element.Attribute("style")?.Value ?? string.Empty;
            var alignment = style.Contains("text-align:center", StringComparison.OrdinalIgnoreCase) ? "Center" :
                style.Contains("text-align:right", StringComparison.OrdinalIgnoreCase) ? "Right" : null;
            blocks.Add(new StyledBlock(kind, compact, alignment));
        }

        if (name is not ("p" or "div" or "section" or "article" or "li" or "blockquote") && element.HasElements)
        {
            foreach (var child in element.Elements())
            {
                if (child.Name.LocalName is "p" or "div" or "section" or "article" or "ul" or "ol" or "h1" or "h2" or "h3")
                {
                    AppendBlock(child, blocks);
                }
            }
        }
    }

    private static void AppendSpans(XContainer node, List<StyledTextSpan> spans, bool bold, bool italic, bool underline)
    {
        foreach (var child in node.Nodes())
        {
            switch (child)
            {
                case XText text:
                    var value = WhitespaceRegex().Replace(WebUtility.HtmlDecode(text.Value), " ");
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        spans.Add(new StyledTextSpan(value, bold, italic, underline));
                    }
                    break;
                case XElement element when !IgnoredElements.Contains(element.Name.LocalName):
                    var name = element.Name.LocalName.ToLowerInvariant();
                    AppendSpans(element, spans, bold || name is "strong" or "b", italic || name is "em" or "i", underline || name == "u");
                    break;
            }
        }
    }

    [GeneratedRegex(@"<\?xml[^>]*\?>", RegexOptions.IgnoreCase)]
    private static partial Regex XmlDeclarationRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
