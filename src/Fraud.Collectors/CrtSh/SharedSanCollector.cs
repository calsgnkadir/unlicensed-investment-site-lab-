using System.Globalization;
using Fraud.Collectors.Collection;
using Fraud.Collectors.Control;
using Fraud.Collectors.Evaluation;
using Fraud.Collectors.Network;
using Fraud.Domain.Certificates;
using Fraud.Domain.Collection;
using Fraud.Domain.DomainNames;
using Fraud.Domain.OfficialActions;
using Fraud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fraud.Collectors.CrtSh;

/// <summary>Bir çalıştırmanın toplam sayıları. Ad, seri numarası ya da kimlik yok.</summary>
public sealed record SharedSanSummary(int Shared, int AlreadyKnown, int Read, int FetchFailed, int Unreadable, int SerialMismatch, bool Stopped)
{
    public bool IsClean => !Stopped && FetchFailed + Unreadable + SerialMismatch == 0;
}

/// <summary>
/// <c>collect-shared-san</c> (DECISIONS 2026-12-26): En az iki pozitifte ortak olan verilişlerin tam ad sayısını crt.sh'ten okur.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Tek pozitifte görülen sertifika sorgulanmaz: zaten kenar kuramaz, istek boşa giderdi.</item>
/// <item>Ön ve son sertifika aynı veriliştir (yayıncı + seri) ve aynı adları taşır; satırlardan biri yeter.</item>
/// <item>Sayısı bilinen veriliş yeniden sorulmaz. Başarısız olan sonraki çalıştırmada yeniden denenir.</item>
/// <item>Her sertifika bir <c>collection_log</c> satırıdır; sayı ile log satırı aynı anda yazılır.</item>
/// </list>
/// </remarks>
public sealed class SharedSanCollector(
    FraudDbContext db, ICrtShCertificateClient client, IDomainNameNormalizer normalizer, CollectionOptions options, NetworkSourceLock sourceLock, TimeProvider time)
{
    /// <summary>Komut: kilidi bekler, toplar, yalnızca toplam sayıları yazar. Çıkış kodu: 0 temiz, 2 eksik var, 64 hatalı kullanım, 75 kilitli.</summary>
    public async Task<int> RunCommandAsync(string? lockWaitMinutes, TextWriter output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (SourceLockWait.ParseMaxWait(lockWaitMinutes) is not { } maxWait)
        {
            await output.WriteLineAsync("Kullanım: collect-shared-san [--lock-wait-minutes 0-1440]").ConfigureAwait(false);
            return 64;
        }

        await using var held = await SourceLockWait.AcquireAsync(
            sourceLock, CollectionSource.CrtSh, maxWait, SourceLockWait.DefaultPollInterval, time, output, cancellationToken).ConfigureAwait(false);
        if (held is null)
        {
            await output.WriteLineAsync("crt.sh kilidi bekleme süresi içinde alınamadı. Sorgu atılmadı; daha sonra yeniden çalıştırın.").ConfigureAwait(false);
            return 75;
        }

        var s = await CollectAsync(held, cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
            $"Ortak sertifika: {s.Shared}, sayısı zaten bilinen: {s.AlreadyKnown}, okunan: {s.Read}, istek hatası: {s.FetchFailed}, okunamayan cevap: {s.Unreadable}, yanlış seri: {s.SerialMismatch}"))
            .ConfigureAwait(false);
        if (s.Stopped)
        {
            await output.WriteLineAsync("Yarıda durdu (iptal ya da kilit kaybı). Yeniden çalıştırınca yalnızca eksikler denenir.").ConfigureAwait(false);
        }

        return s.IsClean ? 0 : 2;
    }

    public async Task<SharedSanSummary> CollectAsync(INetworkSourceLockHandle held, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(held);
        var issuances = await SharedIssuancesAsync(cancellationToken).ConfigureAwait(false);
        var missing = issuances.Where(rows => rows.All(r => !r.Known)).ToList();
        var results = new Dictionary<CertificateSanStatus, int>();
        var stopped = false;

        foreach (var rows in missing)
        {
            // Kilit gittiyse başka bir süreç crt.sh'e istek atıyor olabilir; hız sınırı aşılmasın diye durulur.
            if (cancellationToken.IsCancellationRequested || !await held.IsHeldAsync(cancellationToken).ConfigureAwait(false))
            {
                stopped = true;
                break;
            }

            // En eski denenen (hiç denenmemiş önce) satır: Ön sertifikanın kaydı okunamadıysa sonraki turda son sertifika denenir.
            var row = rows.OrderBy(r => r.CheckedAt ?? DateTimeOffset.MinValue).ThenBy(r => r.CrtShId).First();
            if (await CheckOneAsync(row.Id, cancellationToken).ConfigureAwait(false) is not { } status)
            {
                stopped = true;
                break;
            }

            results[status] = results.GetValueOrDefault(status) + 1;
        }

        return new SharedSanSummary(
            issuances.Count, issuances.Count - missing.Count,
            results.GetValueOrDefault(CertificateSanStatus.Known), results.GetValueOrDefault(CertificateSanStatus.FetchFailed),
            results.GetValueOrDefault(CertificateSanStatus.Unreadable), results.GetValueOrDefault(CertificateSanStatus.SerialMismatch), stopped);
    }

    /// <summary>En az iki FARKLI pozitifte görülen verilişler. "Pozitif" yükleyicideki gibi kayıtlı alan adıdır: aynı sitenin iki alt adı tek sayılır.</summary>
    private async Task<List<List<Row>>> SharedIssuancesAsync(CancellationToken cancellationToken)
    {
        var positives = db.OfficialActions.Where(a => a.Source == OfficialActionSource.SpkBulletin).Select(a => a.Domain.RegistrableDomain);
        var rows = await db.CertificateDomains
            .Where(cd => positives.Contains(cd.Domain.RegistrableDomain))
            .Select(cd => new Row(
                cd.CertificateId, cd.Certificate.CrtShId, cd.Certificate.IssuerName, cd.Certificate.SerialNumber,
                cd.Certificate.SanNameCount != null, cd.Certificate.SanCheckedAt, cd.Domain.RegistrableDomain))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows
            .GroupBy(r => EvaluationDataLoader.IssuanceId(r.IssuerName, r.SerialNumber), StringComparer.Ordinal)
            .Where(g => g.Select(r => r.Site).Distinct(StringComparer.Ordinal).Count() >= 2)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.ToList())
            .ToList();
    }

    /// <summary>Tek sertifika: indir, say, yaz. İptal edildiyse <c>null</c>; sertifikanın durumu değişmez.</summary>
    private async Task<CertificateSanStatus?> CheckOneAsync(long certificateId, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var certificate = await db.Certificates.SingleAsync(c => c.Id == certificateId, cancellationToken).ConfigureAwait(false);
        var started = time.GetUtcNow();
        try
        {
            var response = await client.DownloadAsync(certificate.CrtShId, cancellationToken).ConfigureAwait(false);
            var count = response.IsSuccess
                ? SanNameCounter.Count(response.Body ?? [], certificate.SerialNumber, normalizer)
                : new SanCount(CertificateSanStatus.FetchFailed);
            var status = count.Status;

            var finished = time.GetUtcNow();
            if (status == CertificateSanStatus.Known)
            {
                certificate.RecordSanCount(count.Names, count.RegistrableDomains, finished);
            }
            else
            {
                certificate.RecordSanFailure(status, finished);
            }

            // Bozuk ya da yanlış sertifika da hatadır (InvalidResponse); hiçbir durumda "Empty" yazılmaz.
            var error = response.IsSuccess && status != CertificateSanStatus.Known ? CollectionErrorKind.InvalidResponse : response.ErrorKind;
            await SaveAsync(started, finished, response.HttpStatus, response.Attempts, error).ConfigureAwait(false);
            return status;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await SaveAsync(started, time.GetUtcNow(), null, 0, CollectionErrorKind.Cancelled).ConfigureAwait(false);
            return null;
        }
    }

    /// <summary>Log satırı ve sertifikadaki değişiklik tek SaveChanges ile, yani tek işlemde yazılır. İptal edilse de yazılsın diye belirteç almaz.</summary>
    private async Task SaveAsync(DateTimeOffset started, DateTimeOffset finished, int? httpStatus, int attempts, CollectionErrorKind error)
    {
        var ok = error == CollectionErrorKind.None;
        // DomainId boş: Kayıt bir alan adına değil bir sertifikaya aittir; dolu olsaydı collect-crtsh o alan adını "taze" sanırdı.
        db.CollectionLog.Add(new CollectionLogEntry(
            CollectionSource.CrtSh, null, options.MeasurementLocation, started, finished, httpStatus, attempts,
            ok ? CollectionOutcome.Success : CollectionOutcome.Error, error, ok ? 1 : 0, 0, ok ? 1 : 0, truncated: false));
        await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private sealed record Row(long Id, long CrtShId, string IssuerName, string SerialNumber, bool Known, DateTimeOffset? CheckedAt, string Site);
}
