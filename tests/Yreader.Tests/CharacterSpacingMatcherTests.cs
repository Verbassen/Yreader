using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yreader.App.Fonts;

namespace Yreader.Tests;

public sealed class CharacterSpacingMatcherTests
{
    [Fact]
    public void Chinese_ocr_boxes_keep_their_tracking_without_inserting_space_characters()
    {
        SampleWord[] words = [new("春", new(5, 5, 26, 28)), new("风", new(41, 5, 30, 28)), new("来", new(77, 5, 32, 28))];
        var group = Assert.Single(FontSampleText.GroupLines(Sample(), [words]));
        Assert.Equal("春风来", group.Text);
    }

    [Theory]
    [InlineData("春 风 ， 你 好 。", "春风，你好。")]
    [InlineData("3 . 𠮷 野 用 Windows OCR 识 别 5 个 字 。", "3. 𠮷野用 Windows OCR 识别 5 个字。")]
    [InlineData("“ 中 文 ” 与 （ 注 释 ）", "“中文”与（注释）")]
    [InlineData("Hello, world! 2026 edition", "Hello, world! 2026 edition")]
    [InlineData("3 ． 备 注 · 附 录", "3．备注·附录")]
    public void Ocr_line_keeps_punctuation_and_word_boundaries(string source, string expected) =>
        Assert.Equal(expected, FontSampleText.NormalizeOcrText(source));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Uneven_single_character_boxes_measure_average_center_distance_in_screen_pixels(bool dark)
    {
        SampleWord[] words = [new("春", new(6, 7, 25, 32)), new("风", new(42, 7, 28, 32)),
            new("拂", new(78, 7, 31, 32)), new("柳", new(115, 7, 22, 32)), new("岸", new(151, 7, 31, 32))];
        var sample = Sample(dark, 19, 56, 92, 129, 165);
        var selected = Assert.Single(FontSampleText.GroupLines(sample, [words]));
        Assert.Equal(36.5, CharacterSpacingMatcher.MeasurePitch(sample, selected) ?? 0, 1);
    }

    [Fact]
    public void Multi_character_boxes_use_visible_centers_instead_of_dividing_padded_box_width()
    {
        SampleWord[] words = [new("春风拂柳岸", new(4, 5, 186, 36))];
        var sample = Sample(false, 19, 56, 92, 129, 165);
        var selected = Assert.Single(FontSampleText.GroupLines(sample, [words]));
        Assert.Equal(36.5, CharacterSpacingMatcher.MeasurePitch(sample, selected) ?? 0, 1);
    }

    [Theory]
    [InlineData("春风，柳岸", 19, 56, 92, 129, 165)]
    [InlineData("春风A柳岸", 19, 56, 92, 129, 165)]
    [InlineData("春风3柳岸", 19, 56, 92, 129, 165)]
    [InlineData("春风拂柳岸", 19, 56, 196, 233, 270)]
    [InlineData("春风拂柳岸", 19, 45, 90, 115, 160)]
    public void Mixed_short_or_inconsistent_runs_never_measure_across_boundaries(string text, params int[] centers)
    {
        var words = text.Select((c, i) => new SampleWord(c.ToString(), new(centers[i] - 10, 7, 20, 32))).ToArray();
        var selected = new FontTextGroup(text, new(5, 5, 300, 36), words);
        Assert.Null(CharacterSpacingMatcher.MeasurePitch(Sample(false, centers), selected));
    }

    [Fact]
    public void Preview_keeps_intervening_punctuation_out_of_the_glyph_matching_boxes()
    {
        SampleWord[] words = [new("春", new(5, 5, 26, 28)), new("风", new(41, 5, 30, 28)),
            new("，", new(80, 22, 7, 11)), new("来", new(109, 5, 32, 28)),
            new("New", new(147, 5, 53, 28)), new("York", new(204, 5, 62, 28))];
        var groups = FontSampleText.GroupLines(Sample(), [words]);
        Assert.Equal("春风，来", groups[0].Text);
        Assert.Equal(3, groups[0].Words.Count);
        Assert.Equal("New York", groups[1].Text);
    }

    [Fact]
    public void Conflicting_pitch_in_two_columns_cannot_select_the_first_column_arbitrarily()
    {
        var words = new SampleWord[] { new("春风拂柳", new(3, 6, 111, 32)), new("花开满城", new(172, 6, 144, 32)) };
        var selected = new FontTextGroup("春风拂柳花开满城", new(3, 6, 313, 32), words);
        Assert.Null(CharacterSpacingMatcher.MeasurePitch(Sample(false, 15, 44, 73, 102, 184, 224, 264, 304), selected));
    }

    private static FontSample Sample(bool dark = false, params int[] centers)
    {
        const int width = 320, height = 50;
        var pixels = new byte[width * height * 4];
        if (!dark) Array.Fill(pixels, (byte)255);
        foreach (var center in centers)
            for (var y = 8; y < 38; y++)
                Array.Fill(pixels, dark ? (byte)255 : (byte)0, (y * width + center - 8) * 4, 16 * 4);
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        image.Freeze();
        return new() { Width = width, Height = height, Pixels = pixels, Image = image,
            ScreenBounds = new(0, 0, width, height), Pointer = new(20, 20) };
    }
}
