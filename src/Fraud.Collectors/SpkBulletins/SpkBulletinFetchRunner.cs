using System.Text;
using Fraud.Collectors.Network;
using Fraud.Domain.Collection;
using Fraud.Domain.Fetching;
using Fraud.Domain.OfficialActions;
using Fraud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fraud.Collectors.SpkBulletins;

/// <summary>Bir çalıştırmanın sayıları. Alan adı yoktur; yalnızca bülten ve istek sayıları.</summary>
public sealed record SpkFetchSummary(
    bool SkippedToday,
    bool LockedOut,
    int ListPages,
    int Listed,
    int New,
    int UrlChanged,
    int Downloaded,
    int NotModified,
    int ContentChanged,
    int Failed,
    int SequenceGaps,
    bool StoppedEarly,
    string? Problem,
    int OverlongLinks = 0)
{
    /// <summary>Sunucu yavaşlattı ya da cevap veremedi: O gün başka istek atılmaz (öteki yıl da okunmaz).</summary>
    public bool ServerTrouble { get; init; }

    /// <summary>Ocakta yeni yılın liste sayfası açıldı ama bülten yok: hata değil, henüz bülten çıkmamış.</summary>
    public bool NewYearNotOpen { get; init; }

    public bool IsClean => Problem is null && Failed == 0 && !StoppedEarly;
}

/// <summary>
/// <c>spk-bulletins-fetch</c>: Liste sayfasını okur, yeni ya da adresi değişmiş bültenlerin PDF'ini indirir ve
/// <c>data/private/spk/pdf/</c> altına yazar. Metin okumaz, aday üretmez, <c>official_actions</c>'a hiç yazmaz.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Günde bir kez (Türkiye günü): Bugün <c>collection_log</c>'da bu kaynağın bir satırı varsa hiç istek atılmaz.
/// Başarısız bir çalışma da sayılır; böylece hata gününde sunucu tekrar tekrar yoklanmaz.</item>
/// <item>Yılbaşı: Ocakta varsayılan çalıştırma önce eski yılı, sonra yeni yılı okur. Yoksa eski yılın son bültenleri (ve inemeyen
/// PDF'leri) 31 Aralık'tan sonra hiç alınmazdı. İkisi aynı günlük haktır ve aynı istek aralığıyla gider.</item>
/// <item>Aynı anda tek süreç: PostgreSQL kaynak kilidi (<see cref="NetworkSourceLock"/>), ötekilerle aynı yöntem.</item>
/// <item>Hız: İstekler arası en az 5 saniye. Bu sınır çekicinin altındaki işleyicide (yönlendirmeler dahil) uygulanır.</item>
/// <item>Geçici hata (429, 5xx, zaman aşımı, bağlantı): bir kez beklenip yeniden denenir; yine olmazsa o gün bırakılır.</item>
/// <item>Her istek bir <c>collection_log</c> satırıdır: zaman, kaynak, ölçüm konumu, HTTP durumu ve hata türüyle.</item>
/// </list>
/// </remarks>
public sealed class SpkBulletinFetchRunner(
    FraudDbContext db,
    ISafeBinaryFetcher fetcher,
    SpkBulletinOptions options,
    SpkPaths paths,
    NetworkSourceLock sourceLock,
    string measurementLocation,
    TimeProvider time)
{
    private const CollectionSource Source = CollectionSource.SpkBulletins;

    private static readonly string[] HtmlTypes = ["text/html", "application/xhtml+xml"];

    /// <summary>Varsayılan çalıştırma: bu yıl; ocakta önce geçen yıl.</summary>
    public Task<SpkFetchSummary> RunCurrentAsync(bool allPages, CancellationToken cancellationToken)
    {
        var today = TurkeyToday();
        return RunYearsAsync(today.Month == 1 ? [today.Year - 1, today.Year] : [today.Year], allPages, cancellationToken);
    }

    /// <param name="allPages">Bütün liste sayfaları ve son bültenlerin içerik denetimi (haftada bir önerilir). İlk çalıştırmada kendiliğinden açıktır.</param>
    public Task<SpkFetchSummary> RunAsync(int year, bool allPages, CancellationToken cancellationToken) =>
        RunYearsAsync([year], allPages, cancellationToken);

    private async Task<SpkFetchSummary> RunYearsAsync(int[] years, bool allPages, CancellationToken cancellationToken)
    {
        await using var held = await sourceLock.TryAcquireAsync(Source, cancellationToken).ConfigureAwait(false);
        if (held is null)
        {
            return Empty() with { LockedOut = true };
        }

        if (await RanTodayAsync(cancellationToken).ConfigureAwait(false))
        {
            return Empty() with { SkippedToday = true };
        }

        // Tablo bomboşsa toplayıcının kendisi yenidir: gördüğü her bülten geriye dönük kayıttır.
        var collectorIsNew = !await db.SpkBulletins.AnyAsync(cancellationToken).ConfigureAwait(false);
        var total = Empty();
        foreach (var year in years)
        {
            var one = await FetchYearAsync(year, allPages, collectorIsNew, cancellationToken).ConfigureAwait(false);
            total = Add(total, one);
            if (one.ServerTrouble)
            {
                break;
            }
        }

        return total;
    }

    private async Task<SpkFetchSummary> FetchYearAsync(int year, bool allPages, bool collectorIsNew, CancellationToken cancellationToken)
    {
        var known = await db.SpkBulletins.Where(b => b.Year == year).ToDictionaryAsync(b => b.Sequence, cancellationToken).ConfigureAwait(false);
        var firstRun = known.Count == 0;
        var scanAll = allPages || firstRun;
        var maxKnown = known.Count == 0 ? 0 : known.Keys.Max();
        var now = time.GetUtcNow();
        // Ocakta yeni yılın ilk bültenleri: Yıl yeni olduğu için hiç kayıt yoktur, toplayıcı yeni olduğu için değil. Bunlar yalnızca
        // liste tarihi eskiyse geriye dönük sayılır. Başka bir zamanda ilk kez okunan bir yıl ise bütünüyle geriye dönüktür.
        var today = TurkeyToday();
        var yearJustStarted = firstRun && today.Month == 1 && today.Year == year;
        var backfillAll = firstRun && (collectorIsNew || !yearJustStarted);

        // 1) Liste sayfaları.
        var listed = new Dictionary<int, ListedBulletin>();
        var pages = 0;
        var overlong = 0;
        for (var page = 1; page <= (scanAll ? options.MaxListPages : 1); page++)
        {
            var url = options.ListUrl(year, page);
            var started = time.GetUtcNow();
            var (result, attempts) = await FetchWithRetryAsync(
                new SafeBinaryRequest(url, HtmlTypes, options.MaxHtmlBytes), cancellationToken).ConfigureAwait(false);
            pages++;

            if (result.Status != SafeFetchStatus.Success)
            {
                var kind = ErrorKind(result);
                await LogAsync(started, result.HttpStatus, attempts, CollectionOutcome.Error, kind, 0, 0, cancellationToken).ConfigureAwait(false);
                // Sayfa 2 ve sonrası 404 verirse liste bitmiştir; sayfa 1'in her hatası ise çalışmayı durdurur.
                if (page > 1 && result.HttpStatus == 404)
                {
                    break;
                }

                return Empty() with { ListPages = pages, StoppedEarly = true, ServerTrouble = IsTransient(kind), Problem = year + " liste sayfası " + page + " okunamadı: " + kind };
            }

            var parsed = SpkListingParser.Parse(DecodeHtml(result), url, year, SpkBulletinOptions.AllowedHosts);
            overlong += parsed.OverlongLinks;
            if (parsed.LimitExceeded)
            {
                // Süre ya da bağlantı sınırı: Sayfa okunamadı. Eksik bir listeyle devam edilmez.
                await LogAsync(started, result.HttpStatus, attempts, CollectionOutcome.Error, CollectionErrorKind.InvalidResponse, 0, 0, cancellationToken)
                    .ConfigureAwait(false);
                return Empty() with { ListPages = pages, StoppedEarly = true, Problem = "Liste sayfası " + page + " okuma sınırını aştı (süre ya da bağlantı sayısı)." };
            }

            var fresh = parsed.Bulletins.Where(b => listed.TryAdd(b.Sequence, b)).ToList();
            if (parsed.Bulletins.Count == 0)
            {
                if (page == 1 && !yearJustStarted)
                {
                    // Hiç bağlantı yok: Sayfa yapısı değişmiş olabilir. Sessizce "yeni bülten yok" denmez.
                    await LogAsync(started, result.HttpStatus, attempts, CollectionOutcome.Error, CollectionErrorKind.InvalidResponse, 0, 0, cancellationToken)
                        .ConfigureAwait(false);
                    return Empty() with { ListPages = pages, StoppedEarly = true, OverlongLinks = overlong, Problem = "Liste sayfasında bülten bağlantısı yok (sayfa yapısı değişmiş olabilir)." };
                }

                await LogAsync(started, result.HttpStatus, attempts, CollectionOutcome.Empty, CollectionErrorKind.None, 0, 0, cancellationToken).ConfigureAwait(false);
                if (page == 1)
                {
                    return Empty() with { ListPages = pages, OverlongLinks = overlong, NewYearNotOpen = true };
                }

                break;
            }

            await LogAsync(started, result.HttpStatus, attempts, CollectionOutcome.Success, CollectionErrorKind.None,
                parsed.Bulletins.Count, fresh.Count(b => !known.ContainsKey(b.Sequence)), cancellationToken).ConfigureAwait(false);

            if (page == 1 && parsed.Bulletins.Max(b => b.Sequence) < maxKnown)
            {
                // Sayfa 1'deki en büyük numara geriye gitti: Sıralama ya da adres kalıbı değişmiş olabilir.
                return Empty() with { ListPages = pages, StoppedEarly = true, Problem = "Liste sayfası 1'deki en büyük numara bilinen numaradan küçük." };
            }

            if (page > 1 && fresh.Count == 0)
            {
                break; // Sunucu sayfa parametresini yok sayıyor olabilir; aynı sayfayı ikinci kez okumayız.
            }
        }

        // 2) Bülten kayıtları. Yeni ise eklenir, varsa adresi ve son görülme zamanı güncellenir.
        int added = 0, urlChanged = 0;
        foreach (var item in listed.Values.OrderBy(b => b.Sequence))
        {
            if (known.TryGetValue(item.Sequence, out var existing))
            {
                urlChanged += existing.SeenInListing(item.Url, item.ListingDate, now) ? 1 : 0;
                continue;
            }

            var bulletin = new SpkBulletin(item.Year, item.Sequence, item.Url, item.ListingDate, now, IsBackfill(backfillAll, item.ListingDate, now));
            db.SpkBulletins.Add(bulletin);
            known.Add(item.Sequence, bulletin);
            added++;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Numara dizisindeki boşluk: 1..en büyük arasında hiç görülmemiş numara. Yalnızca sayı yazılır, tahmin yapılmaz.
        var gaps = scanAll && known.Count > 0 ? Enumerable.Range(1, known.Keys.Max()).Count(n => !known.ContainsKey(n)) : 0;

        // 3) PDF indirme: yeni ya da adresi değişmiş bültenler; tam taramada son birkaç bülten koşullu istekle yeniden denetlenir.
        var targets = known.Values.Where(b => b.NeedsDownload).OrderBy(b => b.Sequence).ToList();
        if (scanAll)
        {
            targets.AddRange(known.Values.Where(b => !b.NeedsDownload).OrderByDescending(b => b.Sequence).Take(options.RecheckLatest));
        }

        int downloaded = 0, notModified = 0, changed = 0, failed = 0;
        foreach (var bulletin in targets)
        {
            // Koşullu başlık yalnızca yerel dosya diskteyse gönderilir: Dosya yoksa 304 cevabı onu hiç geri getirmezdi.
            var conditional = !bulletin.NeedsDownload && File.Exists(paths.Pdf(bulletin));
            var request = new SafeBinaryRequest(new Uri(bulletin.Url), [.. options.PdfContentTypes], options.MaxPdfBytes,
                conditional ? bulletin.ETag : null, conditional ? bulletin.LastModified : null);
            var started = time.GetUtcNow();
            var (result, attempts) = await FetchWithRetryAsync(request, cancellationToken).ConfigureAwait(false);

            if (result.Status == SafeFetchStatus.NotModified)
            {
                bulletin.RecordNotModified(time.GetUtcNow());
                notModified++;
                await LogAsync(started, result.HttpStatus, attempts, CollectionOutcome.Success, CollectionErrorKind.None, 1, 0, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (result.Status != SafeFetchStatus.Success || result.Body is not { } body || !body.AsSpan().StartsWith("%PDF-"u8))
            {
                var kind = result.Status == SafeFetchStatus.Success ? CollectionErrorKind.InvalidResponse : ErrorKind(result);
                bulletin.RecordDownloadFailure(kind);
                failed++;
                await LogAsync(started, result.HttpStatus, attempts, CollectionOutcome.Error, kind, 0, 0, cancellationToken).ConfigureAwait(false);
                if (PoliteHttpStop(kind))
                {
                    // Sunucu bizi yavaşlattı ya da hata veriyor: Kalan bültenler ertesi güne kalır.
                    return Summary(pages, listed.Count, added, urlChanged, downloaded, notModified, changed, failed, gaps, stoppedEarly: true) with { OverlongLinks = overlong, ServerTrouble = true };
                }

                continue;
            }

            var sha = SpkCandidateFile.Sha256(body);
            var previousSha = bulletin.Sha256;
            // Dosya yalnızca içerik değiştiyse ya da diskte yoksa yazılır (aynı dosya iki kez yazılmaz).
            if (bulletin.RecordDownload(sha, body.LongLength, result.ETag, result.LastModified, time.GetUtcNow()) || !File.Exists(paths.Pdf(bulletin)))
            {
                await SaveFileAsync(bulletin, previousSha, body, cancellationToken).ConfigureAwait(false);
                changed += previousSha is not null && previousSha != sha ? 1 : 0;
            }

            downloaded++;
            await LogAsync(started, result.HttpStatus, attempts, CollectionOutcome.Success, CollectionErrorKind.None, 1,
                previousSha == sha ? 0 : 1, cancellationToken).ConfigureAwait(false);
        }

        return Summary(pages, listed.Count, added, urlChanged, downloaded, notModified, changed, failed, gaps, stoppedEarly: false) with { OverlongLinks = overlong };
    }

    /// <summary>
    /// Geriye dönük kayıt: ilk kez okunan eski bir liste (<paramref name="backfillAll"/>) ya da liste tarihinden 1 günden fazla sonra görülen bülten.
    /// Bu kayıtlarda "ilk görülme" yayın zamanı hakkında bir şey söylemez.
    /// </summary>
    public static bool IsBackfill(bool backfillAll, DateOnly? listingDate, DateTimeOffset firstSeenAt)
    {
        var seenDay = TurkeyDay(firstSeenAt);
        return backfillAll || (listingDate is { } d && d < seenDay.AddDays(-1));
    }

    private DateOnly TurkeyToday() => TurkeyDay(time.GetUtcNow());

    private static DateOnly TurkeyDay(DateTimeOffset at) => DateOnly.FromDateTime(at.ToOffset(Fraud.Evaluation.Model.DayGrid.TurkeyOffset).DateTime);

    /// <summary>İçerik değiştiyse eski dosya silinmez, özetli adla yanına taşınır. Yazma geçici dosya üzerinden yapılır.</summary>
    private async Task SaveFileAsync(SpkBulletin bulletin, string? previousSha, byte[] body, CancellationToken cancellationToken)
    {
        var path = paths.Pdf(bulletin);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (previousSha is not null && previousSha != bulletin.Sha256 && File.Exists(path))
        {
            File.Move(path, paths.PreviousPdf(bulletin, previousSha), overwrite: true);
        }

        var temp = path + ".tmp";
        await File.WriteAllBytesAsync(temp, body, cancellationToken).ConfigureAwait(false);
        File.Move(temp, path, overwrite: true);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Tek tekrar denemeli çekme. Geçici hatada <see cref="SpkBulletinOptions.RetryDelay"/> (ya da sunucunun istediği, üst
    /// sınırlı süre) beklenir. Hız sınırı ayrıca çekicinin altındaki işleyicide uygulanır.
    /// </summary>
    private async Task<(SafeBinaryFetchResult Result, int Attempts)> FetchWithRetryAsync(SafeBinaryRequest request, CancellationToken cancellationToken)
    {
        var result = await fetcher.FetchBinaryAsync(request, cancellationToken).ConfigureAwait(false);
        if (!IsTransient(ErrorKindOrNone(result)))
        {
            return (result, 1);
        }

        var wait = result.RetryAfter is { } ra ? (ra > options.MaxRetryAfter ? TimeSpan.MinValue : ra) : options.RetryDelay;
        if (wait == TimeSpan.MinValue)
        {
            return (result, 1); // Sunucu çok uzun beklememizi istiyor: o gün bırakılır.
        }

        await Task.Delay(wait < options.RetryDelay ? options.RetryDelay : wait, time, cancellationToken).ConfigureAwait(false);
        return (await fetcher.FetchBinaryAsync(request, cancellationToken).ConfigureAwait(false), 2);
    }

    private static bool IsTransient(CollectionErrorKind kind) =>
        kind is CollectionErrorKind.RateLimited or CollectionErrorKind.ServerError or CollectionErrorKind.Timeout or CollectionErrorKind.NetworkError;

    /// <summary>429 ve 5xx tekrar denemeden sonra da sürerse o gün durulur (araştırma belgesi, bölüm 2).</summary>
    private static bool PoliteHttpStop(CollectionErrorKind kind) =>
        kind is CollectionErrorKind.RateLimited or CollectionErrorKind.ServerError;

    private static CollectionErrorKind ErrorKindOrNone(SafeBinaryFetchResult r) =>
        r.Status is SafeFetchStatus.Success or SafeFetchStatus.NotModified ? CollectionErrorKind.None : ErrorKind(r);

    /// <summary>Çekici sonucu toplama hata türüne çevrilir. Hata hiçbir zaman "kayıt yok" yazılmaz.</summary>
    public static CollectionErrorKind ErrorKind(SafeBinaryFetchResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Status switch
        {
            SafeFetchStatus.HttpError => result.HttpStatus switch
            {
                429 => CollectionErrorKind.RateLimited,
                408 => CollectionErrorKind.Timeout,
                >= 500 => CollectionErrorKind.ServerError,
                _ => CollectionErrorKind.ClientError,
            },
            SafeFetchStatus.Timeout => CollectionErrorKind.Timeout,
            SafeFetchStatus.NetworkError => CollectionErrorKind.NetworkError,
            SafeFetchStatus.TooLarge => CollectionErrorKind.ResponseTooLarge,
            // Güvenlik kuralına takılan istek (başka ana bilgisayara yönlendirme, özel IP): tekrar denemeye değmez.
            SafeFetchStatus.Blocked => CollectionErrorKind.ClientError,
            _ => CollectionErrorKind.InvalidResponse,
        };
    }

    private async Task<bool> RanTodayAsync(CancellationToken cancellationToken)
    {
        // Türkiye gününün başı, UTC olarak (veritabanı yalnızca UTC kabul eder).
        var dayStart = Fraud.Evaluation.Model.DayGrid.DayStart(time.GetUtcNow()).ToUniversalTime();
        return await db.CollectionLog.AnyAsync(e => e.Source == Source && e.StartedAt >= dayStart, cancellationToken).ConfigureAwait(false);
    }

    private async Task LogAsync(
        DateTimeOffset started, int? httpStatus, int attempts, CollectionOutcome outcome, CollectionErrorKind kind, int items, int newItems,
        CancellationToken cancellationToken)
    {
        db.CollectionLog.Add(new CollectionLogEntry(Source, null, measurementLocation, started, time.GetUtcNow(), httpStatus, attempts,
            outcome, kind, items, 0, newItems, truncated: false));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>HTML gövdesi UTF-8 olarak açılır (geçersiz bayt U+FFFD olur). İçerik yalnızca bağlantı ve tarih için taranır.</summary>
    private static string DecodeHtml(SafeBinaryFetchResult result) => Encoding.UTF8.GetString(result.Body ?? []);

    private static SpkFetchSummary Empty() => new(false, false, 0, 0, 0, 0, 0, 0, 0, 0, 0, false, null);

    private static SpkFetchSummary Summary(
        int pages, int listed, int added, int urlChanged, int downloaded, int notModified, int changed, int failed, int gaps, bool stoppedEarly) =>
        new(false, false, pages, listed, added, urlChanged, downloaded, notModified, changed, failed, gaps, stoppedEarly, null);

    /// <summary>İki yılın sayıları toplanır, sorunları yan yana yazılır.</summary>
    private static SpkFetchSummary Add(SpkFetchSummary a, SpkFetchSummary b) =>
        new(false, false, a.ListPages + b.ListPages, a.Listed + b.Listed, a.New + b.New, a.UrlChanged + b.UrlChanged, a.Downloaded + b.Downloaded,
            a.NotModified + b.NotModified, a.ContentChanged + b.ContentChanged, a.Failed + b.Failed, a.SequenceGaps + b.SequenceGaps,
            a.StoppedEarly || b.StoppedEarly, a.Problem is null ? b.Problem : b.Problem is null ? a.Problem : a.Problem + " " + b.Problem,
            a.OverlongLinks + b.OverlongLinks)
        {
            ServerTrouble = a.ServerTrouble || b.ServerTrouble,
            NewYearNotOpen = a.NewYearNotOpen || b.NewYearNotOpen,
        };
}
