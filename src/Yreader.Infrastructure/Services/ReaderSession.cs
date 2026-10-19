using Yreader.Core.Abstractions;
using Yreader.Core.Models;
using Yreader.Core.Services;

namespace Yreader.Infrastructure.Services;

public sealed class ReaderSession(IBookParser parser, IReadingRepository repository) : IReaderSession
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public event EventHandler? Changed;

    public BookRecord? CurrentBook { get; private set; }

    public BookDocument? CurrentDocument { get; private set; }

    public ReadingLocator? CurrentLocator { get; private set; }

    public async Task OpenAsync(BookRecord book, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(book.SourcePath))
            {
                await repository.UpdateBookAvailabilityAsync(book.Id, false, cancellationToken);
                throw new FileNotFoundException("源文件不可用，请重新定位。", book.SourcePath);
            }

            var document = await parser.ParseAsync(book.SourcePath, book.TextEncoding, cancellationToken);
            var saved = await repository.GetReadingLocatorAsync(book.Id, cancellationToken);
            CurrentBook = book;
            CurrentDocument = document;
            CurrentLocator = saved is null
                ? ReadingPositionResolver.Create(document, book.Id, document.Chapters.FirstOrDefault()?.Key ?? string.Empty, 0)
                : ReadingPositionResolver.Resolve(document, saved) with { BookId = book.Id };
            var status = CurrentLocator.Percentage >= 0.999 ? ReadingStatus.Finished : ReadingStatus.Reading;
            await repository.UpdateBookOpenedAsync(book.Id, CurrentLocator.Percentage, status, cancellationToken);
            Changed?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task MoveToAsync(string chapterKey, int characterOffset = 0, CancellationToken cancellationToken = default)
    {
        if (CurrentBook is null || CurrentDocument is null)
        {
            return;
        }

        CurrentLocator = ReadingPositionResolver.Create(CurrentDocument, CurrentBook.Id, chapterKey, characterOffset);
        await SaveAsync(cancellationToken);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        if (CurrentBook is null || CurrentLocator is null)
        {
            return;
        }

        var locator = CurrentLocator with { UpdatedAt = DateTimeOffset.UtcNow };
        CurrentLocator = locator;
        await repository.SaveReadingLocatorAsync(locator, cancellationToken);
        var status = locator.Percentage >= 0.999 ? ReadingStatus.Finished : ReadingStatus.Reading;
        await repository.UpdateBookOpenedAsync(CurrentBook.Id, locator.Percentage, status, cancellationToken);
    }
}
