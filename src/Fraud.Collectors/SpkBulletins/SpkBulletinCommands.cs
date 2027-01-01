using System.Globalization;
using Fraud.Collectors.Collection;
using Fraud.Collectors.Evaluation;
using Fraud.Collectors.Http;
using Fraud.Collectors.Network;
using Fraud.Collectors.OfficialActions;
using Fraud.Domain.OfficialActions;
using Fraud.Infrastructure.DomainNames;
using Fraud.Infrastructure.Fetching;
using Fraud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fraud.Collectors.SpkBulletins;

/// <summary>
/// Komut satırı: <c>spk-bulletins-fetch [--year YYYY] [--all-pages true]</c> ve <c>spk-bulletins-extract</c>.
/// Çıktıda yalnızca sayılar ve bülten numaraları yazar; alan adı, adres satırı ya da PDF metni yazmaz (Kural 4 ve 5).
/// </summary>
/// <remarks>Çıkış kodu: 0 temiz (bugün zaten çalıştıysa da 0), 2 sorun var, 64 hatalı kullanım, 75 başka süreç topluyor.</remarks>
public static class SpkBulletinCommands
{
    /// <summary>
    /// Güvenli çekiciyi SPK için kurar: yalnızca SPK ana bilgisayarları, yalnızca HTML ve PDF, en az 5 sn aralık. Hız sınırı
    /// işleyicinin içindedir; çekici yönlendirmeleri kendisi izlediği için her yönlendirme adımı da beklenir.
    /// </summary>
    public static SafeFetcher CreateFetcher(SpkBulletinOptions options, string userAgent, TimeProvider time, HttpMessageHandler? transport = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        var fetcherOptions = new SafeFetcherOptions
        {
            MaxBodyBytes = Math.Max(options.MaxPdfBytes, options.MaxHtmlBytes),
            Timeout = options.FetchTimeout,
            MaxRedirects = 3,
            UserAgent = userAgent,
        };
        fetcherOptions.AllowedHosts.Clear(); // varsayılan arşiv adresi bu çekicide yok
        foreach (var host in SpkBulletinOptions.AllowedHosts)
        {
            fetcherOptions.AllowedHosts.Add(host);
        }

        foreach (var type in options.PdfContentTypes)
        {
            fetcherOptions.AllowedContentTypes.Add(type);
        }

        var inner = transport ?? SafeFetcher.CreateTransport(new SystemHostAddressResolver());
        var paced = new PacingHandler(new RequestPacer(options.RequestInterval, time)) { InnerHandler = inner };
        return new SafeFetcher(paced, fetcherOptions, time);
    }

    public static async Task<int> FetchAsync(IServiceProvider services, IReadOnlyDictionary<string, string?> args, string? gitPath, TextWriter output, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        var time = services.GetRequiredService<TimeProvider>();
        var year = 0;
        var yearGiven = args.TryGetValue("year", out var y);
        if (yearGiven && !(int.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out year) && year is >= 2020 and <= 2100))
        {
            await output.WriteLineAsync("--year dört haneli bir yıl olmalı.").ConfigureAwait(false);
            return 64;
        }

        var allPages = args.TryGetValue("all-pages", out var a) && string.Equals(a, "true", StringComparison.OrdinalIgnoreCase);
        var options = services.GetRequiredService<SpkBulletinOptions>();
        var collection = services.GetRequiredService<CollectionOptions>();
        using var fetcher = CreateFetcher(options, collection.UserAgent, time);
        var runner = new SpkBulletinFetchRunner(
            services.GetRequiredService<FraudDbContext>(), fetcher, options, new SpkPaths(RepoContext.Find(gitPath: gitPath)),
            services.GetRequiredService<NetworkSourceLock>(), collection.MeasurementLocation, time);

        // --year verilirse yalnızca o yıl; verilmezse bu yıl, ocakta önce geçen yıl.
        var s = await (yearGiven ? runner.RunAsync(year, allPages, ct) : runner.RunCurrentAsync(allPages, ct)).ConfigureAwait(false);
        if (s.LockedOut)
        {
            await output.WriteLineAsync("SPK bültenleri şu an başka bir süreç tarafından toplanıyor; istek atılmadı.").ConfigureAwait(false);
            return 75;
        }

        if (s.SkippedToday)
        {
            await output.WriteLineAsync("Bugün (Türkiye saati) zaten çalıştı; istek atılmadı. Yarın yeniden çalıştırın.").ConfigureAwait(false);
            return 0;
        }

        await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
            $"Liste sayfası: {s.ListPages}, listedeki bülten: {s.Listed}, yeni: {s.New}, adresi değişen: {s.UrlChanged}, " +
            $"indirilen: {s.Downloaded}, değişmemiş (304): {s.NotModified}, içeriği değişen: {s.ContentChanged}, başarısız: {s.Failed}, " +
            $"numara boşluğu: {s.SequenceGaps}, çok uzun olduğu için atlanan bağlantı: {s.OverlongLinks}")).ConfigureAwait(false);
        if (s.NewYearNotOpen)
        {
            await output.WriteLineAsync("Yeni yılın listesinde henüz bülten yok (ocakta hata sayılmaz).").ConfigureAwait(false);
        }

        if (s.StoppedEarly)
        {
            await output.WriteLineAsync("Çalışma erken durdu: " + (s.Problem ?? "sunucu hata verdi (429/5xx); kalanlar yarına kaldı.")).ConfigureAwait(false);
        }

        if (s.New > 0 || s.ContentChanged > 0)
        {
            await output.WriteLineAsync("Sonraki adım: spk-bulletins-extract (ağ yok).").ConfigureAwait(false);
        }

        return s.IsClean ? 0 : 2;
    }

    public static async Task<int> ExtractAsync(IServiceProvider services, string? gitPath, TextWriter output, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(output);
        var limits = new PdfReadLimits { MaxBytes = services.GetRequiredService<SpkBulletinOptions>().MaxPdfBytes };
        var normalizer = (PublicSuffixDomainNormalizer)services.GetRequiredService<Fraud.Domain.DomainNames.IDomainNameNormalizer>();
        var extractor = new SpkBlockListExtractor(normalizer, SharedHostingDetector.Default, services.GetRequiredService<OfficialActionImportOptions>());
        var db = services.GetRequiredService<FraudDbContext>();
        var runner = new SpkBulletinExtractRunner(db, new PdfPigTextReader(limits), extractor,
            new SpkPaths(RepoContext.Find(gitPath: gitPath)), limits, services.GetRequiredService<TimeProvider>());

        var s = await runner.RunAsync(ct).ConfigureAwait(false);
        var waiting = await db.SpkBulletins.CountAsync(b => b.Status == SpkBulletinStatus.NeedsReview || b.Status == SpkBulletinStatus.Candidates, ct)
            .ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
            $"Okunan bülten: {s.Processed}, engel yok: {s.NoBlock}, aday var: {s.WithCandidates}, inceleme gerekli: {s.NeedsReview}, " +
            $"PDF okunamadı: {s.PdfUnreadable}, dosya yok ya da özeti uyuşmuyor: {s.MissingFile}, engel satırı: {s.BlockRows}, " +
            $"öteki satır: {s.OtherRows}, elle düzenlenmiş dosya korundu: {s.EditedFilesKept}, " +
            $"önceki okuması yarım kalmış (atlandı): {s.Interrupted}")).ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
            $"Onay bekleyen bülten (toplam): {waiting}. Dosyalar data/private/spk/adaylar/ altında; official_actions'a hiçbir şey yazılmadı."))
            .ConfigureAwait(false);
        return s.IsClean ? 0 : 2;
    }
}
