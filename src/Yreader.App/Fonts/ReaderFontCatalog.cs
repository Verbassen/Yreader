using System.Collections.Concurrent;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using Yreader.Core.Models;

namespace Yreader.App.Fonts;

public sealed record ReaderFont(string Id, string Name, string Family, bool Available, string? AssetId = null)
{
    public bool CanDownload => !Available && AssetId is not null;
    public string Availability => Available ? "本机可用" : CanDownload ? "可下载" : "未安装，暂无法自动获取";
    public override string ToString() => $"{Name}（{Availability}）";
}

public sealed record FontDownload(string Id, string Name, string Family, string Repository, string FileName, string? FontUrl = null, string? LicenseUrl = null)
{
    public Uri FontUri => new(FontUrl ?? $"https://raw.githubusercontent.com/adobe-fonts/{Repository}/release/OTF/SimplifiedChinese/{FileName}");
    public Uri LicenseUri => new(LicenseUrl ?? $"https://raw.githubusercontent.com/adobe-fonts/{Repository}/release/LICENSE.txt");
}

/// <summary>One catalog shared by preview, settings and the reader. Downloads never register system fonts.</summary>
public sealed class ReaderFontCatalog
{
    public static IReadOnlyList<FontDownload> Downloads { get; } =
    [
        new("source-han-sans-sc", "思源黑体", "Source Han Sans SC", "source-han-sans", "SourceHanSansSC-Regular.otf"),
        new("source-han-serif-sc", "思源宋体", "Source Han Serif SC", "source-han-serif", "SourceHanSerifSC-Regular.otf"),
        .. LoadOpenFontDownloads()
    ];
    private static IReadOnlyList<FontDownload> LoadOpenFontDownloads()
    {
        using var resource = typeof(ReaderFontCatalog).Assembly.GetManifestResourceStream("Yreader.App.Assets.font-downloads.json")
            ?? throw new InvalidDataException("开放字体目录缺失。");
        return JsonSerializer.Deserialize<FontDownload[]>(resource) ?? throw new InvalidDataException("开放字体目录无效。");
    }
    public static ReaderFontCatalog Current { get; private set; } = new(Path.Combine(AppContext.BaseDirectory, "Data"));
    public static void Configure(string dataRoot) => Current = new(dataRoot);
    private readonly string _root;
    private readonly IReadOnlyList<FontDownload> _downloads;
    private readonly Func<HttpClient> _httpClient;
    private readonly ConcurrentDictionary<string, FontFamily> _families = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _downloadGate = new(1, 1);
    private Task<IReadOnlyList<ReaderFont>>? _choices;
    private readonly object _choicesLock = new();
    private readonly Dictionary<string, (long Length, long Modified)> _validated = new(StringComparer.Ordinal);

    public ReaderFontCatalog(string dataRoot, IReadOnlyList<FontDownload>? downloads = null, Func<HttpClient>? httpClient = null)
    {
        _root = Path.Combine(dataRoot, "Fonts");
        _downloads = downloads ?? Downloads;
        _httpClient = httpClient ?? (() => new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(3) });
    }

    public bool IsAssetAvailable(string id) => TryResolveAsset(id, out _);

    public Task<IReadOnlyList<ReaderFont>> GetChoicesAsync()
    {
        lock (_choicesLock) return _choices ??= Task.Run<IReadOnlyList<ReaderFont>>(() =>
        {
            var installed = System.Windows.Media.Fonts.SystemFontFamilies.Select(f =>
            {
                var display = f.FamilyNames.FirstOrDefault(p => p.Key.IetfLanguageTag.Equals("zh-cn", StringComparison.OrdinalIgnoreCase)).Value
                    ?? f.FamilyNames.FirstOrDefault(p => p.Key.IetfLanguageTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase)).Value ?? f.Source;
                return new ReaderFont(f.Source, display, f.Source, true);
            }).OrderBy(f => f.Name, StringComparer.CurrentCulture).ToList();
            foreach (var item in _downloads)
            {
                var valid = TryResolveAsset(item.Id, out _);
                if (valid || !installed.Any(f => MatchesName(f.Family, item.Family)))
                    installed.Add(new(item.Id, item.Name, item.Family, valid, item.Id));
            }
            return installed;
        });
    }

    public FontFamily Resolve(ReaderAppearanceSettings appearance) => Resolve(appearance.FontFamily, appearance.FontAssetId);

    public FontFamily ResolveForReading(ReaderAppearanceSettings appearance) => FontFallback.ForReading(Resolve(appearance));

    public static ReaderFont ReportedFont(IReadOnlyList<ReaderFont> choices, string name) =>
        choices.FirstOrDefault(f => MatchesName(f.Family, name) || MatchesName(f.Name, name))
        ?? new("reported:" + name, name, name, false);

    public FontFamily Resolve(string family, string? assetId = null)
    {
        if (assetId is not null && TryResolveAsset(assetId, out var asset)) return asset;
        return _families.GetOrAdd(family, name => new FontFamily(name));
    }

    public FontFamily Resolve(ReaderFont font)
    {
        if (font.AssetId is not null)
        {
            if (TryResolveAsset(font.AssetId, out var asset)) return asset;
            throw new InvalidOperationException("字体尚未下载或文件不可用，请先下载或选择本机字体。");
        }
        return Resolve(font.Family);
    }

    private bool TryResolveAsset(string id, out FontFamily font)
    {
        font = null!;
        var item = _downloads.FirstOrDefault(d => d.Id == id);
        if (item is null) return false;
        var path = Path.Combine(_root, item.Id, item.FileName);
        if (!File.Exists(path)) return false;
        lock (_validated)
        {
            var info = new FileInfo(path);
            var fileState = (info.Length, info.LastWriteTimeUtc.Ticks);
            if (!_validated.TryGetValue(id, out var previous) || previous != fileState)
            {
                try
                {
                    var stamp = JsonSerializer.Deserialize<FontStamp>(File.ReadAllText(Path.Combine(_root, item.Id, "font.json")));
                    if (stamp is null || stamp.Length != new FileInfo(path).Length
                        || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(stamp.Sha256), SHA256.HashData(File.ReadAllBytes(path)))) return false;
                    _validated[id] = fileState;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException) { return false; }
            }
        }
        font = _families.GetOrAdd("asset:" + id, _ => new FontFamily(new Uri(Path.GetDirectoryName(path)! + Path.DirectorySeparatorChar), "./#" + item.Family));
        return true;
    }

    public async Task<ReaderFont> DownloadAsync(ReaderFont choice, IProgress<double> progress, CancellationToken cancellationToken)
    {
        var item = _downloads.FirstOrDefault(d => d.Id == choice.AssetId) ?? throw new InvalidOperationException("此字体不在自动获取目录中，请选择本机字体。");
        await _downloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? temporary = null;
        try
        {
            if (TryResolveAsset(item.Id, out _)) return choice with { Available = true };
            var directory = Path.Combine(_root, item.Id);
            Directory.CreateDirectory(directory);
            temporary = Path.Combine(directory, ".pending-" + Guid.NewGuid().ToString("N") + Path.GetExtension(item.FileName));
            using var client = _httpClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Yreader/" + typeof(ReaderFontCatalog).Assembly.GetName().Version?.ToString(3));
            var license = await client.GetStringAsync(item.LicenseUri, cancellationToken).ConfigureAwait(false);
            if (!license.Contains("SIL OPEN FONT LICENSE", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("字体来源未返回有效的开放字体许可。");
            using var response = await client.GetAsync(item.FontUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            const long limit = 64 * 1024 * 1024;
            var expected = response.Content.Headers.ContentLength;
            if (expected is <= 0 or > limit) throw new InvalidDataException("字体文件大小无效。");
            long total = 0;
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                var buffer = new byte[65536];
                int count;
                while ((count = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += count;
                    if (total > limit) throw new InvalidDataException("字体文件超过允许大小。");
                    await target.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                    progress.Report(expected is > 0 ? (double)total / expected.Value : -1);
                }
            }
            if (total < 1024 || (expected.HasValue && total != expected.Value)) throw new InvalidDataException("字体下载不完整。");
            var glyph = new GlyphTypeface(new Uri(temporary, UriKind.Absolute));
            if (!glyph.FamilyNames.Values.Any(n => MatchesName(n, item.Family))) throw new InvalidDataException("下载的字体与所选字体不一致。");
            cancellationToken.ThrowIfCancellationRequested();
            var hash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(temporary, cancellationToken).ConfigureAwait(false)));
            var targetPath = Path.Combine(directory, item.FileName);
            File.Move(temporary, targetPath, overwrite: true);
            temporary = null;
            await File.WriteAllTextAsync(Path.Combine(directory, "LICENSE.txt"), license, cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(directory, "font.json"), JsonSerializer.Serialize(new FontStamp(hash, total)), cancellationToken).ConfigureAwait(false);
            lock (_validated) _validated.Remove(item.Id);
            _families.TryRemove("asset:" + item.Id, out _);
            if (!TryResolveAsset(item.Id, out _)) throw new InvalidDataException("字体校验失败，原阅读样式保持不变。");
            lock (_choicesLock) _choices = null;
            return choice with { Available = true };
        }
        finally
        {
            if (temporary is not null && File.Exists(temporary)) File.Delete(temporary); // One explicitly named incomplete file.
            _downloadGate.Release();
        }
    }

    public static bool MatchesName(string left, string right) => string.Equals(NormalizeName(left), NormalizeName(right), StringComparison.OrdinalIgnoreCase);

    private static string NormalizeName(string name) => name.Replace(" ", "") switch
    {
        "宋体" => "SimSun", "新宋体" => "NSimSun", "黑体" => "SimHei", "楷体" => "KaiTi", "仿宋" => "FangSong",
        "微软雅黑" => "MicrosoftYaHei", "微软雅黑UI" => "MicrosoftYaHeiUI", "等线" => "DengXian",
        "思源黑体" or "思源黑体SC" or "思源黑体CN" => "SourceHanSansSC",
        "思源宋体" or "思源宋体SC" or "思源宋体CN" => "SourceHanSerifSC",
        var value => value
    };

    public static bool Covers(FontFamily family, string text)
    {
        var typeface = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        if (!typeface.TryGetGlyphTypeface(out var glyph)) return false;
        return text.EnumerateRunes().Where(r => !System.Text.Rune.IsWhiteSpace(r) && !System.Text.Rune.IsControl(r))
            .All(r => glyph.CharacterToGlyphMap.TryGetValue(r.Value, out var index) && index != 0);
    }

    private sealed record FontStamp(string Sha256, long Length);
}
