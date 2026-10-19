using System.Windows.Controls.Primitives;

namespace Yreader.App.Controls;

/// <summary>Keeps Track's allocated thumb size in agreement with the visual, including short windows.</summary>
public sealed class MinimumThumbTrack : Track
{
    protected override Size ArrangeOverride(Size arrangeSize)
    {
        // WPF Track obtains its minimum thumb length from half this resource, not Thumb.MinHeight.
        // For short tracks keep at least half the rail available for movement.
        var buttonHeight = Math.Min(40, Math.Max(0, arrangeSize.Height));
        if (Resources[SystemParameters.VerticalScrollBarButtonHeightKey] is not double current || current != buttonHeight)
            Resources[SystemParameters.VerticalScrollBarButtonHeightKey] = buttonHeight;
        return base.ArrangeOverride(arrangeSize);
    }
}
