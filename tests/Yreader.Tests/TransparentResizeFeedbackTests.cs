using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using Yreader.App.Windows;

namespace Yreader.Tests;

public sealed class TransparentResizeFeedbackTests
{
    [Theory]
    [InlineData(true, ModifierKeys.Control, true)]
    [InlineData(false, ModifierKeys.Control, false)]
    [InlineData(true, ModifierKeys.None, false)]
    [InlineData(true, ModifierKeys.Shift, false)]
    [InlineData(true, ModifierKeys.Alt, false)]
    [InlineData(true, ModifierKeys.Windows, false)]
    [InlineData(true, ModifierKeys.Control | ModifierKeys.Shift, false)]
    [InlineData(true, ModifierKeys.Control | ModifierKeys.Alt, false)]
    [InlineData(true, ModifierKeys.Control | ModifierKeys.Windows, false)]
    public void Reveal_requires_Ctrl_alone_and_an_eligible_boundary(bool nearBoundary, ModifierKeys modifiers, bool expected)
    {
        Assert.Equal(expected, TransparentResizeFeedback.ShouldReveal(nearBoundary, modifiers));
    }

    [Fact]
    public void Press_release_and_pointer_departure_do_not_leave_feedback_visible()
    {
        Assert.False(TransparentResizeFeedback.ShouldReveal(true, ModifierKeys.None));
        Assert.True(TransparentResizeFeedback.ShouldReveal(true, ModifierKeys.Control));
        Assert.False(TransparentResizeFeedback.ShouldReveal(true, ModifierKeys.None));
        Assert.False(TransparentResizeFeedback.ShouldReveal(false, ModifierKeys.Control));
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(23, 23, true)]
    [InlineData(479, 0, true)]
    [InlineData(0, 199, true)]
    [InlineData(479, 199, true)]
    [InlineData(240, 10, true)]
    [InlineData(10, 100, true)]
    [InlineData(470, 100, true)]
    [InlineData(240, 190, true)]
    [InlineData(240, 100, false)]
    [InlineData(29, 29, false)]
    [InlineData(-1, 100, false)]
    [InlineData(480, 100, false)]
    [InlineData(100, 200, false)]
    [InlineData(double.NaN, 100, false)]
    public void Feedback_only_appears_near_boundary_inside_window(double x, double y, bool expected)
    {
        Assert.Equal(expected, TransparentResizeFeedback.IsNearBoundary(x, y, 480, 200));
    }

    [Theory]
    [InlineData(480, 200)]
    [InlineData(60, 20)]
    [InlineData(1, 1)]
    public void Corner_markers_stay_within_even_small_reading_strips(double width, double height)
    {
        var geometry = TransparentResizeFeedback.CreateCornerGeometry(width, height);
        Assert.True(geometry.IsFrozen);
        Assert.Equal(new Rect(0, 0, width, height), geometry.Bounds);
        var figures = PathGeometry.CreateFromGeometry(geometry).Figures;
        Assert.Equal(4, figures.Count);
        foreach (var figure in figures)
        {
            Assert.False(figure.IsFilled);
            Assert.False(figure.IsClosed);
            Assert.InRange(figure.StartPoint.X, 0, width);
            Assert.InRange(figure.StartPoint.Y, 0, height);
            foreach (var point in figure.Segments.OfType<PolyLineSegment>().SelectMany(segment => segment.Points))
            {
                Assert.InRange(point.X, 0, width);
                Assert.InRange(point.Y, 0, height);
            }
        }
    }

    [Theory]
    [InlineData(0, 200)]
    [InlineData(480, -1)]
    [InlineData(double.PositiveInfinity, 200)]
    public void Invalid_dimensions_do_not_show_feedback(double width, double height)
    {
        Assert.False(TransparentResizeFeedback.IsNearBoundary(0, 0, width, height));
        Assert.True(TransparentResizeFeedback.CreateCornerGeometry(width, height).Bounds.IsEmpty);
    }

    [Fact]
    public void Corner_rendering_leaves_the_entire_reading_center_transparent()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var visual = new DrawingVisual();
                using (var drawing = visual.RenderOpen())
                {
                    drawing.DrawGeometry(null, new Pen(Brushes.Black, 2),
                        TransparentResizeFeedback.CreateCornerGeometry(80, 40));
                }
                var bitmap = new RenderTargetBitmap(80, 40, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var pixels = new byte[80 * 40 * 4];
                bitmap.CopyPixels(pixels, 80 * 4, 0);
                Assert.True(pixels[(8 * 80) * 4 + 3] > 0);
                Assert.Equal(0, pixels[(20 * 80 + 40) * 4 + 3]);
            }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
