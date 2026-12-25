using Fraud.Collectors.OfficialActions;
using Fraud.Collectors.SpkBulletins;
using Fraud.Domain.OfficialActions;
using Fraud.Infrastructure.DomainNames;

namespace Fraud.Integration.Tests.SpkBulletins;

// Bütün metinler uydurmadır. Alan adları ".example" ile biter; bülten numaraları ve bağlantılar gerçek değildir.
[Trait("Category", "Unit")]
public sealed class SpkParsingTests
{
    private static readonly Uri Page = new("https://spk.gov.tr/spk-bultenleri/2026-yili-spk-bultenleri");

    /// <summary>
    /// Uydurma Public Suffix List: "example" ICANN soneği, "siteler.example" özel bölümde bir barındırma soneği.
    /// Böylece ortak barındırma kiracısı gerçek bir servis adı kullanmadan sınanır.
    /// </summary>
    private const string IcannList = "// ===BEGIN ICANN DOMAINS===\nexample\ncom\n// ===END ICANN DOMAINS===\n";

    private const string FullList = IcannList + "// ===BEGIN PRIVATE DOMAINS===\nsiteler.example\n// ===END PRIVATE DOMAINS===\n";

    internal static SpkBlockListExtractor Extractor(params string[] extraPlatforms)
    {
        var options = new OfficialActionImportOptions();
        foreach (var p in extraPlatforms)
        {
            options.PlatformDomains.Add(p);
        }

        return new SpkBlockListExtractor(
            new PublicSuffixDomainNormalizer(FullList), new SharedHostingDetector(new PublicSuffixDomainNormalizer(IcannList)), options);
    }

    internal const string Footer =
        "MERKEZ Eskişehir Yolu 8.Km No:1 06530 ANKARA Tel: (312) 000 00 00 www.spk.gov.tr\nİSTANBUL TEMSİLCİLİĞİ Örnek Cad. No:1 İSTANBUL";

    internal static string FirstPage(string number = "2026/5", string date = "15/01/2026") =>
        $"{Footer}\n1\nSERMAYE PİYASASI KURULU\nBÜLTENİ\n{number}  {date}\nA. İZAHNAME ONAYLARI\nBu bölümde karar yok.";

    // ---- Liste sayfası ----

    [Theory]
    [InlineData("2026-80.pdf", 80)]
    [InlineData("2026-5.docx.pdf", 5)]     // Aşama 0'da atlanan biçim
    [InlineData("2026-87-.pdf", 87)]
    [InlineData("2026-9.PDF", 9)]
    [InlineData("2026-5%20(1).pdf", 5)]
    public void File_number_is_read_loosely(string name, int expected)
    {
        var number = SpkListingParser.ParseFileNumber(new Uri("https://spk.gov.tr/data/0123456789abcdef01234567/" + name));
        Assert.Equal((2026, expected), number);
    }

    [Theory]
    [InlineData("2026-1234.pdf")] // dört haneli sıra yok
    [InlineData("2026-0.pdf")]
    [InlineData("rehber-2026-5.pdf")]
    [InlineData("2026-5.docx")]
    public void Other_file_names_are_not_bulletins(string name) =>
        Assert.Null(SpkListingParser.ParseFileNumber(new Uri("https://spk.gov.tr/data/x/" + name)));

    [Fact]
    public void Listing_keeps_only_official_pdf_links_and_reads_one_date_per_row()
    {
        const string html = """
            <ul>
              <li><a href="/data/aaa/2026-87-.pdf">2026/87</a> <span>12.12.2026</span></li>
              <li><a href="https://spk.gov.tr/data/bbb/2026-80.pdf">2026/80</a> <span>13 Kasım 2026</span></li>
              <li><a href='/data/ccc/2026-5.docx.pdf'>2026/5</a> <span>15/01/2026</span></li>
              <li><a href="/data/ddd/2026-5.pdf">2026/5 kopya</a></li>
              <li><a href="https://baska.example/2026-81.pdf">sahte</a> 14.11.2026</li>
              <li><a href="http://spk.gov.tr/data/eee/2026-82.pdf">düz http</a></li>
              <li><a href="/data/fff/2025-90.pdf">geçen yıl</a></li>
              <li><a href="/data/ggg/rehber.pdf">rehber</a> 01.01.2026 02.01.2026</li>
            </ul>
            """;

        var page = SpkListingParser.Parse(html, Page, 2026, SpkBulletinOptions.AllowedHosts);

        Assert.Equal([87, 80, 5], page.Bulletins.Select(b => b.Sequence));
        Assert.Equal(new DateOnly(2026, 12, 12), page.Bulletins[0].ListingDate);
        Assert.Equal(new DateOnly(2026, 11, 13), page.Bulletins[1].ListingDate);
        Assert.Equal(new DateOnly(2026, 1, 15), page.Bulletins[2].ListingDate);
        Assert.Equal("https://spk.gov.tr/data/ccc/2026-5.docx.pdf", page.Bulletins[2].Url.AbsoluteUri);
        Assert.Equal(8, page.PdfLinks);
        Assert.Equal(2, page.ForeignHostLinks); // başka ana bilgisayar ve düz http
        Assert.Equal(1, page.OtherYear);
        Assert.Equal(1, page.UnparsedNames);
        Assert.Equal(1, page.DuplicateNumbers);
    }

    // ---- Sınırlar (THREAT_MODEL B1, B2) ----

    [Fact]
    public void Links_longer_than_the_column_are_counted_and_skipped()
    {
        var longPath = "/data/" + new string('a', SpkBulletin.MaxUrlLength) + "/2026-81.pdf";
        var html = $"<a href=\"{longPath}\">x</a><a href=\"/data/b/2026-80.pdf\">y</a>";

        var page = SpkListingParser.Parse(html, Page, 2026, SpkBulletinOptions.AllowedHosts);

        Assert.Equal((1, false), (page.OverlongLinks, page.LimitExceeded));
        Assert.Equal([80], page.Bulletins.Select(b => b.Sequence));
    }

    /// <summary>Karesel çalışan girdiler. Süre sınırı olmasa dakikalar sürerdi; sonuç "okunamadı"dır, "bülten yok" değil.</summary>
    [Theory]
    [InlineData("<a href=\"/data/a/2026-1.pdf\">x</a>", "<")]
    [InlineData("<a href=\"", ".pdf?")]
    public void Hostile_listing_finishes_within_a_bounded_time(string prefix, string repeated)
    {
        var html = prefix + string.Concat(Enumerable.Repeat(repeated, 2_000_000 / repeated.Length));
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var page = SpkListingParser.Parse(html, Page, 2026, SpkBulletinOptions.AllowedHosts);

        Assert.True(page.LimitExceeded);
        Assert.Empty(page.Bulletins);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), watch.Elapsed.ToString());
    }

    [Fact]
    public void Too_many_links_is_a_limit_not_a_partial_list()
    {
        var html = string.Concat(Enumerable.Repeat("<a href=\"/data/b/2026-80.pdf\">y</a>", SpkListingParser.MaxPdfLinks + 1));

        var page = SpkListingParser.Parse(html, Page, 2026, SpkBulletinOptions.AllowedHosts);

        Assert.True(page.LimitExceeded);
        Assert.Empty(page.Bulletins);
    }

    private const string BlockSentence =
        "d) SPKn'nun 99/3 maddesi uyarınca aşağıda adresleri yer alan internet sitelerine erişimin engellenmesi için karar verilmiştir.\n";

    public static TheoryData<string> OverLimitTexts() => new(
        new string('a', SpkBlockListExtractor.MaxTotalChars),                                                            // toplam metin
        string.Concat(Enumerable.Repeat("a b\n", SpkBlockListExtractor.MaxLines + 1)),                                    // satır sayısı
        new string('a', SpkBlockListExtractor.MaxLineChars + 1),                                                         // tek satır
        string.Concat(Enumerable.Repeat("ab.cd-\n", SpkBlockListExtractor.MaxLineChars / 5)),                            // birleşen satır
        BlockSentence + string.Concat(Enumerable.Range(0, 3001).Select(i => $"• a{i}.example\n")),                        // liste satırı
        string.Concat(Enumerable.Range(0, SpkBlockListExtractor.MaxCandidates + 1).Select(i => $"a{i}.example\n")));     // aday sayısı

    /// <summary>Her sınır bülteni incelemeye gönderir ve hiç aday yazdırmaz: Kesilmiş liste tam sanılmasın.</summary>
    [Theory]
    [MemberData(nameof(OverLimitTexts), DisableDiscoveryEnumeration = true)]
    public void Every_extraction_limit_sends_the_bulletin_to_review_without_partial_candidates(string body)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var result = Extractor().Extract([FirstPage() + "\n" + body]);

        Assert.Equal(SpkReviewReasons.ExtractionLimit, result.Reasons);
        Assert.Empty(result.Candidates);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), watch.Elapsed.ToString());
    }

    /// <summary>
    /// Kısa satırlara bölünmüş engel cümleleri listeyi bitirmez. Eskiden her biri aynı kalan satırları yeniden aday yapıyordu
    /// (karesel). Artık satır bir kez okunur: 40 cümle ve 1.200 adres, 5.000 aday sınırına takılmaz ve belirsizlik işaretlenir.
    /// </summary>
    [Fact]
    public void Repeated_block_sentences_read_each_list_line_once()
    {
        var body = BlockSentence + string.Concat(Enumerable.Range(0, 40).Select(s =>
            string.Concat(Enumerable.Range(0, 30).Select(i => $"• ad{s}x{i}.example\n")) + "internet sitelerine\nerişimin engellenmesi\nverilmiştir\n"));

        var result = Extractor().Extract([FirstPage() + "\n" + body]);

        Assert.False(result.Reasons.HasFlag(SpkReviewReasons.ExtractionLimit));
        Assert.True(result.Reasons.HasFlag(SpkReviewReasons.TriggerWithoutList));
        Assert.Equal(1200, result.Candidates.Count);
        Assert.Equal(1, result.BlockLists);
    }

    // ---- PDF başlığı ----

    [Theory]
    [InlineData("SERMAYE PİYASASI KURULU\nBÜLTENİ\n2026/5  15/01/2026\n")]
    [InlineData("SERMAYE PİYASASI KURULU\nBÜLTENİ\n2026/5 \n15/01/2026 \n")]
    [InlineData("sermaye piyasasi kurulu bulteni 2026 / 5 15/01/2026")]
    public void Header_is_read_from_the_line_after_the_title(string text) =>
        Assert.Equal(new BulletinHeader(2026, 5, new DateOnly(2026, 1, 15)), SpkText.ReadHeader(text));

    [Theory]
    [InlineData("SERMAYE PİYASASI KURULU\nBÜLTENİ\n2026/5\nA. İZAHNAME\nKarar tarihi 15/01/2026")] // tarih başlıkta değil
    [InlineData("SERMAYE PİYASASI KURULU\nBÜLTENİ\n2026/5 31/02/2026")]                         // geçersiz tarih
    [InlineData("2026/5 15/01/2026")]                                                            // başlık sözcüğü yok
    public void Header_is_not_guessed(string text) => Assert.Null(SpkText.ReadHeader(text));

    // ---- Engel listesi ----

    [Fact]
    public void Two_block_lists_are_read_with_their_categories_and_the_footer_is_ignored()
    {
        var page2 = $"""
            {Footer}
            3. Diğer Yaptırım, Tedbir ve İşlem Yasakları
            a) Türkiye'de yerleşik kişilere yönelik olarak internet aracılığıyla yurt dışında izinsiz kripto varlık hizmet sağlayıcılığı ve
            kaldıraçlı işlem yaptırdığı tespit edilen internet sitelerinin adresleri aşağıda verilmiş olup, anılan internet sitelerine erişimin
            engellenmesi için Sermaye Piyasası Kanunu'nun 99/A maddesinin üçüncü fıkrası ile 99'uncu maddesinin dördüncü fıkrası
            uyarınca gerekli hukuki işlemlerin yapılmasına karar verilmiştir.
            • https://www.birinci-ornek.example
            • https://ikinci-ornek.example/tr/giris
            • https://ornek-
            bolunmus.example
            2
            """;
        var page3 = $"""
            {Footer}
            • https://ucuncu.example
            b) Türkiye'de yerleşik kişilere yönelik olarak internet aracılığıyla yurt dışında izinsiz kaldıraçlı işlem yaptırdığı tespit edilen
            internet sitelerinin adresleri aşağıda verilmiş olup, anılan internet sitelerine erişimin engellenmesi için Sermaye Piyasası
            Kanunu'nun 99 uncu maddesinin dördüncü fıkrası uyarınca gerekli hukuki işlemlerin yapılmasına karar verilmiştir.
            • panel.dorduncu.example
            • https://besinci.example
            c) Bu madde başka bir karar içindir ve uzun bir cümleyle devam eder.
            3
            """;

        var result = Extractor().Extract([FirstPage(), page2, page3]);

        Assert.Equal(new BulletinHeader(2026, 5, new DateOnly(2026, 1, 15)), result.Header);
        Assert.Equal(SpkReviewReasons.None, result.Reasons);
        Assert.Equal(2, result.BlockLists);
        Assert.Equal(
            [
                ("birinci-ornek.example", OfficialActionCategory.Other, 2),
                ("ikinci-ornek.example", OfficialActionCategory.Other, 2),
                ("ornek-bolunmus.example", OfficialActionCategory.Other, 2), // satır sonunda bölünmüş adres birleşti
                ("ucuncu.example", OfficialActionCategory.Other, 3),         // liste sayfa sonunda sürdü
                ("dorduncu.example", OfficialActionCategory.Leveraged, 3),   // alt alan adı: kayıtlı alan adı yazılır
                ("besinci.example", OfficialActionCategory.Leveraged, 3),
            ],
            result.Candidates.Select(c => (c.RegistrableDomain, c.Category!.Value, c.Page)));
        Assert.Equal("panel.dorduncu.example", result.Candidates.Single(c => c.RegistrableDomain == "dorduncu.example").ListedHost);
        Assert.Equal("99/A", result.Candidates[0].Articles);
        Assert.All(result.Candidates, c => Assert.Equal(CandidateKind.Block, c.Kind));
    }

    [Fact]
    public void Platform_and_shared_hosting_entries_are_kept_but_never_marked_as_block()
    {
        var page = $"""
            {FirstPage()}
            d) SPKn'nun 99/3 maddesi uyarınca aşağıda adresleri yer alan internet sitelerine erişimin engellenmesi için
            gerekli hukuki işlemlerin yapılmasına karar verilmiştir.
            • https://magaza.example/uygulama/ornek-uygulama
            • https://kiraci.siteler.example
            • https://gercek-hedef.example
            """;

        var result = Extractor("magaza.example").Extract([page]);

        Assert.Equal(
            [(CandidateKind.Platform, "magaza.example"), (CandidateKind.SharedHosting, "kiraci.siteler.example"), (CandidateKind.Block, "gercek-hedef.example")],
            result.Candidates.Select(c => (c.Kind, c.RegistrableDomain)));
        Assert.Equal(1, result.BlockCount);
        Assert.Equal(OfficialActionCategory.Other, result.Candidates[2].Category);
    }

    [Fact]
    public void Addresses_outside_the_block_list_are_recorded_separately_and_flagged()
    {
        var page = $"""
            {FirstPage()}
            a) Aşağıdaki tabloda yer alan kişiler hakkında suç duyurusunda bulunulmasına karar verilmiştir.
            "Ornek Forex" uzantılı internet sitesi suc-tablosu.example içerik sağlayıcıları
            iletişim: destek@posta-ornek.example
            Ayrıntı için www.kap.org.tr ve www.spk.gov.tr adreslerine bakınız.
            Sosyal medya hesaplarından yapılan yayınlarla ilgili olarak içeriğin çıkartılması ve/veya erişimin engellenmesi amacıyla
            bildirimde bulunulmasına karar verilmiştir.
            """;

        // Gerçek (gömülü) liste: "gov.tr", "kap.org.tr" ve "km" sonekleri tanınsın; resmi adres ve "8.Km" kuralı sınansın.
        var extractor = new SpkBlockListExtractor(new PublicSuffixDomainNormalizer(), SharedHostingDetector.Default, new OfficialActionImportOptions());
        var result = extractor.Extract([page]);

        // Suç duyurusu tablosu pozitif değil; e-posta adresi, resmi adresler ve "8.Km" alınmaz; 101/3 cümlesi liste getirmez.
        var only = Assert.Single(result.Candidates);
        Assert.Equal((CandidateKind.OutsideList, "suc-tablosu.example"), (only.Kind, only.RegistrableDomain));
        Assert.Equal(SpkReviewReasons.OutsideAddresses, result.Reasons);
        Assert.Equal(0, result.BlockCount);
    }

    [Fact]
    public void A_removal_or_correction_sentence_is_never_read_as_a_block_list()
    {
        var page = $"""
            {FirstPage()}
            e) Kurulumuzun önceki kararıyla aşağıda adresleri yer alan internet sitelerine erişimin engellenmesi kararının
            kaldırılmasına karar verilmiştir.
            • https://geri-alinan.example
            """;

        var result = Extractor().Extract([page]);

        var only = Assert.Single(result.Candidates);
        Assert.Equal(CandidateKind.CorrectionSuspect, only.Kind);
        Assert.True(result.Reasons.HasFlag(SpkReviewReasons.CorrectionWording));
        Assert.Equal(0, result.BlockCount);
    }

    [Fact]
    public void A_text_bullet_inside_the_list_keeps_the_list_open_but_asks_for_review()
    {
        var page = $"""
            {FirstPage()}
            d) SPKn'nun 99/3 maddesi uyarınca aşağıda adresleri yer alan internet siteleri ve sosyal medya hesabına
            erişimin engellenmesi için gerekli hukuki işlemlerin yapılmasına karar verilmiştir.
            • https://bir.example
            • "Ornek Menkul" unvanı taklit edilerek kullanılan sosyal medya hesabı
            • https://iki.example
            """;

        var result = Extractor().Extract([page]);

        Assert.Equal(["bir.example", "iki.example"], result.Candidates.Select(c => c.RegistrableDomain));
        Assert.Equal(SpkReviewReasons.UnparsedListLines, result.Reasons);
    }

    [Fact]
    public void Unclear_bulletins_are_flagged_not_reported_as_no_block()
    {
        var noList = Extractor().Extract([FirstPage() + "\nf) aşağıda adresleri yer alan internet sitelerine erişimin engellenmesi için işlem başlatıldı"]);
        Assert.True(noList.Reasons.HasFlag(SpkReviewReasons.TriggerWithoutList));

        var empty = Extractor().Extract(["", " "]);
        Assert.Equal(SpkReviewReasons.HeaderUnreadable | SpkReviewReasons.NoText, empty.Reasons);

        var clean = Extractor().Extract([FirstPage()]);
        Assert.Equal(SpkReviewReasons.None, clean.Reasons);
        Assert.Empty(clean.Candidates);
    }

    // ---- Aday dosyası ----

    [Fact]
    public void Candidate_file_keeps_the_three_times_apart_and_leaves_approval_empty()
    {
        var bulletin = new SpkBulletin(2026, 5, new Uri("https://spk.gov.tr/data/ccc/2026-5.docx.pdf"), new DateOnly(2026, 1, 16),
            new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero), backfill: true);
        var extraction = new BulletinExtraction(
            new BulletinHeader(2026, 5, new DateOnly(2026, 1, 15)),
            [new BulletinCandidate(CandidateKind.Block, "ornek.example", "www.ornek.example", 2, OfficialActionCategory.Leveraged, "99/4")],
            SpkReviewReasons.None, 1, 0);

        var text = System.Text.Encoding.UTF8.GetString(SpkCandidateFile.Build(bulletin, extraction)).TrimStart('\uFEFF');
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(string.Join(',', SpkCandidateFile.Columns), lines[0]);
        Assert.Equal(
            ",engel,ornek.example,www.ornek.example,2026/5,2026-01-15,kaldıraçlı,https://spk.gov.tr/data/ccc/2026-5.docx.pdf,2,99/4,2026-01-16,2026-12-25T06:00:00Z,evet,,",
            lines[1]);
    }

    [Fact]
    public void Candidate_file_records_a_review_row_when_nothing_was_found()
    {
        var bulletin = new SpkBulletin(2026, 6, new Uri("https://spk.gov.tr/data/x/2026-6.pdf"), null, DateTimeOffset.UnixEpoch, backfill: false);
        var extraction = new BulletinExtraction(null, [], SpkReviewReasons.PdfUnreadable, 0, 0);

        var text = System.Text.Encoding.UTF8.GetString(SpkCandidateFile.Build(bulletin, extraction));

        Assert.Contains(",inceleme,,,2026/6,,", text, StringComparison.Ordinal);
        Assert.Contains("PdfUnreadable", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("=HYPERLINK(1)", "'=HYPERLINK(1)")]
    [InlineData("+1", "'+1")]
    [InlineData("@x", "'@x")]
    [InlineData("ornek.example", "ornek.example")]
    [InlineData("a\nb", "a b")]
    public void Cells_cannot_start_a_formula(string value, string expected) => Assert.Equal(expected, SpkCandidateFile.SafeCell(value));

    // ---- Ayarlar ----

    [Fact]
    public void Options_cannot_lower_the_interval_or_leave_the_official_host()
    {
        Assert.Throws<InvalidOperationException>(() => new SpkBulletinOptions { RequestInterval = TimeSpan.FromSeconds(4) }.Validate());
        Assert.Throws<InvalidOperationException>(() => new SpkBulletinOptions { ListUrlTemplate = "https://baska.example/{0}" }.Validate());
        Assert.Throws<InvalidOperationException>(() => new SpkBulletinOptions { ListUrlTemplate = "http://spk.gov.tr/{0}" }.Validate());
        new SpkBulletinOptions().Validate();
        Assert.Equal("https://spk.gov.tr/spk-bultenleri/2027-yili-spk-bultenleri?s=2", new SpkBulletinOptions().ListUrl(2027, 2).AbsoluteUri);
    }

    [Theory]
    [InlineData(true, null, true)]                  // ilk toplu indirme
    [InlineData(false, "2026-12-24", false)]        // dün listelendi, bugün görüldü
    [InlineData(false, "2026-12-23", true)]         // liste tarihinden günler sonra görüldü
    [InlineData(false, null, false)]
    public void Backfill_rule(bool firstRun, string? listingDate, bool expected) =>
        Assert.Equal(expected, SpkBulletinFetchRunner.IsBackfill(
            firstRun, listingDate is null ? null : DateOnly.Parse(listingDate, System.Globalization.CultureInfo.InvariantCulture),
            new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero)));
}
