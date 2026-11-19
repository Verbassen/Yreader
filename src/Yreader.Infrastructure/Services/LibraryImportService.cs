using System.Security.Cryptography;
using Yreader.Core.Abstractions;
using Yreader.Core.Models;

namespace Yreader.Infrastructure.Services;

public sealed class LibraryImportService(IReadingRepository repository, IBookParser parser)
{
    public async Task<ImportResult> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        var canonicalPath = Path.GetFullPath(path);
        if (!File.Exists(canonicalPath))
        {
            throw new FileNotFoundException("找不到所选书籍。", canonicalPath);
        }

        if (!parser.CanParse(canonicalPath))
        {
            throw new NotSupportedException("仅支持 TXT 与 EPUB 文件。");
        }

        var existing = await repository.GetBookByPathAsync(canonicalPath, cancellationToken);
        if (existing is not null)
        {
            return new ImportResult(existing, true, null);
        }

        var info = new FileInfo(canonicalPath);
        var hash = await ComputeSha256Async(canonicalPath, cancellationToken);
        var duplicate = await repository.FindByHashAsync(hash, canonicalPath, cancellationToken);
        var candidate = new ImportCandidate(
            canonicalPath,
            Path.GetFileNameWithoutExtension(canonicalPath),
            Path.GetExtension(canonicalPath).Equals(".epub", StringComparison.OrdinalIgnoreCase) ? BookFormat.Epub : BookFormat.Txt,
            info.Length,
            info.LastWriteTimeUtc,
            hash);
        var book = await repository.UpsertBookAsync(candidate, cancellationToken);
        return new ImportResult(book, false, duplicate);
    }

    public static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }
}
