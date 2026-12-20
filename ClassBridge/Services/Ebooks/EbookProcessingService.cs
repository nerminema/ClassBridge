using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using UglyToad.PdfPig;

namespace ClassBridge.Services.Ebooks;

// Turns a PDF material into ebook pages in the background: every page is
// drawn as a JPEG (so students never receive the PDF) and its text is
// scanned for the places a student should write.
public sealed class EbookProcessingService(
    IServiceScopeFactory scopes,
    ILogger<EbookProcessingService> logger) : BackgroundService
{
    public const int MaxPages = 150;
    public const long MaxPdfBytes = 150L * 1024 * 1024;

    private const int RenderDpi = 120;
    private const int JpegQuality = 80;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);

            using var timer = new PeriodicTimer(Interval);

            do
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "Ebook processing run failed.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var factory = scope.ServiceProvider
            .GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
        var files = scope.ServiceProvider.GetRequiredService<DbFileStore>();

        while (!cancellationToken.IsCancellationRequested)
        {
            int ebookId;

            await using (var context = await factory.CreateDbContextAsync(cancellationToken))
            {
                ebookId = await context.Ebooks
                    .Where(ebook => ebook.Status == EbookStatus.Processing)
                    .OrderBy(ebook => ebook.CreatedAtUtc)
                    .Select(ebook => ebook.Id)
                    .FirstOrDefaultAsync(cancellationToken);
            }

            if (ebookId == 0)
            {
                return;
            }

            await ProcessAsync(
                factory,
                files,
                ebookId,
                cancellationToken,
                scope.ServiceProvider.GetRequiredService<EbookUploadAdvisor>());
        }
    }

    // Public so the first conversion can also be run on demand (and tested).
    public async Task ProcessAsync(
        IDbContextFactory<ApplicationDbContext> factory,
        DbFileStore files,
        int ebookId,
        CancellationToken cancellationToken,
        EbookUploadAdvisor? advisor = null)
    {
        var savedKeys = new List<string>();

        try
        {
            await using var context = await factory.CreateDbContextAsync(cancellationToken);

            var ebook = await context.Ebooks
                .Include(e => e.Material)
                .FirstOrDefaultAsync(e => e.Id == ebookId, cancellationToken);

            if (ebook is null || ebook.Status != EbookStatus.Processing)
            {
                return;
            }

            var pdf = await ReadPdfAsync(files, ebook, cancellationToken);

            // Pages from an earlier attempt are replaced.
            context.EbookPages.RemoveRange(
                context.EbookPages.Where(page => page.EbookId == ebook.Id));

            using var document = PdfDocument.Open(pdf.ToArray());

            if (document.NumberOfPages > MaxPages)
            {
                throw new InvalidOperationException(
                    $"This PDF has {document.NumberOfPages} pages; the limit is {MaxPages}. Split it and try again.");
            }

            var pages = new List<EbookPage>();
            var candidates = new List<UploadCandidate>();
            var candidateFields = new Dictionary<string, EbookField>();

            for (var number = 1; number <= document.NumberOfPages; number++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var page = document.GetPage(number);
                var box = page.CropBox.Bounds;

                var key = DbFileStore.Key(
                    DbFileStore.EbooksArea,
                    ebook.WorkspaceId,
                    $"{ebook.Id}-{number}-{Guid.NewGuid():N}.jpg");

                int widthPx, heightPx;

                pdf.Position = 0;

                using (var bitmap = PDFtoImage.Conversion.ToImage(
                           pdf,
                           page: number - 1,
                           leaveOpen: true,
                           options: new PDFtoImage.RenderOptions(Dpi: RenderDpi)))
                {
                    widthPx = bitmap.Width;
                    heightPx = bitmap.Height;

                    using var image = SKImage.FromBitmap(bitmap);
                    using var data = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
                    using var stream = data.AsStream();

                    await files.SaveAsync(
                        key,
                        stream,
                        long.MaxValue,
                        "A page image is too large.",
                        cancellationToken);

                    savedKeys.Add(key);
                }

                var entry = new EbookPage
                {
                    EbookId = ebook.Id,
                    PageNumber = number,
                    ImageName = Path.GetFileName(key),
                    WidthPx = widthPx,
                    HeightPx = heightPx
                };

                var read = PdfPageReader.Read(page);

                entry.HasText = read.Words.Count >= 5;

                var order = 0;

                foreach (var found in EbookFieldDetector.Detect(
                             read.Words, read.Rules, read.Bars, box.Width, box.Height, $"p{number}"))
                {
                    entry.Fields.Add(new EbookField
                    {
                        Kind = found.Kind,
                        X = found.X,
                        Y = found.Y,
                        Width = found.Width,
                        Height = found.Height,
                        Label = found.Label,
                        GroupKey = found.GroupKey,
                        Points = 1,
                        Order = order++
                    });
                }

                // Which written answers take an uploaded photo or PDF of the
                // working. Text next to a space is what the AI reads.
                var backwards = EbookQuestionText.IsArabicBackwards(read.Words);

                foreach (var written in entry.Fields.Where(f => f.Kind == EbookFieldKind.Written))
                {
                    var boundary = entry.Fields
                        .Where(o => o != written && o.Y + o.Height <= written.Y + 0.001)
                        .Select(o => o.Y + o.Height)
                        .DefaultIfEmpty(0)
                        .Max();

                    var text = EbookQuestionText.Above(
                        read.Words, written.Y, Math.Max(boundary, written.Y - 0.2), backwards);

                    if (text.Length > 0)
                    {
                        written.QuestionText = text.Length > 500 ? text[..500] : text;

                        var candidateKey = $"p{number}-{candidates.Count}";
                        candidates.Add(new UploadCandidate(candidateKey, text, written.Height));
                        candidateFields[candidateKey] = written;
                    }
                }

                pages.Add(entry);
            }

            if (advisor is not null && candidates.Count > 0)
            {
                var decisions = await advisor.DecideAsync(candidates, cancellationToken);

                foreach (var (candidateKey, upload) in decisions)
                {
                    candidateFields[candidateKey].AllowUpload = upload;
                }
            }

            context.EbookPages.AddRange(pages);
            ebook.PageCount = pages.Count;
            ebook.Status = EbookStatus.Ready;
            ebook.ErrorMessage = null;

            await context.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            RemoveFiles(files, savedKeys);
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Ebook {EbookId} could not be processed.", ebookId);
            RemoveFiles(files, savedKeys);

            await using var context = await factory.CreateDbContextAsync(CancellationToken.None);
            var ebook = await context.Ebooks.FindAsync(ebookId);

            if (ebook is not null)
            {
                ebook.Status = EbookStatus.Failed;
                ebook.ErrorMessage = FriendlyError(exception);
                await context.SaveChangesAsync(CancellationToken.None);
            }
        }
    }

    private static async Task<MemoryStream> ReadPdfAsync(
        DbFileStore files,
        Ebook ebook,
        CancellationToken cancellationToken)
    {
        if (ebook.Material.SizeBytes > MaxPdfBytes)
        {
            throw new InvalidOperationException(
                $"This PDF is larger than {MaxPdfBytes / 1024 / 1024} MB.");
        }

        await using var source = files.Open(DbFileStore.Key(
                                     DbFileStore.MaterialsArea,
                                     ebook.WorkspaceId,
                                     ebook.Material.StoredFileName))
                                 ?? throw new InvalidOperationException(
                                     "The PDF file could not be found.");

        var copy = new MemoryStream();
        await source.CopyToAsync(copy, cancellationToken);
        copy.Position = 0;

        return copy;
    }

    private static void RemoveFiles(DbFileStore files, List<string> keys)
    {
        foreach (var key in keys)
        {
            files.TryDelete(key);
        }
    }

    private static string FriendlyError(Exception exception) =>
        exception is InvalidOperationException or System.ComponentModel.DataAnnotations.ValidationException
            ? exception.Message
            : "This PDF could not be converted. It may be damaged or password protected.";
}
