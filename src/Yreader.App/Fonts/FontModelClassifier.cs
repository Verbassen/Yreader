using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Yreader.App.Fonts;

public sealed record ModelFontIdentity(string ClassName, string FileName, string Family, string Variant, string MappingSource);
public sealed record ModelFontPrediction(ModelFontIdentity Identity, int Rank);
public sealed record FontModelResult(IReadOnlyList<ModelFontPrediction> Predictions, double LoadMs, double InferenceMs, string ModelName = "Storia");

public interface IFontClassifier
{
    Task<FontModelResult> ClassifyAsync(FontSample sample, FontTextGroup group, CancellationToken token);
}

/// <summary>Offline, on-demand CPU session. One inference at a time; no screenshot persistence.</summary>
public sealed class FontModelClassifier(string directory) : IFontClassifier, IDisposable
{
    public static FontModelClassifier Current { get; } = new(Path.Combine(AppContext.BaseDirectory, "Models", "font-classify"));
    public const string Revision = "86a4e773157cfc4db41844742851385bd5e5d1ca";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private InferenceSession? _session;
    private ModelFontIdentity[]? _labels;
    private bool _disposed;
    public int InferenceCount { get; private set; }
    private static readonly Dictionary<string, string> Hashes = new()
    {
        ["model.onnx"] = "44AA3D46804AA55B7841A0EB6DCC9BB72BADD6D01645E5C7448A70525655B7B6",
        ["model_config.yaml"] = "EB33DD3ED758879CF555923AE1C5AF08F067995EEE4EBD54D269CFB4ED905F79",
        ["fonts_mapping.yaml"] = "54678C2A265DFE68AFEAC5BB8938F084B66A3E413B3E95DD7EDB5F9D4EA706A9",
        ["labels.json"] = "CDC39386C991854AF75457414BD2F1C2AEE70E7469A56FD87D56703A9A273D85"
    };

    public async Task<FontModelResult> ClassifyAsync(FontSample sample, FontTextGroup group, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                token.ThrowIfCancellationRequested();
                var load = Stopwatch.StartNew();
                var cold = _session is null;
                if (cold) Load(token);
                var loadMs = cold ? load.Elapsed.TotalMilliseconds : 0;
                token.ThrowIfCancellationRequested();
                var tensor = new DenseTensor<float>(FontModelPreprocessor.Create(sample, group), [1, 3, 320, 320]);
                using var options = new RunOptions();
                using var registration = token.Register(() => options.Terminate = true);
                var watch = Stopwatch.StartNew();
                try
                {
                    using var outputs = _session!.Run([NamedOnnxValue.CreateFromTensor("input", tensor)], ["output"], options);
                    var logits = outputs.Single().AsTensor<float>().ToArray();
                    token.ThrowIfCancellationRequested();
                    if (logits.Length != 3473 || logits.Any(value => !float.IsFinite(value)))
                        throw new InvalidDataException("字体模型返回无效结果。");
                    InferenceCount++;
                    // Ranking is evidence only. Never expose softmax as an accuracy percentage.
                    var predictions = Enumerable.Range(0, logits.Length).OrderByDescending(i => logits[i]).Take(3)
                        .Select((i, rank) => new ModelFontPrediction(_labels![i], rank + 1)).ToArray();
                    return new FontModelResult(predictions, loadMs, watch.Elapsed.TotalMilliseconds);
                }
                catch (OnnxRuntimeException) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
            }, token).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private void Load(CancellationToken token)
    {
        foreach (var pair in Hashes)
        {
            token.ThrowIfCancellationRequested();
            using var file = File.OpenRead(Path.Combine(directory, pair.Key));
            if (!Convert.ToHexString(SHA256.HashData(file)).Equals(pair.Value, StringComparison.Ordinal))
                throw new InvalidDataException("字体模型资源校验失败。");
        }
        var labels = JsonSerializer.Deserialize<ModelFontIdentity[]>(File.ReadAllText(Path.Combine(directory, "labels.json")))
            ?? throw new InvalidDataException("字体模型类别缺失。");
        // YAML class order is the sole index authority; mapping files may contain extra entries.
        var classes = File.ReadLines(Path.Combine(directory, "model_config.yaml"))
            .Where(line => line.StartsWith("- ", StringComparison.Ordinal)).Select(line => line[2..]).ToArray();
        if (classes.Length != 3473 || !classes.SequenceEqual(labels.Select(label => label.ClassName))
            || labels.Any(label => string.IsNullOrWhiteSpace(label.FileName)))
            throw new InvalidDataException("字体模型类别顺序不一致。");
        OrtEnv.Instance().DisableTelemetryEvents();
        using var options = new SessionOptions
        {
            IntraOpNumThreads = 2, InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL, GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
        };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        options.AddSessionConfigEntry("session.inter_op.allow_spinning", "0");
        // Microsoft.ML.OnnxRuntime CPU package; do not append GPU execution providers.
        var session = new InferenceSession(Path.Combine(directory, "model.onnx"), options);
        try
        {
            var input = session.InputMetadata.Single(); var output = session.OutputMetadata.Single();
            if (input.Key != "input" || input.Value.ElementType != typeof(float) || !input.Value.Dimensions.SequenceEqual(new[] { 1, 3, 320, 320 })
                || output.Key != "output" || output.Value.ElementType != typeof(float) || !output.Value.Dimensions.SequenceEqual(new[] { 1, 3473 }))
                throw new InvalidDataException("字体模型输入输出不兼容。");
            token.ThrowIfCancellationRequested();
            _labels = labels; _session = session;
        }
        catch { session.Dispose(); throw; }
    }

    public void Dispose()
    {
        _gate.Wait();
        try { _disposed = true; _session?.Dispose(); _session = null; }
        finally { _gate.Release(); }
        GC.SuppressFinalize(this);
    }
}

public static class FontModelPreprocessor
{
    /// <summary>Only retained OCR word pixels are copied; excluded symbols never re-enter via group bounds.</summary>
    public static byte[] ValidPixels(FontSample sample, FontTextGroup group, out int width, out int height, int maxSize = 1024)
    {
        var bounds = group.Bounds;
        if (bounds.X < 0 || bounds.Y < 0 || bounds.Width < 2 || bounds.Height < 2
            || bounds.X + bounds.Width > sample.Width || bounds.Y + bounds.Height > sample.Height)
            throw new InvalidDataException("文字裁片无效。");
        width = Math.Min(bounds.Width, maxSize); height = Math.Min(bounds.Height, maxSize);
        var pixels = new byte[width * height * 4];
        // A tight OCR box can begin on a glyph stroke. Use the dominant background
        // shade (as in the existing visual matcher), never the single corner pixel.
        var histogram = new int[256];
        var representatives = new int[256];
        for (var y = bounds.Y; y < bounds.Y + height; y++) for (var x = bounds.X; x < bounds.X + width; x++)
        {
            var index = (y * sample.Width + x) * 4;
            var shade = (sample.Pixels[index] * 29 + sample.Pixels[index + 1] * 150 + sample.Pixels[index + 2] * 77) >> 8;
            histogram[shade]++; representatives[shade] = index;
        }
        var corner = representatives[Array.IndexOf(histogram, histogram.Max())];
        for (var i = 0; i < pixels.Length; i += 4)
        { pixels[i] = sample.Pixels[corner]; pixels[i + 1] = sample.Pixels[corner + 1]; pixels[i + 2] = sample.Pixels[corner + 2]; pixels[i + 3] = 255; }
        foreach (var word in group.Words.Where(word => FontSampleText.LettersOnly(word.Text).Length > 0))
        {
            var left = Math.Max(bounds.X, word.Bounds.X); var top = Math.Max(bounds.Y, word.Bounds.Y);
            var right = Math.Min(bounds.X + width, word.Bounds.X + word.Bounds.Width);
            var bottom = Math.Min(bounds.Y + height, word.Bounds.Y + word.Bounds.Height);
            for (var y = top; y < bottom; y++)
                if (right > left) Buffer.BlockCopy(sample.Pixels, (y * sample.Width + left) * 4,
                    pixels, ((y - bounds.Y) * width + left - bounds.X) * 4, (right - left) * 4);
        }
        return pixels;
    }

    public static float[] Create(FontSample sample, FontTextGroup group)
    {
        var pixels = ValidPixels(sample, group, out var width, out var height);
        return ResizeNormalize(pixels, width, height);
    }

    public static float[] ResizeNormalize(byte[] bgra, int width, int height)
    {
        if (width < 1 || height < 1 || bgra.Length != checked(width * height * 4)) throw new InvalidDataException("图像尺寸无效。");
        // Official CutMax is a top-left slice, not center crop. ResizeWithPad truncates dimensions.
        var cutWidth = Math.Min(1024, width); var cutHeight = Math.Min(1024, height);
        var ratio = 320d / Math.Max(cutWidth, cutHeight);
        var targetWidth = (int)(cutWidth * ratio); var targetHeight = (int)(cutHeight * ratio);
        if (targetWidth < 1 || targetHeight < 1) throw new InvalidDataException("文字裁片过细，请重选。");
        var left = (320 - targetWidth) / 2; var top = (320 - targetHeight) / 2;
        float[] mean = [.485f * 255, .456f * 255, .406f * 255];
        float[] scale = [1 / (.229f * 255), 1 / (.224f * 255), 1 / (.225f * 255)];
        var result = new float[3 * 320 * 320];
        for (var channel = 0; channel < 3; channel++)
        for (var y = 0; y < 320; y++) for (var x = 0; x < 320; x++)
        {
            var value = 255;
            if (x >= left && x < left + targetWidth && y >= top && y < top + targetHeight)
            {
                // OpenCV INTER_LINEAR half-pixel coordinates and 11-bit interpolation coefficients.
                var sx = (x - left + .5) * cutWidth / targetWidth - .5;
                var sy = (y - top + .5) * cutHeight / targetHeight - .5;
                var ix = (int)Math.Floor(sx); var iy = (int)Math.Floor(sy);
                var fx = sx - ix; var fy = sy - iy;
                if (ix < 0) { ix = 0; fx = 0; } if (ix >= cutWidth - 1) { ix = cutWidth - 1; fx = 0; }
                if (iy < 0) { iy = 0; fy = 0; } if (iy >= cutHeight - 1) { iy = cutHeight - 1; fy = 0; }
                var ax = (int)Math.Round(fx * 2048); var ay = (int)Math.Round(fy * 2048);
                var jx = Math.Min(cutWidth - 1, ix + 1); var jy = Math.Min(cutHeight - 1, iy + 1);
                var c = 2 - channel; // BGRA -> RGB. No grayscale conversion or contrast enhancement.
                var upper = bgra[(iy * width + ix) * 4 + c] * (2048 - ax) + bgra[(iy * width + jx) * 4 + c] * ax;
                var lower = bgra[(jy * width + ix) * 4 + c] * (2048 - ax) + bgra[(jy * width + jx) * 4 + c] * ax;
                value = (int)(((long)upper * (2048 - ay) + (long)lower * ay + (1 << 21)) >> 22);
            }
            result[channel * 320 * 320 + y * 320 + x] = (value - mean[channel]) * scale[channel];
        }
        return result;
    }
}
