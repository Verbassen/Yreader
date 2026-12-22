using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Yreader.App.Windows;

namespace Yreader.App.Views;

public sealed class GuideTextBlock : TextBlock
{
    public static readonly DependencyProperty SpansProperty = DependencyProperty.Register(
        nameof(Spans), typeof(IReadOnlyList<OperationGuide.Span>), typeof(GuideTextBlock),
        new PropertyMetadata(null, OnSpansChanged));

    public IReadOnlyList<OperationGuide.Span>? Spans
    {
        get => (IReadOnlyList<OperationGuide.Span>?)GetValue(SpansProperty);
        set => SetValue(SpansProperty, value);
    }

    private static void OnSpansChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var block = (GuideTextBlock)sender;
        block.Inlines.Clear();
        if (args.NewValue is not IReadOnlyList<OperationGuide.Span> spans) return;
        foreach (var span in spans)
        {
            var run = new Run(span.Text) { FontWeight = span.Emphasized ? FontWeights.Bold : FontWeights.Normal };
            if (span.Emphasized && span.Text.All(char.IsAscii))
                run.SetResourceReference(TextElement.ForegroundProperty, "ActionBrush");
            block.Inlines.Add(run);
        }
    }
}
