using System.Windows.Documents;

namespace Yreader.App.Views;

/// <summary>Generate the excerpt on binding changes, even in a recycled or detached result.</summary>
public sealed class SearchExcerpt : TextBlock
{
    public static readonly DependencyProperty ContextProperty = DependencyProperty.Register(
        nameof(Context), typeof(string), typeof(SearchExcerpt), new PropertyMetadata("", UpdateExcerpt));

    public static readonly DependencyProperty QueryProperty = DependencyProperty.Register(
        nameof(Query), typeof(string), typeof(SearchExcerpt), new PropertyMetadata("", UpdateExcerpt));

    public string Context
    {
        get => (string)GetValue(ContextProperty);
        set => SetValue(ContextProperty, value);
    }

    public string Query
    {
        get => (string)GetValue(QueryProperty);
        set => SetValue(QueryProperty, value);
    }

    private static void UpdateExcerpt(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var excerpt = (SearchExcerpt)sender;
        var context = excerpt.Context ?? string.Empty;
        var query = excerpt.Query?.Trim() ?? string.Empty;
        excerpt.Inlines.Clear();
        var offset = 0;
        while (query.Length > 0 && offset < context.Length)
        {
            var match = context.IndexOf(query, offset, StringComparison.OrdinalIgnoreCase);
            if (match < 0) break;
            if (match > offset) excerpt.Inlines.Add(new Run(context[offset..match]));
            var highlight = new Run(context.Substring(match, query.Length)) { FontWeight = FontWeights.SemiBold };
            highlight.SetResourceReference(TextElement.ForegroundProperty, "ActionBrush");
            highlight.SetResourceReference(TextElement.BackgroundProperty, "TintBrush");
            excerpt.Inlines.Add(highlight);
            offset = match + query.Length;
        }
        if (offset < context.Length) excerpt.Inlines.Add(new Run(context[offset..]));
    }
}
