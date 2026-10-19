using Yreader.Core.Abstractions;
using Yreader.Core.Models;

namespace Yreader.Infrastructure.Parsing;

public sealed class CompositeBookParser(params IEnumerable<IBookParser> parsers) : IBookParser
{
    private readonly IReadOnlyList<IBookParser> _parsers = parsers.ToArray();

    public bool CanParse(string path) => _parsers.Any(parser => parser.CanParse(path));

    public Task<BookDocument> ParseAsync(string path, string? encodingName = null, CancellationToken cancellationToken = default)
    {
        var parser = _parsers.FirstOrDefault(candidate => candidate.CanParse(path))
            ?? throw new NotSupportedException("仅支持 TXT 与 EPUB 文件。");
        return parser.ParseAsync(path, encodingName, cancellationToken);
    }
}

