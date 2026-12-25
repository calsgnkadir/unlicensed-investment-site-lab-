using Fraud.Domain.OfficialActions;
using Fraud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fraud.Collectors.SpkBulletins;

/// <summary>Okuma çalıştırmasının sayıları. Alan adı yoktur.</summary>
public sealed record SpkExtractSummary(
    int Processed,
    int NoBlock,
    int WithCandidates,
    int NeedsReview,
    int PdfUnreadable,
    int MissingFile,
    int BlockRows,
    int OtherRows,
    int EditedFilesKept)
{
    public bool IsClean => MissingFile == 0;
}

/// <summary>
/// <c>spk-bulletins-extract</c>: İndirilmiş PDF'leri okur ve bülten başına bir aday CSV dosyası yazar
/// (<c>data/private/spk/adaylar/</c>). Ağa çıkmaz. <c>official_actions</c>'a hiçbir şey yazmaz: Etiketi insan onaylar,
/// sonra mevcut içe aktarıcı yükler.
/// </summary>
/// <remarks>
/// Tekrar çalıştırma: Yalnızca içeriği (SHA-256) henüz okunmamış PDF'ler işlenir. Aday dosyası elle düzenlendiyse
/// (özeti toplayıcının yazdığından farklıysa) üstüne yazılmaz; yeni sonuç <c>.yeni.csv</c> dosyasına gider.
/// </remarks>
public sealed class SpkBulletinExtractRunner(
    FraudDbContext db,
    IPdfTextReader reader,
    SpkBlockListExtractor extractor,
    SpkPaths paths,
    PdfReadLimits limits,
    TimeProvider time)
{
    public async Task<SpkExtractSummary> RunAsync(CancellationToken cancellationToken)
    {
        var todo = await db.SpkBulletins
            .Where(b => b.Sha256 != null && (b.ExtractedSha256 == null || b.ExtractedSha256 != b.Sha256))
            .OrderBy(b => b.Year).ThenBy(b => b.Sequence)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        int processed = 0, noBlock = 0, withCandidates = 0, review = 0, unreadable = 0, missing = 0, blockRows = 0, otherRows = 0, kept = 0;
        foreach (var bulletin in todo)
        {
            var pdfPath = paths.Pdf(bulletin);
            var info = new FileInfo(pdfPath);
            if (!info.Exists || info.Length > limits.MaxBytes)
            {
                missing++;
                continue;
            }

            var bytes = await File.ReadAllBytesAsync(pdfPath, cancellationToken).ConfigureAwait(false);
            if (SpkCandidateFile.Sha256(bytes) != bulletin.Sha256)
            {
                // Diskteki dosya indirilen dosya değil: Okunmaz, bir sonraki indirmede düzelir.
                missing++;
                continue;
            }

            var text = await reader.ReadAsync(bytes, cancellationToken).ConfigureAwait(false);
            var extraction = text.Error == PdfReadError.None
                ? extractor.Extract(text.Pages)
                : new BulletinExtraction(null, [], SpkReviewReasons.PdfUnreadable, 0, 0);

            // PDF'deki numara dosya adındaki numarayla aynı olmalı. Değilse ikisi de yazılır, insan karar verir.
            if (extraction.Header is { } h && (h.Year != bulletin.Year || h.Sequence != bulletin.Sequence))
            {
                extraction = extraction with { Reasons = extraction.Reasons | SpkReviewReasons.NumberMismatch };
            }

            string? fileSha = null;
            if (extraction.Candidates.Count > 0 || extraction.Reasons != SpkReviewReasons.None)
            {
                (fileSha, var editedKept) = await WriteCandidatesAsync(bulletin, extraction, cancellationToken).ConfigureAwait(false);
                if (editedKept)
                {
                    extraction = extraction with { Reasons = extraction.Reasons | SpkReviewReasons.EditedFileKept };
                    kept++;
                }
            }

            bulletin.RecordExtraction(extraction.Header?.Number, extraction.Header?.Date, text.PageCount, extraction.BlockCount,
                extraction.Reasons, extraction.BlockCount > 0, fileSha, time.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            processed++;
            unreadable += text.Error == PdfReadError.None ? 0 : 1;
            blockRows += extraction.BlockCount;
            otherRows += extraction.Candidates.Count - extraction.BlockCount;
            switch (bulletin.Status)
            {
                case SpkBulletinStatus.NoBlock: noBlock++; break;
                case SpkBulletinStatus.Candidates: withCandidates++; break;
                default: review++; break;
            }
        }

        return new SpkExtractSummary(processed, noBlock, withCandidates, review, unreadable, missing, blockRows, otherRows, kept);
    }

    /// <summary>
    /// Aday dosyasını yazar. Dönüş: toplayıcının yazdığı dosyanın özeti (yazmadıysa <c>null</c>) ve "elle düzenlenmiş dosya
    /// korundu" bilgisi.
    /// </summary>
    private async Task<(string? Sha, bool EditedKept)> WriteCandidatesAsync(SpkBulletin bulletin, BulletinExtraction extraction, CancellationToken ct)
    {
        var content = SpkCandidateFile.Build(bulletin, extraction);
        var sha = SpkCandidateFile.Sha256(content);
        var target = paths.Candidates(bulletin);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        if (File.Exists(target))
        {
            var current = SpkCandidateFile.Sha256(await File.ReadAllBytesAsync(target, ct).ConfigureAwait(false));
            if (current == sha)
            {
                return (sha, false); // aynı içerik: dokunulmaz
            }

            if (current != bulletin.CandidateFileSha256)
            {
                // Dosyayı biz yazmadık ya da sonradan elle değişti: Üstüne yazılmaz, yeni sonuç yanına gider.
                await WriteAtomicAsync(paths.NewCandidates(bulletin), content, ct).ConfigureAwait(false);
                return (null, true);
            }
        }

        await WriteAtomicAsync(target, content, ct).ConfigureAwait(false);
        return (sha, false);
    }

    private static async Task WriteAtomicAsync(string path, byte[] content, CancellationToken ct)
    {
        var temp = path + ".tmp";
        await File.WriteAllBytesAsync(temp, content, ct).ConfigureAwait(false);
        File.Move(temp, path, overwrite: true);
    }
}
