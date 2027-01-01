using System.Text;
using Fraud.Collectors.Evaluation;
using Fraud.Collectors.Network;
using Fraud.Collectors.OfficialActions;
using Fraud.Collectors.SpkBulletins;
using Fraud.Domain.Collection;
using Fraud.Domain.Fetching;
using Fraud.Domain.OfficialActions;
using Fraud.Infrastructure.DomainNames;
using Fraud.Infrastructure.Persistence;
using Fraud.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Fraud.Integration.Tests.SpkBulletins;

// Kayıtlı (uydurma) yanıtlarla toplayıcı testleri. Hiçbir test spk.gov.tr'ye ya da başka bir adrese istek atmaz:
// Çekici sahtedir ve yalnızca sıradaki kayıtlı yanıtı döndürür. Alan adları ".example" ile biter.
[Trait("Category", "Integration")]
public sealed class SpkCollectorTests(PostgresFixture postgres) : IDisposable
{
    private static readonly DateTimeOffset Day1 = new(2026, 12, 25, 6, 0, 0, TimeSpan.Zero); // 09:00 TR
    private static readonly SpkBulletinOptions Options = new() { RetryDelay = TimeSpan.Zero };

    private readonly DirectoryInfo _root = CreateRoot();

    /// <summary>Geçici "depo kökü": İşaret dosyası olan boş bir klasör. Bütün dosyalar onun data/private altına yazılır.</summary>
    private static DirectoryInfo CreateRoot()
    {
        var root = Directory.CreateTempSubdirectory("spk-");
        File.WriteAllText(Path.Combine(root.FullName, RepoContext.MarkerFile), string.Empty);
        return root;
    }

    public void Dispose() => _root.Delete(recursive: true);

    private SpkPaths Paths => new(RepoContext.At(_root.FullName));

    private string PrivateFile(string relative) => Path.Combine(_root.FullName, "data", "private", "spk", relative);

    private static string Listing(params (string Path, string Date)[] rows) =>
        "<html><body><ul>" + string.Concat(rows.Select(r => $"<li><a href=\"{r.Path}\">bülten</a> {r.Date}</li>")) + "</ul></body></html>";

    private static SafeBinaryFetchResult Html(string body) =>
        new(SafeFetchStatus.Success, SafeFetchBlockReason.None, null, 200, "text/html", Encoding.UTF8.GetBytes(body), null, null, null, 0);

    private static SafeBinaryFetchResult Pdf(byte[] body, string? etag = null) =>
        new(SafeFetchStatus.Success, SafeFetchBlockReason.None, null, 200, "application/pdf", body, etag, null, null, 0);

    private static SafeBinaryFetchResult Status(int code) =>
        new(SafeFetchStatus.HttpError, SafeFetchBlockReason.None, null, code, null, null, null, null, null, 0);

    private static readonly byte[] PdfA = Encoding.ASCII.GetBytes("%PDF-1.4 uydurma A");
    private static readonly byte[] PdfB = Encoding.ASCII.GetBytes("%PDF-1.4 uydurma B");

    private SpkBulletinFetchRunner Fetcher(FraudDbContext db, FakeFetcher fetcher, TimeProvider time) =>
        new(db, fetcher, Options, Paths, NetworkSourceLock.Unlocked, "test-lab", time);

    [Fact]
    public async Task First_run_reads_all_pages_saves_irregular_names_and_a_rerun_the_same_day_sends_nothing()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(Day1);
        var fetcher = new FakeFetcher()
            .On(Options.ListUrl(2026, 1), Html(Listing(("/data/a/2026-6.pdf", "16.01.2026"), ("/data/b/2026-5.docx.pdf", "15.01.2026"))))
            .On(Options.ListUrl(2026, 2), Status(404))
            .On("https://spk.gov.tr/data/a/2026-6.pdf", Pdf(PdfA, "\"v1\""))
            .On("https://spk.gov.tr/data/b/2026-5.docx.pdf", Pdf(PdfB));

        var first = await Fetcher(db, fetcher, time).RunAsync(2026, allPages: false, ct);

        Assert.True(first.IsClean, first.Problem);
        Assert.Equal((2, 2, 2, 2), (first.ListPages, first.Listed, first.New, first.Downloaded));
        Assert.Equal(4, first.SequenceGaps); // 1-4 hiç görülmedi; yalnızca sayı, tahmin yok
        Assert.Equal(PdfB, await File.ReadAllBytesAsync(PrivateFile("pdf/2026-5.pdf"), ct)); // yerel ad tamsayıdan kurulur
        Assert.True(File.Exists(PrivateFile("pdf/2026-6.pdf")));

        db.ChangeTracker.Clear();
        var five = await db.SpkBulletins.SingleAsync(b => b.Number == "2026/5", ct);
        Assert.Equal((SpkBulletinStatus.Downloaded, true, new DateOnly(2026, 1, 15), Day1), (five.Status, five.Backfill, five.ListingDate, five.FirstSeenAt));
        Assert.Equal("https://spk.gov.tr/data/b/2026-5.docx.pdf", five.Url);
        Assert.Equal(SpkCandidateFile.Sha256(PdfB), five.Sha256);
        Assert.Null(five.HeaderDate); // başlık henüz okunmadı; liste tarihi karar tarihi yerine geçmez

        var log = await db.CollectionLog.OrderBy(e => e.Id).ToListAsync(ct);
        Assert.Equal(4, log.Count);
        Assert.All(log, e => Assert.Equal((CollectionSource.SpkBulletins, "test-lab", (long?)null), (e.Source, e.MeasurementLocation, e.DomainId)));
        Assert.Equal((CollectionOutcome.Error, CollectionErrorKind.ClientError, 404), (log[1].Outcome, log[1].ErrorKind, log[1].HttpStatus!.Value));

        // Aynı Türkiye günü ikinci çalıştırma: hiç istek yok.
        var calls = fetcher.Calls.Count;
        time.Advance(TimeSpan.FromHours(10));
        var again = await Fetcher(db, fetcher, time).RunAsync(2026, allPages: true, ct);
        Assert.True(again.SkippedToday);
        Assert.Equal(calls, fetcher.Calls.Count);

        // Ertesi gün: yalnızca sayfa 1, PDF yeniden indirilmez, kayıt çoğalmaz.
        time.Advance(TimeSpan.FromHours(14));
        var nextDay = await Fetcher(db, fetcher, time).RunAsync(2026, allPages: false, ct);
        Assert.Equal((1, 0, 0), (nextDay.ListPages, nextDay.New, nextDay.Downloaded));
        Assert.Equal(calls + 1, fetcher.Calls.Count);
        db.ChangeTracker.Clear();
        Assert.Equal(2, await db.SpkBulletins.CountAsync(ct));
        Assert.Equal(time.GetUtcNow(), (await db.SpkBulletins.SingleAsync(b => b.Number == "2026/6", ct)).LastListedAt);
        Assert.Equal(0, await db.OfficialActions.CountAsync(ct)); // toplayıcı etiket yazmaz
    }

    [Fact]
    public async Task Changed_address_with_same_file_is_not_reread_but_changed_content_keeps_the_old_file()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(Day1);
        var fetcher = new FakeFetcher()
            .On(Options.ListUrl(2026, 1), Html(Listing(("/data/a/2026-1.pdf", ""))))
            .On(Options.ListUrl(2026, 2), Status(404))
            .On("https://spk.gov.tr/data/a/2026-1.pdf", Pdf(PdfA));
        await Fetcher(db, fetcher, time).RunAsync(2026, false, ct);
        var b1 = await db.SpkBulletins.SingleAsync(ct);
        b1.RecordExtraction("2026/1", new DateOnly(2026, 1, 8), 1, 0, SpkReviewReasons.None, false, null, Day1);
        await db.SaveChangesAsync(ct);

        // Gün 2: yeni adres, aynı içerik.
        time.Advance(TimeSpan.FromDays(1));
        fetcher.On(Options.ListUrl(2026, 1), Html(Listing(("/data/b/2026-1.pdf", "")))).On("https://spk.gov.tr/data/b/2026-1.pdf", Pdf(PdfA));
        var sameFile = await Fetcher(db, fetcher, time).RunAsync(2026, false, ct);
        Assert.Equal((1, 1, 0), (sameFile.UrlChanged, sameFile.Downloaded, sameFile.ContentChanged));
        db.ChangeTracker.Clear();
        var after2 = await db.SpkBulletins.SingleAsync(ct);
        Assert.False(after2.NeedsExtraction);
        Assert.Equal(SpkBulletinStatus.NoBlock, after2.Status);

        // Gün 3: yeni adres, farklı içerik. Eski dosya özetli adla kalır, bülten incelemeye düşer.
        time.Advance(TimeSpan.FromDays(1));
        fetcher.On(Options.ListUrl(2026, 1), Html(Listing(("/data/c/2026-1.pdf", "")))).On("https://spk.gov.tr/data/c/2026-1.pdf", Pdf(PdfB));
        var changed = await Fetcher(db, fetcher, time).RunAsync(2026, false, ct);
        Assert.Equal(1, changed.ContentChanged);
        Assert.Equal(PdfB, await File.ReadAllBytesAsync(PrivateFile("pdf/2026-1.pdf"), ct));
        Assert.Equal(PdfA, await File.ReadAllBytesAsync(PrivateFile("pdf/2026-1." + SpkCandidateFile.Sha256(PdfA)[..12] + ".pdf"), ct));
        db.ChangeTracker.Clear();
        var after3 = await db.SpkBulletins.SingleAsync(ct);
        Assert.True(after3.NeedsExtraction);
        Assert.True(after3.ReviewReasons.HasFlag(SpkReviewReasons.ContentChanged));
    }

    [Fact]
    public async Task Rate_limit_is_retried_once_then_the_day_is_abandoned_and_the_next_day_resumes()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(Day1);
        var fetcher = new FakeFetcher()
            .On(Options.ListUrl(2026, 1), Html(Listing(("/data/a/2026-1.pdf", ""), ("/data/a/2026-2.pdf", ""))))
            .On(Options.ListUrl(2026, 2), Status(404))
            .On("https://spk.gov.tr/data/a/2026-1.pdf", Status(429));

        var first = await Fetcher(db, fetcher, time).RunAsync(2026, false, ct);

        Assert.True(first.StoppedEarly);
        Assert.Equal(1, first.Failed);
        Assert.Equal(2, fetcher.Calls.Count(c => c.EndsWith("2026-1.pdf", StringComparison.Ordinal))); // ilk deneme + bir tekrar
        Assert.DoesNotContain(fetcher.Calls, c => c.EndsWith("2026-2.pdf", StringComparison.Ordinal)); // o gün bırakıldı
        db.ChangeTracker.Clear();
        Assert.Equal(SpkBulletinStatus.Failed, (await db.SpkBulletins.SingleAsync(b => b.Sequence == 1, ct)).Status);
        Assert.Equal(SpkBulletinStatus.Listed, (await db.SpkBulletins.SingleAsync(b => b.Sequence == 2, ct)).Status);
        var error = await db.CollectionLog.SingleAsync(e => e.ErrorKind == CollectionErrorKind.RateLimited, ct);
        Assert.Equal((CollectionOutcome.Error, 2, 429), (error.Outcome, error.Attempts, error.HttpStatus!.Value)); // hata "kayıt yok" yazılmaz

        time.Advance(TimeSpan.FromDays(1));
        fetcher.On("https://spk.gov.tr/data/a/2026-1.pdf", Pdf(PdfA)).On("https://spk.gov.tr/data/a/2026-2.pdf", Pdf(PdfB));
        var second = await Fetcher(db, fetcher, time).RunAsync(2026, false, ct);
        Assert.True(second.IsClean);
        Assert.Equal(2, second.Downloaded);
    }

    [Fact]
    public async Task A_listing_without_links_or_with_a_lower_top_number_is_an_error_not_no_news()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(Day1);

        var empty = await Fetcher(db, new FakeFetcher().On(Options.ListUrl(2026, 1), Html("<html>bakım</html>")), time).RunAsync(2026, false, ct);
        Assert.NotNull(empty.Problem);
        var log = await db.CollectionLog.SingleAsync(ct);
        Assert.Equal((CollectionOutcome.Error, CollectionErrorKind.InvalidResponse), (log.Outcome, log.ErrorKind));

        db.SpkBulletins.Add(new SpkBulletin(2026, 90, new Uri("https://spk.gov.tr/data/x/2026-90.pdf"), null, Day1, false));
        await db.SaveChangesAsync(ct);
        time.Advance(TimeSpan.FromDays(1));
        var lower = await Fetcher(db, new FakeFetcher().On(Options.ListUrl(2026, 1), Html(Listing(("/data/y/2026-12.pdf", "")))), time)
            .RunAsync(2026, false, ct);
        Assert.NotNull(lower.Problem);
        Assert.Equal(0, lower.Downloaded);
        Assert.Equal(1, await db.SpkBulletins.CountAsync(ct));
    }

    // ---- Yılbaşı (DECISIONS 2027-01-01) ----

    private static readonly DateTimeOffset NewYear = new(2027, 1, 4, 6, 0, 0, TimeSpan.Zero);

    /// <summary>Aralıkta görülmüş iki bülten: biri indi, öbürünün PDF'i inemedi.</summary>
    private async Task SeedDecemberAsync(FraudDbContext db, CancellationToken ct)
    {
        await SeedDownloadedAsync(db, 2026, 86, PdfA, ct);
        var failed = new SpkBulletin(2026, 87, new Uri("https://spk.gov.tr/data/a/2026-87.pdf"), new DateOnly(2026, 12, 30), Day1, backfill: false);
        failed.RecordDownloadFailure(CollectionErrorKind.ServerError);
        db.SpkBulletins.Add(failed);
        await db.SaveChangesAsync(ct);
    }

    [Fact]
    public async Task In_january_the_default_run_reads_the_old_year_first_and_new_bulletins_are_not_backfill()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        await SeedDecemberAsync(db, ct);
        var time = new FakeTimeProvider(NewYear);
        var fetcher = new FakeFetcher()
            .On(Options.ListUrl(2026, 1), Html(Listing(("/data/a/2026-88.pdf", "31.12.2026"), ("/data/a/2026-87.pdf", "30.12.2026"), ("/data/a/2026-86.pdf", "29.12.2026"))))
            .On("https://spk.gov.tr/data/a/2026-87.pdf", Pdf(PdfB))
            .On("https://spk.gov.tr/data/a/2026-88.pdf", Pdf(PdfB))
            .On(Options.ListUrl(2027, 1), Html(Listing(("/data/a/2027-1.pdf", ""), ("/data/a/2027-2.pdf", "04.01.2027"))))
            .On(Options.ListUrl(2027, 2), Status(404))
            .On("https://spk.gov.tr/data/a/2027-1.pdf", Pdf(PdfA))
            .On("https://spk.gov.tr/data/a/2027-2.pdf", Pdf(PdfA));

        var s = await Fetcher(db, fetcher, time).RunCurrentAsync(allPages: false, ct);

        Assert.True(s.IsClean, s.Problem);
        Assert.Equal((3, 5, 3, 4), (s.ListPages, s.Listed, s.New, s.Downloaded)); // 87 yeniden denendi, 88 + 2027/1 + 2027/2 yeni
        Assert.Equal(Options.ListUrl(2026, 1).AbsoluteUri, fetcher.Calls[0]);
        Assert.True(fetcher.Calls.IndexOf("https://spk.gov.tr/data/a/2026-87.pdf") < fetcher.Calls.IndexOf(Options.ListUrl(2027, 1).AbsoluteUri));
        db.ChangeTracker.Clear();
        Assert.All(await db.SpkBulletins.Where(b => b.Year == 2027).ToListAsync(ct), b => Assert.False(b.Backfill));
        Assert.True((await db.SpkBulletins.SingleAsync(b => b.Number == "2026/88", ct)).Backfill); // liste tarihi 4 gün eski: kural değişmedi

        // İki yıl tek günlük haktır.
        var calls = fetcher.Calls.Count;
        Assert.True((await Fetcher(db, fetcher, time).RunCurrentAsync(allPages: false, ct)).SkippedToday);
        Assert.Equal(calls, fetcher.Calls.Count);

        // Şubatta yalnızca yeni yıl okunur.
        time.Advance(TimeSpan.FromDays(30));
        await Fetcher(db, fetcher, time).RunCurrentAsync(allPages: false, ct);
        Assert.Equal([Options.ListUrl(2027, 1).AbsoluteUri], fetcher.Calls.Skip(calls));
    }

    [Fact]
    public async Task An_empty_new_year_page_means_not_open_yet_only_in_january()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        await SeedDownloadedAsync(db, 2026, 88, PdfA, ct);
        var fetcher = new FakeFetcher()
            .On(Options.ListUrl(2026, 1), Html(Listing(("/data/a/2026-88.pdf", ""))))
            .On(Options.ListUrl(2027, 1), Html("<html><body></body></html>"));

        var january = await Fetcher(db, fetcher, new FakeTimeProvider(NewYear)).RunCurrentAsync(allPages: false, ct);

        Assert.True(january.IsClean, january.Problem);
        Assert.True(january.NewYearNotOpen);
        var log = await db.CollectionLog.OrderBy(e => e.Id).ToListAsync(ct);
        Assert.Equal([CollectionOutcome.Success, CollectionOutcome.Empty], log.Select(e => e.Outcome));

        // Şubatta aynı boş sayfa hatadır.
        var february = await Fetcher(db, fetcher, new FakeTimeProvider(NewYear.AddDays(30))).RunCurrentAsync(allPages: false, ct);
        Assert.NotNull(february.Problem);
        Assert.False(february.NewYearNotOpen);
    }

    [Fact]
    public async Task Server_trouble_in_the_old_year_stops_the_day_but_a_broken_old_page_does_not_hide_the_new_year()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        await SeedDownloadedAsync(db, 2026, 88, PdfA, ct);
        var time = new FakeTimeProvider(NewYear);
        var fetcher = new FakeFetcher().On(Options.ListUrl(2026, 1), Status(503));

        var busy = await Fetcher(db, fetcher, time).RunCurrentAsync(allPages: false, ct);
        Assert.True(busy.StoppedEarly);
        Assert.DoesNotContain(Options.ListUrl(2027, 1).AbsoluteUri, fetcher.Calls);

        time.Advance(TimeSpan.FromDays(1));
        fetcher.On(Options.ListUrl(2026, 1), Status(404))
            .On(Options.ListUrl(2027, 1), Html(Listing(("/data/a/2027-1.pdf", ""))))
            .On(Options.ListUrl(2027, 2), Status(404))
            .On("https://spk.gov.tr/data/a/2027-1.pdf", Pdf(PdfA));
        var moved = await Fetcher(db, fetcher, time).RunCurrentAsync(allPages: false, ct);
        Assert.Equal((1, false), (moved.Downloaded, moved.IsClean)); // yeni yıl alındı, eski yılın sorunu yine söylenir
    }

    [Fact]
    public async Task A_body_that_is_not_a_pdf_is_rejected()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var fetcher = new FakeFetcher()
            .On(Options.ListUrl(2026, 1), Html(Listing(("/data/a/2026-3.pdf", ""))))
            .On(Options.ListUrl(2026, 2), Status(404))
            .On("https://spk.gov.tr/data/a/2026-3.pdf", Pdf(Encoding.ASCII.GetBytes("<html>hata</html>")));

        var summary = await Fetcher(db, fetcher, new FakeTimeProvider(Day1)).RunAsync(2026, false, ct);

        Assert.Equal(1, summary.Failed);
        Assert.False(File.Exists(PrivateFile("pdf/2026-3.pdf")));
        Assert.Equal(CollectionErrorKind.InvalidResponse, (await db.SpkBulletins.SingleAsync(ct)).LastErrorKind);
    }

    [Fact]
    public async Task Extraction_writes_a_candidate_file_once_and_never_overwrites_a_hand_edited_one()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        await SeedDownloadedAsync(db, 2026, 80, PdfA, ct);
        var reader = new FakePdfReader(SpkParsingTests.FirstPage("2026/80", "13/11/2026") + """

            d) SPKn'nun 99/3 maddesi uyarınca aşağıda adresleri yer alan internet sitelerine erişimin engellenmesi için
            gerekli hukuki işlemlerin yapılmasına karar verilmiştir.
            • https://hedef-bir.example
            • https://hedef-iki.example
            """);

        var first = await Extract(db, reader).RunAsync(ct);

        Assert.Equal((1, 1, 2), (first.Processed, first.WithCandidates, first.BlockRows));
        var file = PrivateFile("adaylar/2026-80.csv");
        var text = await File.ReadAllTextAsync(file, ct);
        Assert.Contains(",engel,hedef-bir.example,hedef-bir.example,2026/80,2026-11-13,diğer,", text, StringComparison.Ordinal);
        db.ChangeTracker.Clear();
        var stored = await db.SpkBulletins.SingleAsync(ct);
        Assert.Equal((SpkBulletinStatus.Candidates, new DateOnly(2026, 11, 13), 2), (stored.Status, stored.HeaderDate!.Value, stored.CandidateCount));
        Assert.Equal(0, await db.OfficialActions.CountAsync(ct));

        // Tekrar çalıştırma: aynı PDF yeniden okunmaz.
        Assert.Equal(0, (await Extract(db, reader).RunAsync(ct)).Processed);
        Assert.Equal(1, reader.Reads);

        // İnsan dosyayı düzenledi; sonra PDF değişti. Düzenlenmiş dosya korunur, yeni sonuç yanına yazılır.
        await File.WriteAllTextAsync(file, text.Replace(",engel,hedef-bir", "evet,engel,hedef-bir", StringComparison.Ordinal), ct);
        stored.RecordDownload(SpkCandidateFile.Sha256(PdfB), PdfB.Length, null, null, Day1);
        await File.WriteAllBytesAsync(PrivateFile("pdf/2026-80.pdf"), PdfB, ct);
        await db.SaveChangesAsync(ct);

        var third = await Extract(db, reader).RunAsync(ct);

        Assert.Equal(1, third.EditedFilesKept);
        Assert.StartsWith("onay", (await File.ReadAllLinesAsync(file, ct))[0].TrimStart('\uFEFF'), StringComparison.Ordinal);
        Assert.Contains("evet,engel,hedef-bir", await File.ReadAllTextAsync(file, ct), StringComparison.Ordinal);
        Assert.True(File.Exists(PrivateFile("adaylar/2026-80.yeni.csv")));
        db.ChangeTracker.Clear();
        var reviewed = await db.SpkBulletins.SingleAsync(ct);
        Assert.Equal(SpkBulletinStatus.NeedsReview, reviewed.Status);
        Assert.True(reviewed.ReviewReasons.HasFlag(SpkReviewReasons.EditedFileKept | SpkReviewReasons.ContentChanged));
    }

    [Fact]
    public async Task Number_mismatch_and_unreadable_pdf_go_to_review_not_to_no_block()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        await SeedDownloadedAsync(db, 2026, 13, PdfA, ct);

        await Extract(db, new FakePdfReader(SpkParsingTests.FirstPage("2026/14", "10/03/2026"))).RunAsync(ct);
        db.ChangeTracker.Clear();
        var mismatch = await db.SpkBulletins.SingleAsync(ct);
        Assert.Equal((SpkBulletinStatus.NeedsReview, SpkReviewReasons.NumberMismatch), (mismatch.Status, mismatch.ReviewReasons));
        Assert.Equal("2026/14", mismatch.HeaderNumber);

        await SeedDownloadedAsync(db, 2026, 15, PdfB, ct);
        await Extract(db, new FakePdfReader(error: PdfReadError.Unreadable)).RunAsync(ct);
        db.ChangeTracker.Clear();
        var unreadable = await db.SpkBulletins.SingleAsync(b => b.Sequence == 15, ct);
        Assert.Equal((SpkBulletinStatus.NeedsReview, SpkReviewReasons.PdfUnreadable), (unreadable.Status, unreadable.ReviewReasons));
        Assert.Contains(",inceleme,", await File.ReadAllTextAsync(PrivateFile("adaylar/2026-15.csv"), ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Importer_loads_only_approved_block_rows_and_marks_the_bulletin_imported()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        await SeedDownloadedAsync(db, 2026, 80, PdfA, ct);
        var header = string.Join(',', SpkCandidateFile.Columns);
        const string url = "https://spk.gov.tr/data/a/2026-80.pdf";
        var csv = $"""
            {header}
            evet,engel,onayli.example,onayli.example,2026/80,2026-11-13,diğer,{url},2,99/3,,2026-12-25T06:00:00Z,hayır,,{ShaA}
            hayır,engel,reddedilen.example,reddedilen.example,2026/80,2026-11-13,diğer,{url},2,99/3,,2026-12-25T06:00:00Z,hayır,,{ShaA}
            evet,platform,magaza.example,magaza.example,2026/80,2026-11-13,diğer,{url},2,99/3,,2026-12-25T06:00:00Z,hayır,,{ShaA}
            evet,bolum_disi,tablo.example,tablo.example,2026/80,,,{url},3,,,2026-12-25T06:00:00Z,hayır,OutsideAddresses,{ShaA}
            ,engel,bakilmamis.example,bakilmamis.example,2026/80,2026-11-13,diğer,{url},2,99/3,,2026-12-25T06:00:00Z,hayır,,{ShaA}
            """;

        var report = await Import(db, csv, ct);

        Assert.Equal((1, 1, 2, 0), (report.Inserted, report.SkippedNotApproved, report.SkippedNotBlock, report.BulletinsMarkedImported));
        Assert.Equal((6, RowRejectionReason.NotReviewed), (report.Rejections.Single().RowNumber, report.Rejections.Single().Reason));
        db.ChangeTracker.Clear();
        var action = await db.OfficialActions.Include(a => a.Domain).SingleAsync(ct);
        Assert.Equal(("onayli.example", "2026/80", new DateOnly(2026, 11, 13)), (action.Domain.Host, action.BulletinNumber, action.DecisionDate));
        // Bakılmamış satır var: bülten bekleyenler arasında kalır (THREAT_MODEL B4).
        Assert.Equal(SpkBulletinStatus.Downloaded, (await db.SpkBulletins.SingleAsync(ct)).Status);

        // Son satıra da karar verildi: hiçbir şey eklenmez, bülten artık "içe aktarıldı".
        var again = await Import(db, csv.Replace("\n,engel,", "\nhayır,engel,", StringComparison.Ordinal), ct);
        Assert.Equal((0, 1, 1), (again.Inserted, again.AlreadyPresent, again.BulletinsMarkedImported));
        db.ChangeTracker.Clear();
        Assert.Equal(SpkBulletinStatus.Imported, (await db.SpkBulletins.SingleAsync(ct)).Status);
        Assert.Equal(1, await db.OfficialActions.CountAsync(ct));
    }

    private static readonly string ShaA = SpkCandidateFile.Sha256(PdfA);

    private static string ApprovedCsv(string sha, string date = "2026-11-13", string number = "2026/80") => $"""
        {string.Join(',', SpkCandidateFile.Columns)}
        evet,engel,onayli.example,onayli.example,{number},{date},diğer,https://spk.gov.tr/data/a/2026-80.pdf,2,99/3,,2026-12-25T06:00:00Z,hayır,,{sha}
        """;

    /// <summary>Hücre boşsa da uyuşmuyor sayılır: Özet silinerek denetim atlatılamaz.</summary>
    [Theory]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("")]
    public async Task Rows_read_from_another_pdf_version_are_rejected(string sha)
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        await SeedDownloadedAsync(db, 2026, 80, PdfA, ct);

        var report = await Import(db, ApprovedCsv(sha), ct);

        Assert.Equal((0, 0, RowRejectionReason.OutdatedPdf), (report.Inserted, report.BulletinsMarkedImported, report.Rejections.Single().Reason));
        Assert.Equal(0, await db.OfficialActions.CountAsync(ct));
        db.ChangeTracker.Clear();
        Assert.Equal(SpkBulletinStatus.Downloaded, (await db.SpkBulletins.SingleAsync(ct)).Status);
        Assert.Equal(1, (await Import(db, ApprovedCsv(ShaA), ct)).BulletinsMarkedImported); // güncel özetle yüklenir
    }

    [Fact]
    public async Task A_conflicting_row_keeps_the_bulletin_open()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var bulletin = await SeedDownloadedAsync(db, 2026, 80, PdfA, ct);
        await Import(db, ApprovedCsv(ShaA), ct);
        bulletin.RecordExtraction("2026/80", new DateOnly(2026, 11, 13), 1, 1, SpkReviewReasons.None, true, null, Day1); // yeniden incelemeye açıldı
        await db.SaveChangesAsync(ct);

        var ikinci = ApprovedCsv(ShaA, date: "2026-11-14") + "\n" + ApprovedCsv(ShaA).Split('\n')[1].Replace("onayli", "yeni", StringComparison.Ordinal);
        var report = await Import(db, ikinci, ct);

        Assert.Equal((1, 1, 0), (report.Conflicts.Count, report.Inserted, report.BulletinsMarkedImported));
        db.ChangeTracker.Clear();
        Assert.Equal(SpkBulletinStatus.Candidates, (await db.SpkBulletins.SingleAsync(ct)).Status);
    }

    [Fact]
    public async Task Old_candidate_file_without_the_hash_column_loads_only_if_the_pdf_never_changed()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var bulletin = await SeedDownloadedAsync(db, 2026, 80, PdfA, ct);
        var old = string.Join('\n', ApprovedCsv(ShaA).Split('\n').Select(l => l.TrimEnd()[..l.TrimEnd().LastIndexOf(',')]));

        bulletin.RecordDownload(SpkCandidateFile.Sha256(PdfB), PdfB.Length, null, null, Day1);
        await db.SaveChangesAsync(ct);
        Assert.Equal(RowRejectionReason.OutdatedPdf, (await Import(db, old, ct)).Rejections.Single().Reason);

        await db.Database.ExecuteSqlRawAsync("UPDATE spk_bulletins SET content_changed_at = NULL", ct);
        db.ChangeTracker.Clear();
        var loaded = await Import(db, old, ct);
        Assert.Equal((1, 1), (loaded.Inserted, loaded.BulletinsMarkedImported));
    }

    [Fact]
    public async Task A_bulletin_that_crashes_extraction_does_not_block_the_next_one()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        await SeedDownloadedAsync(db, 2026, 1, PdfA, ct);
        await SeedDownloadedAsync(db, 2026, 2, PdfB, ct);
        // Süreç ölümünün yerine: Okuyucu yakalanmayan bir istisna atar ve bağlam bırakılır.
        await Assert.ThrowsAsync<InvalidOperationException>(() => Extract(db, new ThrowingPdfReader(new InvalidOperationException("okuma sırasında durdu"))).RunAsync(ct));
        db.ChangeTracker.Clear();

        var reader = new FakePdfReader(SpkParsingTests.FirstPage("2026/2", "15/01/2026"));
        var second = await Extract(db, reader).RunAsync(ct);

        Assert.Equal((2, 1, 1), (second.Processed, second.Interrupted, reader.Reads)); // 2026/1 açılmadı, 2026/2 okundu
        db.ChangeTracker.Clear();
        var first = await db.SpkBulletins.SingleAsync(b => b.Sequence == 1, ct);
        Assert.Equal((SpkBulletinStatus.NeedsReview, SpkReviewReasons.ExtractionInterrupted), (first.Status, first.ReviewReasons));
        Assert.Equal(SpkBulletinStatus.NoBlock, (await db.SpkBulletins.SingleAsync(b => b.Sequence == 2, ct)).Status);
        Assert.Equal(0, (await Extract(db, reader).RunAsync(ct)).Processed);
    }

    [Fact]
    public async Task A_cancelled_extraction_is_retried_not_sent_to_review()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        await SeedDownloadedAsync(db, 2026, 1, PdfA, ct);
        await Assert.ThrowsAsync<OperationCanceledException>(() => Extract(db, new ThrowingPdfReader(new OperationCanceledException())).RunAsync(ct));
        db.ChangeTracker.Clear();

        var again = await Extract(db, new FakePdfReader(SpkParsingTests.FirstPage("2026/1", "15/01/2026"))).RunAsync(ct);

        Assert.Equal((1, 0, 1), (again.Processed, again.Interrupted, again.NoBlock));
    }

    [Fact]
    public async Task An_overlong_listing_url_or_etag_does_not_drop_the_other_bulletins()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var fetcher = new FakeFetcher()
            .On(Options.ListUrl(2026, 1), Html(Listing(
                ("/data/" + new string('a', 600) + "/2026-3.pdf", ""), ("/data/a/2026-2.pdf", ""), ("/data/a/2026-1.pdf", ""))))
            .On(Options.ListUrl(2026, 2), Status(404))
            .On("https://spk.gov.tr/data/a/2026-1.pdf", Pdf(PdfA, "\"" + new string('e', 300) + "\""))
            .On("https://spk.gov.tr/data/a/2026-2.pdf", Pdf(PdfB, "\"v1\""));

        var summary = await Fetcher(db, fetcher, new FakeTimeProvider(Day1)).RunAsync(2026, false, ct);

        Assert.Equal((2, 2, 1), (summary.New, summary.Downloaded, summary.OverlongLinks));
        db.ChangeTracker.Clear();
        Assert.Null((await db.SpkBulletins.SingleAsync(b => b.Sequence == 1, ct)).ETag);
        Assert.Equal("\"v1\"", (await db.SpkBulletins.SingleAsync(b => b.Sequence == 2, ct)).ETag);
    }

    [Fact]
    public async Task A_listing_over_the_limit_is_an_error_and_stores_nothing()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var rows = Enumerable.Repeat(("/data/a/2026-1.pdf", ""), SpkListingParser.MaxPdfLinks + 1).ToArray();

        var summary = await Fetcher(db, new FakeFetcher().On(Options.ListUrl(2026, 1), Html(Listing(rows))), new FakeTimeProvider(Day1)).RunAsync(2026, false, ct);

        Assert.True(summary.StoppedEarly);
        Assert.Contains("sınır", summary.Problem, StringComparison.Ordinal);
        Assert.Equal(CollectionErrorKind.InvalidResponse, (await db.CollectionLog.SingleAsync(ct)).ErrorKind);
        Assert.Equal(0, await db.SpkBulletins.CountAsync(ct));
    }

    [Fact]
    public async Task End_to_end_with_a_real_pdf_named_docx_pdf()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var pdf = SyntheticPdf(
            "SERMAYE PIYASASI KURULU",
            "BULTENI",
            "2026/5  15/01/2026",
            "d) SPKn'nun 99/3 maddesi uyarinca asagida adresleri yer alan internet sitelerine erisimin engellenmesi icin",
            "gerekli hukuki islemlerin yapilmasina karar verilmistir.",
            "- https://uctan-uca.example");
        var fetcher = new FakeFetcher()
            .On(Options.ListUrl(2026, 1), Html(Listing(("/data/0123/2026-5.docx.pdf", "16.01.2026"))))
            .On(Options.ListUrl(2026, 2), Status(404))
            .On("https://spk.gov.tr/data/0123/2026-5.docx.pdf", Pdf(pdf));

        await Fetcher(db, fetcher, new FakeTimeProvider(Day1)).RunAsync(2026, false, ct);
        var summary = await new SpkBulletinExtractRunner(db, new PdfPigTextReader(new PdfReadLimits()), Extractor(), Paths, new PdfReadLimits(),
            new FakeTimeProvider(Day1)).RunAsync(ct);

        Assert.Equal((1, 1), (summary.Processed, summary.BlockRows));
        var text = await File.ReadAllTextAsync(PrivateFile("adaylar/2026-5.csv"), ct);
        Assert.Contains(",engel,uctan-uca.example,uctan-uca.example,2026/5,2026-01-15,diğer,https://spk.gov.tr/data/0123/2026-5.docx.pdf,1,99/3,2026-01-16,",
            text, StringComparison.Ordinal);
        db.ChangeTracker.Clear();
        var b = await db.SpkBulletins.SingleAsync(ct);
        Assert.Equal(("2026/5", new DateOnly(2026, 1, 15), new DateOnly(2026, 1, 16)), (b.HeaderNumber!, b.HeaderDate!.Value, b.ListingDate!.Value));
    }

    [Fact]
    public async Task Recheck_sends_validators_only_when_the_local_file_exists()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider(Day1);
        const string pdfUrl = "https://spk.gov.tr/data/a/2026-7.pdf";
        var fetcher = new FakeFetcher()
            .On(Options.ListUrl(2026, 1), Html(Listing(("/data/a/2026-7.pdf", ""))))
            .On(Options.ListUrl(2026, 2), Status(404))
            .On(pdfUrl, Pdf(PdfA, "\"v1\""));
        await Fetcher(db, fetcher, time).RunAsync(2026, false, ct);

        // Gün 2, tam tarama: dosya diskte, koşullu istek gider.
        time.Advance(TimeSpan.FromDays(1));
        await Fetcher(db, fetcher, time).RunAsync(2026, allPages: true, ct);
        Assert.Equal("\"v1\"", fetcher.Requests.Last(r => r.Url.AbsoluteUri == pdfUrl).IfNoneMatch);

        // Gün 3: yerel dosya silindi. Koşullu başlık gönderilmez, dosya yeniden yazılır.
        File.Delete(PrivateFile("pdf/2026-7.pdf"));
        time.Advance(TimeSpan.FromDays(1));
        await Fetcher(db, fetcher, time).RunAsync(2026, allPages: true, ct);
        var last = fetcher.Requests.Last(r => r.Url.AbsoluteUri == pdfUrl);
        Assert.Null(last.IfNoneMatch);
        Assert.Null(last.IfModifiedSince);
        Assert.Equal(PdfA, await File.ReadAllBytesAsync(PrivateFile("pdf/2026-7.pdf"), ct));
    }

    [Fact]
    public async Task A_page_over_the_character_limit_is_unreadable_not_truncated()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var pdf = SyntheticPdf("SERMAYE PIYASASI KURULU", "BULTENI", "2026/9  18/02/2026", "- https://kesilen-satir.example");
        var limits = new PdfReadLimits { MaxCharsPerPage = 20 };
        var reader = new PdfPigTextReader(limits);

        var direct = await reader.ReadAsync(pdf, ct);
        Assert.Equal((PdfReadError.PageTooLong, 0), (direct.Error, direct.Pages.Count));

        await SeedDownloadedAsync(db, 2026, 9, pdf, ct);
        await new SpkBulletinExtractRunner(db, reader, Extractor(), Paths, limits, new FakeTimeProvider(Day1)).RunAsync(ct);
        db.ChangeTracker.Clear();
        var b = await db.SpkBulletins.SingleAsync(ct);
        Assert.Equal((SpkBulletinStatus.NeedsReview, SpkReviewReasons.PdfUnreadable, 0), (b.Status, b.ReviewReasons, b.CandidateCount));
    }

    // ---- yardımcılar ----

    private static SpkBlockListExtractor Extractor() =>
        new(new PublicSuffixDomainNormalizer(), SharedHostingDetector.Default, new OfficialActionImportOptions());

    private SpkBulletinExtractRunner Extract(FraudDbContext db, IPdfTextReader reader) =>
        new(db, reader, Extractor(), Paths, new PdfReadLimits(), new FakeTimeProvider(Day1));

    private static async Task<OfficialActionImportReport> Import(FraudDbContext db, string csv, CancellationToken ct)
    {
        var options = new OfficialActionImportOptions();
        options.PlatformDomains.Add("magaza.example");
        var importer = new OfficialActionImporter(db, new OfficialActionCsvParser(new PublicSuffixDomainNormalizer(), options), new FakeTimeProvider(Day1));
        using var reader = new StringReader(csv);
        return await importer.ImportAsync(reader, ct);
    }

    private async Task<SpkBulletin> SeedDownloadedAsync(FraudDbContext db, int year, int sequence, byte[] pdf, CancellationToken ct)
    {
        var bulletin = new SpkBulletin(year, sequence, new Uri($"https://spk.gov.tr/data/a/{year}-{sequence}.pdf"), null, Day1, backfill: true);
        bulletin.RecordDownload(SpkCandidateFile.Sha256(pdf), pdf.Length, null, null, Day1);
        db.SpkBulletins.Add(bulletin);
        await db.SaveChangesAsync(ct);
        var path = Paths.Pdf(bulletin);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, pdf, ct);
        return bulletin;
    }

    /// <summary>Tek sayfalık, yalnızca ASCII metinli PDF (PdfPig yazıcısıyla, standart yazı tipi).</summary>
    private static byte[] SyntheticPdf(params string[] lines)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        for (var i = 0; i < lines.Length; i++)
        {
            page.AddText(lines[i], 9, new PdfPoint(30, 780 - (i * 14)), font);
        }

        return builder.Build();
    }

    /// <summary>Adres başına sıradaki kayıtlı yanıtı döner; son yanıt tekrar eder. Kayıtlı olmayan adres testi kırar.</summary>
    private sealed class FakeFetcher : ISafeBinaryFetcher
    {
        private readonly Dictionary<string, SafeBinaryFetchResult> _responses = new(StringComparer.Ordinal);

        public List<string> Calls { get; } = [];

        public List<SafeBinaryRequest> Requests { get; } = [];

        public FakeFetcher On(Uri url, SafeBinaryFetchResult result) => On(url.AbsoluteUri, result);

        public FakeFetcher On(string url, SafeBinaryFetchResult result)
        {
            _responses[url] = result;
            return this;
        }

        public Task<SafeBinaryFetchResult> FetchBinaryAsync(SafeBinaryRequest request, CancellationToken cancellationToken = default)
        {
            Calls.Add(request.Url.AbsoluteUri);
            Requests.Add(request);
            return _responses.TryGetValue(request.Url.AbsoluteUri, out var r)
                ? Task.FromResult(r)
                : throw new InvalidOperationException("Kayıtlı olmayan istek: " + request.Url);
        }
    }

    private sealed class ThrowingPdfReader(Exception error) : IPdfTextReader
    {
        public Task<PdfTextResult> ReadAsync(byte[] pdf, CancellationToken cancellationToken) => throw error;
    }

    private sealed class FakePdfReader(string? page = null, PdfReadError error = PdfReadError.None) : IPdfTextReader
    {
        public int Reads { get; private set; }

        public Task<PdfTextResult> ReadAsync(byte[] pdf, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(error == PdfReadError.None ? new PdfTextResult([page ?? string.Empty], 1, PdfReadError.None) : PdfTextResult.Failed(error));
        }
    }
}
