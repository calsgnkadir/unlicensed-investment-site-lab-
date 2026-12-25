using Fraud.Domain.DomainNames;
using Fraud.Domain.OfficialActions;
using Fraud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fraud.Collectors.OfficialActions;

/// <summary>Aynı anahtarla zaten var olan ama içeriği farklı olan satır. Mevcut kayıt değiştirilmez.</summary>
public sealed record RowConflict(int RowNumber, string Detail);

public sealed record OfficialActionImportReport(
    int ValidRows,
    int Inserted,
    int AlreadyPresent,
    int NewDomains,
    IReadOnlyList<RowConflict> Conflicts,
    IReadOnlyList<RowRejection> Rejections,
    int SkippedNotApproved = 0,
    int SkippedNotBlock = 0,
    int BulletinsMarkedImported = 0)
{
    public bool IsClean => Conflicts.Count == 0 && Rejections.Count == 0;
}

/// <summary>
/// Doğrulanmış satırları veritabanına yazar. İdempotenttir: aynı dosya iki kez yüklenince
/// ikinci çalıştırma hiçbir şey eklemez. Anahtar (kaynak, bülten no, alan adı) üçlüsüdür.
/// Aynı anahtar farklı tarih, kategori veya bağlantıyla gelirse kayıt sessizce ezilmez;
/// çakışma olarak raporlanır ve elle incelenir.
/// </summary>
public sealed class OfficialActionImporter(
    FraudDbContext db,
    OfficialActionCsvParser parser,
    TimeProvider timeProvider)
{
    private const OfficialActionSource Source = OfficialActionSource.SpkBulletin;

    public async Task<OfficialActionImportReport> ImportAsync(TextReader reader, CancellationToken cancellationToken = default)
    {
        var parsed = parser.Parse(reader);
        var observedAt = timeProvider.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // Aday satırı yalnızca bültenin GÜNCEL PDF'sinden okunduysa yüklenir (THREAT_MODEL B4).
        var numbers = parsed.Rows.Select(r => r.BulletinNumber).Concat(parsed.Rejections.Select(r => r.BulletinNumber).OfType<string>()).Distinct().ToList();
        var bulletins = await db.SpkBulletins
            .Where(b => numbers.Contains(b.Number) || (b.HeaderNumber != null && numbers.Contains(b.HeaderNumber)))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var outdated = parsed.Rows.Where(r => IsOutdated(r, parsed.IsCandidateFile, bulletins)).ToList();
        var rows = parsed.Rows.Except(outdated).ToList();
        var rejections = parsed.Rejections
            .Concat(outdated.Select(r => new RowRejection(r.RowNumber, RowRejectionReason.OutdatedPdf,
                "satır bültenin güncel PDF'sinden okunmamış", r.BulletinNumber)))
            .OrderBy(r => r.RowNumber).ToList();

        var hosts = rows.Select(r => r.Domain.Host).Distinct(StringComparer.Ordinal).ToList();
        var domains = await db.Domains
            .Where(d => hosts.Contains(d.Host))
            .ToDictionaryAsync(d => d.Host, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

        var newDomains = 0;
        foreach (var row in rows)
        {
            if (!domains.ContainsKey(row.Domain.Host))
            {
                var entity = new DomainName(row.Domain, observedAt);
                domains.Add(row.Domain.Host, entity);
                db.Domains.Add(entity);
                newDomains++;
            }
        }

        // Yeni alan adlarının kimlik numaraları oluşsun diye önce bunlar kaydedilir (aynı işlem içinde).
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var domainIds = domains.Values.Select(d => d.Id).ToList();
        var existing = await db.OfficialActions
            .Where(a => a.Source == Source && domainIds.Contains(a.DomainId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var byKey = existing.ToDictionary(a => (a.BulletinNumber, a.DomainId));

        var inserted = 0;
        var alreadyPresent = 0;
        var conflicts = new List<RowConflict>();

        foreach (var row in rows)
        {
            var domain = domains[row.Domain.Host];
            var key = (row.BulletinNumber, domain.Id);

            if (byKey.TryGetValue(key, out var current))
            {
                var differences = Compare(current, row);
                if (differences.Count == 0)
                {
                    alreadyPresent++;
                }
                else
                {
                    conflicts.Add(new RowConflict(row.RowNumber, "farklı alan: " + string.Join(", ", differences)));
                }

                continue;
            }

            var action = new OfficialAction(
                domain, Source, row.BulletinNumber, row.DecisionDate, row.Category, row.SourceUrl, row.ListedAs, observedAt);
            db.OfficialActions.Add(action);
            byKey.Add(key, action);
            inserted++;
        }

        // "İçe aktarıldı" = bültenin bu dosyadaki işi BİTTİ: en az bir satırı yüklendi (ya da zaten vardı) ve hiçbir satırı reddedilmedi
        // ya da çakışmadı. Yoksa onay bekleyen satırlar bekleyenler sayısından düşerdi. Numarası okunamayan bir ret hangi bültene ait
        // belli olmadığı için dosyadaki bütün bültenleri bekletir. Tablo bülteni tanımıyorsa (ör. Aşama 0) hiçbir şey değişmez.
        var conflicted = conflicts.Select(c => c.RowNumber).ToHashSet();
        var openNumbers = rejections.Select(r => r.BulletinNumber)
            .Concat(rows.Where(r => conflicted.Contains(r.RowNumber)).Select(r => r.BulletinNumber)).ToHashSet();
        var imported = openNumbers.Contains(null)
            ? []
            : bulletins.Where(b => !openNumbers.Contains(b.Number) && !openNumbers.Contains(b.HeaderNumber ?? b.Number)
                                   && rows.Any(r => IsBulletinOf(b, r))).ToList();
        foreach (var bulletin in imported)
        {
            bulletin.MarkImported();
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new OfficialActionImportReport(
            rows.Count, inserted, alreadyPresent, newDomains, conflicts, rejections,
            parsed.SkippedNotApproved, parsed.SkippedNotBlock, imported.Count);
    }

    /// <summary>
    /// Satır bu bültenden mi. Özet varsa PDF ile eşleşir; numara liste adı ya da PDF başlığı olabilir (ikisi farklı çıkabiliyor,
    /// aday dosyasına başlıktaki yazılır). Özet yoksa yalnızca numara.
    /// </summary>
    private static bool IsBulletinOf(SpkBulletin b, OfficialActionRow r) =>
        r.PdfSha256 is null
            ? b.Number == r.BulletinNumber
            : string.Equals(b.Sha256, r.PdfSha256, StringComparison.OrdinalIgnoreCase)
              && (b.Number == r.BulletinNumber || b.HeaderNumber == r.BulletinNumber);

    /// <summary>Aşama 0 dosyasında bu denetim yoktur. Özet sütunu olmayan eski aday dosyası, PDF hiç değişmediyse geçerlidir.</summary>
    private static bool IsOutdated(OfficialActionRow r, bool isCandidateFile, List<SpkBulletin> bulletins)
    {
        if (!isCandidateFile)
        {
            return false;
        }

        return r.PdfSha256 is null
            ? bulletins.Any(b => (b.Number == r.BulletinNumber || b.HeaderNumber == r.BulletinNumber) && b.ContentChangedAt is not null)
            : !bulletins.Any(b => IsBulletinOf(b, r));
    }

    private static List<string> Compare(OfficialAction current, OfficialActionRow row)
    {
        var differences = new List<string>();
        if (current.DecisionDate != row.DecisionDate)
        {
            differences.Add("karar_tarihi");
        }

        if (current.Category != row.Category)
        {
            differences.Add("kategori");
        }

        if (!string.Equals(current.SourceUrl, row.SourceUrl.AbsoluteUri, StringComparison.Ordinal))
        {
            differences.Add("kaynak_url");
        }

        return differences;
    }
}
