using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yreader.App.Fonts;

namespace Yreader.Tests;

[Collection("Font matching desktop")]
public sealed class LineSpacingParagraphTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void Two_character_first_line_indent_and_short_final_line_keep_four_body_rows(int selectedRow) => LineSpacingTests.Sta(() =>
    {
        var (sample, lines) = Paragraph([145, 71, 68, 69], [20, 94, 169, 244], [1247, 1320, 1324, 357]);
        var selected = lines[selectedRow];
        var result = LineSpacingMatcher.Estimate(sample, lines, new(selected.Text, selected.Bounds, selected.Words));
        Assert.True(result.IsReliable, result.Reason);
        Assert.Equal(75, result.PixelDistance, 1);
        Assert.Equal(4, result.Lines.Count);
        Assert.Equal(3, result.IntervalCount);
    });

    [Theory]
    [InlineData(0)] [InlineData(3)] [InlineData(5)]
    public void Mixed_latin_font_groups_use_the_same_complete_body_lines(int groupIndex) => LineSpacingTests.Sta(() =>
    {
        var (sample, lines) = Paragraph([145, 71, 68, 69], [20, 94, 169, 244], [1247, 1320, 1324, 357]);
        var fragments = new[] { new Int32Rect(145, 20, 496, 35), new(663, 25, 38, 26), new(743, 20, 649, 35),
            new(71, 94, 1320, 35), new(68, 169, 1324, 35), new(222, 257, 34, 4) };
        var group = new FontTextGroup(groupIndex == 1 ? "ID" : "一", fragments[groupIndex], []);
        var result = LineSpacingMatcher.Estimate(sample, lines, group);
        Assert.True(result.IsReliable, result.Reason);
        Assert.Equal(75, result.PixelDistance, 1);
    });

    [Fact]
    public void An_indented_next_paragraph_is_not_joined_even_when_vertical_gaps_match() => LineSpacingTests.Sta(() =>
    {
        var (sample, lines) = Paragraph([145, 70, 70, 145, 70, 70, 70], [20, 95, 170, 245, 320, 395, 470], [1247, 1320, 400, 1247, 1320, 1320, 357]);
        var first = LineSpacingMatcher.Estimate(sample, lines, new(lines[1].Text, lines[1].Bounds, lines[1].Words));
        Assert.False(first.IsReliable);
        var second = LineSpacingMatcher.Estimate(sample, lines, new(lines[4].Text, lines[4].Bounds, lines[4].Words));
        Assert.True(second.IsReliable, second.Reason);
        Assert.Equal(new[] { 3, 4, 5, 6 }, second.Lines.Select(line => line.Id));
    });

    [Fact]
    public void Broad_column_shift_and_alternating_indents_do_not_become_one_paragraph() => LineSpacingTests.Sta(() =>
    {
        foreach (var lefts in new[] { new[] { 70, 70, 400, 400 }, new[] { 145, 70, 145, 70 } })
        {
            var (sample, lines) = Paragraph(lefts, [20, 95, 170, 245], [900, 900, 900, 900]);
            Assert.False(LineSpacingMatcher.Estimate(sample, lines, new(lines[1].Text, lines[1].Bounds, lines[1].Words)).IsReliable);
        }
    });

    [Fact]
    public void Four_detected_rows_with_inconsistent_intervals_explain_the_interval_problem() => LineSpacingTests.Sta(() =>
    {
        var (sample, lines) = Paragraph([145, 70, 70, 70], [20, 95, 210, 285], [1247, 1320, 1320, 357]);
        var result = LineSpacingMatcher.Estimate(sample, lines, new(lines[1].Text, lines[1].Bounds, lines[1].Words));
        Assert.False(result.IsReliable);
        Assert.Contains("不一致", result.Reason);
    });

    private static (FontSample Sample, SampleTextLine[] Lines) Paragraph(int[] lefts, int[] tops, int[] widths)
    {
        const int width = 1600;
        var height = tops.Max() + 60;
        var pixels = Enumerable.Repeat((byte)255, width * height * 4).ToArray();
        var lines = tops.Select((top, index) => new SampleTextLine(index, "正文示例，Mixed ID。", new(lefts[index], top, widths[index], 35),
            [new("正文示例", new(lefts[index], top, widths[index], 35))])).ToArray();
        foreach (var line in lines)
            for (var y = line.Bounds.Y + 2; y < line.Bounds.Y + 33; y++)
                for (var x = line.Bounds.X + 2; x < line.Bounds.X + line.Bounds.Width - 2; x++)
                {
                    if (x % 35 > 25) continue;
                    var offset = (y * width + x) * 4;
                    pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = 20;
                }
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4); image.Freeze();
        return (new FontSample { Width = width, Height = height, Pixels = pixels, Image = image,
            ScreenBounds = new(0, 0, width, height), Pointer = new(700, tops[1] + 15) }, lines);
    }
}
