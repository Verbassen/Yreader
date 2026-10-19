using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Yreader.App.Fonts;

/// <summary>Fixed FontID weights, CPU-only session. Official positional resize is supplied as a separate tensor.</summary>
public sealed class FontIdClassifier(string directory) : IFontClassifier, IDisposable
{
    public const string Revision = "bd6f54235e84e3b06a829158fa6fad829a74233d";
    public static FontIdClassifier Current { get; } = new(Path.Combine(AppContext.BaseDirectory, "Models", "fontid"));
    private readonly SemaphoreSlim _gate = new(1, 1);
    private InferenceSession? _session;
    private ModelFontIdentity[]? _labels;
    private float[]? _positions;
    private bool _disposed;
    public int InferenceCount { get; private set; }
    private static readonly Dictionary<string, string> Hashes = new()
    {
        ["model.onnx"] = "7F7D61DAB5C325DB799E7314870148F1D829C9DFB3762B887C790A1C74C13D95",
        ["positions.f32"] = "3D937641B24BFC95EB7DFAAFBD3E768186468639ED52AA7170B6A485118712ED",
        ["labels.json"] = "7C3CE2C2E0F2BEBB1DF47B6199EA1653705F5530313F82ADED14BC5770FE277C",
        ["class_mappings.json"] = "AFE4810E5BD2DCA533124B443773BDA964C8A193DF528D7169DB83755765469D",
        ["config.json"] = "20A9EDEB6BF51CA18DCBD911909A6EC2F817991F8F15CD275686EEC236A5EF0B",
        ["preprocessor_config.json"] = "FDB14028418AFCFF00C4F50E1408A3D37FBC2C30FCAFEA3D64F3D56AEBEC794F"
    };

    public async Task<FontModelResult> ClassifyAsync(FontSample sample, FontTextGroup group, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                ObjectDisposedException.ThrowIf(_disposed, this); token.ThrowIfCancellationRequested();
                var cold = _session is null; var watch = Stopwatch.StartNew();
                if (cold) Load(token);
                var loadMs = cold ? watch.Elapsed.TotalMilliseconds : 0;
                token.ThrowIfCancellationRequested();
                var input = FontIdPreprocessor.Create(sample, group, _positions!);
                using var options = new RunOptions();
                using var registration = token.Register(() => options.Terminate = true);
                watch.Restart();
                try
                {
                    using var output = _session!.Run(new[]
                    {
                        NamedOnnxValue.CreateFromTensor("pixel_values", new DenseTensor<float>(input.PixelValues, [1,256,768])),
                        NamedOnnxValue.CreateFromTensor("pixel_attention_mask", new DenseTensor<long>(input.AttentionMask, [1,256])),
                        NamedOnnxValue.CreateFromTensor("position_embeddings", new DenseTensor<float>(input.PositionEmbeddings, [1,256,768]))
                    }, ["font"], options);
                    var logits = output.Single().AsTensor<float>().ToArray();
                    token.ThrowIfCancellationRequested();
                    if (logits.Length != 75 || logits.Any(value => !float.IsFinite(value))) throw new InvalidDataException("FontID 返回无效结果。");
                    InferenceCount++;
                    var predictions = Enumerable.Range(0, 75).OrderByDescending(i => logits[i]).Take(3)
                        .Select((i, rank) => new ModelFontPrediction(_labels![i], rank + 1)).ToArray();
                    return new FontModelResult(predictions, loadMs, watch.Elapsed.TotalMilliseconds, "FontID");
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
            if (Convert.ToHexString(SHA256.HashData(file)) != pair.Value) throw new InvalidDataException("FontID 资源校验失败。");
        }
        var labels = JsonSerializer.Deserialize<ModelFontIdentity[]>(File.ReadAllText(Path.Combine(directory, "labels.json")))
            ?? throw new InvalidDataException("FontID 类别缺失。");
        using var mappings = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "class_mappings.json")));
        var fontMap = mappings.RootElement.GetProperty("font");
        if (labels.Length != 75 || Enumerable.Range(0,75).Any(i => labels[i].ClassName != fontMap.GetProperty(i.ToString(System.Globalization.CultureInfo.InvariantCulture)).GetString()))
            throw new InvalidDataException("FontID 类别顺序不一致。");
        var positionBytes = File.ReadAllBytes(Path.Combine(directory, "positions.f32"));
        var positions = new float[positionBytes.Length / 4]; Buffer.BlockCopy(positionBytes, 0, positions, 0, positionBytes.Length);
        if (positions.Length != 256 * 768 || positions.Any(value => !float.IsFinite(value))) throw new InvalidDataException("FontID 位置编码无效。");
        OrtEnv.Instance().DisableTelemetryEvents();
        using var options = new SessionOptions { IntraOpNumThreads = 2, InterOpNumThreads = 1, ExecutionMode = ExecutionMode.ORT_SEQUENTIAL };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        options.AddSessionConfigEntry("session.inter_op.allow_spinning", "0");
        var session = new InferenceSession(Path.Combine(directory,"model.onnx"), options);
        try
        {
            Check("pixel_values", typeof(float), [1,256,768], session.InputMetadata);
            Check("position_embeddings", typeof(float), [1,256,768], session.InputMetadata);
            Check("pixel_attention_mask", typeof(long), [1,256], session.InputMetadata);
            Check("font", typeof(float), [1,75], session.OutputMetadata);
            if (session.InputMetadata.Count != 3 || session.OutputMetadata.Count != 3) throw new InvalidDataException("FontID 输入输出数量不一致。");
            token.ThrowIfCancellationRequested();
            _labels = labels; _positions = positions; _session = session;
        }
        catch { session.Dispose(); throw; }
    }

    private static void Check(string name, Type type, int[] dimensions, IReadOnlyDictionary<string, NodeMetadata> metadata)
    {
        if (!metadata.TryGetValue(name, out var value) || value.ElementType != type || !value.Dimensions.SequenceEqual(dimensions))
            throw new InvalidDataException("FontID 输入输出不兼容。");
    }

    public void Dispose()
    {
        _gate.Wait();
        try { _disposed = true; _session?.Dispose(); _session = null; }
        finally { _gate.Release(); }
        GC.SuppressFinalize(this);
    }
}
