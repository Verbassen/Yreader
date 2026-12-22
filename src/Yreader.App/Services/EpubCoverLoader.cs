using System.IO.Compression;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;
using Yreader.Core.Models;

namespace Yreader.App.Services;

public static class EpubCoverLoader
{
    private static readonly SemaphoreSlim Workers = new(2);
    private const int MaxEdge = 544; // Double the height of the largest shelf tile.
    private readonly record struct CacheKey(string Path, long Length, DateTime ModifiedUtc);
    private static readonly Dictionary<CacheKey, BitmapSource?> Cache = [];
    private static readonly Queue<CacheKey> InsertionOrder = [];

    public static async Task<BitmapSource?> LoadAsync(BookRecord book, bool showCovers, CancellationToken token)
    {
        if (!showCovers || !book.SourceAvailable || book.Format != BookFormat.Epub ||
            !Path.IsPathFullyQualified(book.SourcePath) || book.SourcePath[1] != ':') return null;
        await Workers.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => LoadThumbnail(book.SourcePath, token), token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            // An unreadable book or unsupported image should never prevent browsing the shelf.
            return null;
        }
        finally { Workers.Release(); }
    }

    private static BitmapSource? LoadThumbnail(string path, CancellationToken token)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length > 512L * 1024 * 1024) return null;
        var key = new CacheKey(path, file.Length, file.LastWriteTimeUtc);
        lock (Cache)
            if (Cache.TryGetValue(key, out var previous)) return previous;

        var result = ReadCover(path, token);
        token.ThrowIfCancellationRequested();
        lock (Cache)
        {
            if (Cache.TryAdd(key, result))
            {
                InsertionOrder.Enqueue(key);
                if (InsertionOrder.Count > 48) Cache.Remove(InsertionOrder.Dequeue());
            }
            return Cache[key];
        }
    }

    private static BitmapSource? ReadCover(string path, CancellationToken token)
    {
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var archive = new ZipArchive(file, ZipArchiveMode.Read);
        var container = ReadXml(archive.GetEntry("META-INF/container.xml"));
        var package = Resolve(archive, "", (string?)container?.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path"));
        if (package is null || ReadXml(package) is not { } opf) return null;
        foreach (var href in CoverReferences(opf).Distinct().Take(8))
        {
            token.ThrowIfCancellationRequested();
            if (Resolve(archive, package.FullName, href) is not { } entry) continue;
            try
            {
                if (Path.GetExtension(entry.Name).ToLowerInvariant() is ".html" or ".xhtml" or ".htm" or ".svg")
                {
                    var page = ReadXml(entry);
                    if (page is null) continue;
                    foreach (var element in page.Descendants().Where(e => e.Name.LocalName is "img" or "image").Take(4))
                    {
                        var src = element.Attributes().FirstOrDefault(a => a.Name.LocalName is "src" or "href")?.Value;
                        token.ThrowIfCancellationRequested();
                        if (TryDecode(Resolve(archive, entry.FullName, src)) is { } embedded) return embedded;
                    }
                }
                else if (TryDecode(entry) is { } image) return image;
            }
            catch (Exception ex) when (ex is XmlException or IOException or InvalidDataException)
            {
                // A broken cover declaration may be followed by a working EPUB 2 alternative.
            }
        }
        return null;
    }

    private static IEnumerable<string> CoverReferences(XElement opf)
    {
        static bool IsCover(string? name) => string.Equals(name, "cover", StringComparison.OrdinalIgnoreCase);
        var items = opf.Descendants().Where(e => e.Name.LocalName == "item").ToArray();
        foreach (var item in items)
            if (((string?)item.Attribute("properties"))?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                    .Contains("cover-image") == true && item.Attribute("href") is { } path)
                yield return path.Value;

        var id = (string?)opf.Descendants().FirstOrDefault(e =>
            e.Name.LocalName == "meta" && IsCover((string?)e.Attribute("name")))?.Attribute("content");
        if (!string.IsNullOrWhiteSpace(id))
            yield return (string?)items.FirstOrDefault(e => (string?)e.Attribute("id") == id)?.Attribute("href") ?? id;

        foreach (var reference in opf.Descendants().Where(e => e.Name.LocalName == "reference"))
            if (IsCover((string?)reference.Attribute("type")) && reference.Attribute("href") is { } path)
                yield return path.Value;

        // Older exporters sometimes only supply a descriptive manifest ID or file name.
        foreach (var item in items)
            if (item.Attribute("href") is { } path && (IsCover((string?)item.Attribute("id")) ||
                IsCover(Path.GetFileNameWithoutExtension(path.Value)) ||
                string.Equals((string?)item.Attribute("id"), "cover-image", StringComparison.OrdinalIgnoreCase)))
                yield return path.Value;
    }

    // Resolve only within this ZIP. Never pass an OPF or XHTML reference to a URI loader.
    private static ZipArchiveEntry? Resolve(ZipArchive archive, string parent, string? href)
    {
        if (string.IsNullOrWhiteSpace(href)) return null;
        var path = Uri.UnescapeDataString(href.Trim().Split('?', '#')[0]).Replace('\\', '/');
        if (path.Contains(':') || path.StartsWith("//", StringComparison.Ordinal)) return null;
        var parts = new List<string>();
        if (!path.StartsWith('/')) path = parent[..(parent.LastIndexOf('/') + 1)] + path;
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part != "..") parts.Add(part);
            else if (parts.Count == 0) return null;
            else parts.RemoveAt(parts.Count - 1);
        }
        var name = string.Join('/', parts);
        return archive.GetEntry(name) ?? archive.Entries.FirstOrDefault(e =>
            string.Equals(e.FullName, name, StringComparison.OrdinalIgnoreCase));
    }

    private static byte[]? ReadEntry(ZipArchiveEntry? entry, int limit)
    {
        if (entry is null || entry.Length <= 0 || entry.Length > limit) return null;
        using var input = entry.Open();
        var bytes = new byte[(int)entry.Length];
        input.ReadExactly(bytes);
        return bytes;
    }

    private static XElement? ReadXml(ZipArchiveEntry? entry)
    {
        if (ReadEntry(entry, 2 * 1024 * 1024) is not { } bytes) return null;
        using var reader = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersInDocument = bytes.Length
        });
        return XElement.Load(reader);
    }

    private static BitmapSource? TryDecode(ZipArchiveEntry? entry)
    {
        try
        {
            return ReadEntry(entry, 16 * 1024 * 1024) is { } bytes ? Decode(bytes) : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or
            FormatException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    private static BitmapSource? Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var options = BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation;
        var frame = BitmapDecoder.Create(stream, options, BitmapCacheOption.None).Frames[0];
        var width = frame.PixelWidth;
        var height = frame.PixelHeight;
        if (width < 1 || height < 1 || (long)width * height > 32_000_000 || Math.Max(width, height) > 16384)
            return null;

        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        if (Math.Max(width, height) > MaxEdge)
        {
            if (width > height) image.DecodePixelWidth = MaxEdge;
            else image.DecodePixelHeight = MaxEdge;
        }
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        // Keep only the thumbnail pixels, never the compressed stream or decoder.
        var thumbnail = new WriteableBitmap(image);
        thumbnail.Freeze();
        return thumbnail;
    }
}
