namespace Yreader.App.Fonts;

public sealed record FontIdInput(float[] PixelValues, long[] AttentionMask, float[] PositionEmbeddings, int Rows, int Columns);

/// <summary>Official SigLIP2 slow processor: aspect-preserving patch geometry, PIL bilinear, RGB patches.</summary>
public static class FontIdPreprocessor
{
    public static (int Height, int Width) TargetSize(int height, int width)
    {
        if (height < 1 || width < 1) throw new InvalidDataException("文字裁片尺寸无效。");
        static int Dimension(double scale, int size) => Math.Max(16, (int)Math.Ceiling(size * scale / 16) * 16);
        var lower = .000001; var upper = 100d;
        while (upper - lower >= .00001)
        {
            var scale = (lower + upper) / 2;
            if (Dimension(scale, height) / 16 * (Dimension(scale, width) / 16) <= 256) lower = scale;
            else upper = scale;
        }
        return (Dimension(lower, height), Dimension(lower, width));
    }

    public static FontIdInput Create(FontSample sample, FontTextGroup group, float[] learnedPositions)
    {
        var pixels = FontModelPreprocessor.ValidPixels(sample, group, out var width, out var height, int.MaxValue);
        return Create(pixels, width, height, learnedPositions);
    }

    public static FontIdInput Create(byte[] bgra, int width, int height, float[] learnedPositions)
    {
        if (learnedPositions.Length != 256 * 768 || bgra.Length != checked(width * height * 4)) throw new InvalidDataException("FontID 资源或裁片无效。");
        var (targetHeight, targetWidth) = TargetSize(height, width);
        var rows = targetHeight / 16; var columns = targetWidth / 16;
        var horizontalWeights = Weights(width, targetWidth);
        var verticalWeights = Weights(height, targetHeight);
        var horizontal = new byte[targetWidth * height * 3];
        const int precision = 1 << 22;
        for (var y = 0; y < height; y++) for (var x = 0; x < targetWidth; x++) for (var c = 0; c < 3; c++)
        {
            var weights = horizontalWeights[x]; long value = precision / 2;
            for (var i = 0; i < weights.Values.Length; i++) value += bgra[(y * width + weights.Start + i) * 4 + 2 - c] * (long)Math.Round(weights.Values[i] * precision, MidpointRounding.AwayFromZero);
            horizontal[(y * targetWidth + x) * 3 + c] = (byte)Math.Clamp(value >> 22, 0, 255);
        }
        var patches = new float[256 * 768]; var mask = new long[256];
        Array.Fill(mask, 1, 0, rows * columns);
        for (var y = 0; y < targetHeight; y++) for (var x = 0; x < targetWidth; x++) for (var c = 0; c < 3; c++)
        {
            var weights = verticalWeights[y]; long value = precision / 2;
            for (var i = 0; i < weights.Values.Length; i++) value += horizontal[((weights.Start + i) * targetWidth + x) * 3 + c] * (long)Math.Round(weights.Values[i] * precision, MidpointRounding.AwayFromZero);
            var pixel = (byte)Math.Clamp(value >> 22, 0, 255);
            var patch = y / 16 * columns + x / 16;
            patches[patch * 768 + ((y % 16) * 16 + x % 16) * 3 + c] = ((float)(pixel / 255d) - .5f) / .5f;
        }
        return new(patches, mask, ResizePositions(learnedPositions, rows, columns), rows, columns);
    }

    public static float[] ResizePositions(float[] learned, int rows, int columns)
    {
        var wx = Weights(16, columns); var wy = Weights(16, rows);
        var horizontal = new float[16 * columns * 768];
        for (var y = 0; y < 16; y++) for (var x = 0; x < columns; x++) for (var c = 0; c < 768; c++)
        {
            var weights = wx[x]; float value = 0;
            for (var i = 0; i < weights.Values.Length; i++) value += learned[(y * 16 + weights.Start + i) * 768 + c] * (float)weights.Values[i];
            horizontal[(y * columns + x) * 768 + c] = value;
        }
        var positions = new float[256 * 768];
        for (var y = 0; y < rows; y++) for (var x = 0; x < columns; x++) for (var c = 0; c < 768; c++)
        {
            var weights = wy[y]; float value = 0;
            for (var i = 0; i < weights.Values.Length; i++) value += horizontal[((weights.Start + i) * columns + x) * 768 + c] * (float)weights.Values[i];
            positions[(y * columns + x) * 768 + c] = value;
        }
        for (var patch = rows * columns; patch < 256; patch++) Array.Copy(positions, 0, positions, patch * 768, 768);
        return positions;
    }

    private sealed record FilterWeights(int Start, double[] Values);
    private static FilterWeights[] Weights(int source, int target)
    {
        var result = new FilterWeights[target]; var scale = source / (double)target; var support = Math.Max(1, scale);
        for (var i = 0; i < target; i++)
        {
            var center = (i + .5) * scale;
            var start = Math.Max(0, (int)(center - support + .5));
            var end = Math.Min(source, (int)(center + support + .5));
            var weights = new double[end - start]; double total = 0;
            for (var j = 0; j < weights.Length; j++) { weights[j] = Math.Max(0, 1 - Math.Abs((start + j - center + .5) / support)); total += weights[j]; }
            for (var j = 0; j < weights.Length; j++) weights[j] /= total;
            result[i] = new(start, weights);
        }
        return result;
    }
}
