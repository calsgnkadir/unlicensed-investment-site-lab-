using System.Globalization;
using System.Text;
using Fraud.Evaluation.Metrics;
using Fraud.Evaluation.Model;
using Fraud.Evaluation.Running;

namespace Fraud.Evaluation.Network;

/// <summary>
/// Yoğunlaşma özeti: Birimler birkaç ağda (ya da NS sağlayıcısında) mı toplanıyor?
/// </summary>
/// <param name="Subjects">Hesaba giren birim sayısı. Ekrana yazılmaz (yalnızca küçük hücre denetiminde kullanılır).</param>
/// <param name="Distinct">Farklı ASN (ya da sağlayıcı) sayısı.</param>
/// <param name="TopShare">En büyük <see cref="NetworkDescription.TopK"/> ağın payı (0–1).</param>
/// <param name="TopWeight">Aynı payın birim cinsinden karşılığı (pay × birim sayısı).</param>
/// <param name="Hhi">Herfindahl-Hirschman endeksi: payların karelerinin toplamı (0–1). 1 = hepsi tek ağda.</param>
public sealed record Concentration(int Subjects, int Distinct, double TopShare, double TopWeight, double Hhi);

/// <summary>Bir grubun ağ betimlemesi. Yalnızca sayılar; alan adı, IP ve (kontrolde) ASN yok.</summary>
/// <param name="Subjects">Gruptaki referanslı birim.</param>
/// <param name="DnsKnown">Taban: Görünüm anında adres sorgusu kaydı olan birim. Bir kapsama sayısıdır, site özelliği değildir.</param>
/// <param name="PortsAnswered">CDN/bulut dışı IP'si için InternetDB cevabı (200 ya da 404) bilinen birim. Kapsama sayısı.</param>
public sealed record NetworkGroupRow(
    string Label,
    bool IsPositive,
    int Subjects,
    bool BelowMinimum,
    int DnsKnown,
    RateResult NxDomain,
    RateResult ServerFailure,
    RateResult NsKnown,
    Concentration? Ns,
    RateResult OnlyCdn,
    RateResult OutsideCdn,
    Concentration? Asn,
    Concentration? AsnOutsideCdn,
    IReadOnlyList<(long Asn, RateResult Share)> SharedAsns,
    int PortsAnswered,
    RateResult PortsListed,
    RateResult PortsBeyondWeb);

/// <summary>
/// SPK pozitifleri ile her kontrol grubunun toplu ağ karşılaştırması (ROADMAP Hafta 8, "Ağ özellikleri ve betimleyici analiz").
/// </summary>
/// <remarks>
/// <para>Bu bir tespit sonucu değildir: Eşik, alarm ve yanlış alarm yok. Yalnızca "o gün bilinen" ağ durumunun betimlemesi.</para>
/// <para><b>Taban:</b> Her oranın paydası aynıdır: görünüm anında DNS kaydı bilinen birimler (adres dönmeyenler dahil). Neden tek
/// taban: İç içe paydalar (ör. "ASN'si bilinenler içinde CDN payı") her alt satırda üst satırın sayısını açık eder. Üst satırın
/// tümleyeni küçükse (ör. 41 bankanın 40'ı çözülüyor) küçük hücre kuralı bütün alt satırları gizlemek zorunda kalırdı.</para>
/// <para><b>Küçük hücre:</b> Kural ölçüm raporuyla aynıdır (<see cref="EvaluationReport.Format"/>): 5'ten küçük sayı ya da tümleyeni
/// yazılmaz; 10'dan az birimde oran ve aralık verilmez. Port satırları iç içedir; üst satır küçük hücreyse alt satır yazılmaz.</para>
/// <para><b>Çıkarma:</b> NXDOMAIN, SERVFAIL, "yalnız CDN" ve "CDN dışında" birbirini dışlar. Taban da yazıldığı için okuyan, yazılan
/// sayıları tabandan çıkarıp geriye kalanı (yazılmayan "diğer" ile gizlenen satırların toplamı) bulur. Bu kalan 5'ten küçükse
/// <see cref="HiddenByRemainder"/> bir satır daha gizler. Ortak ASN'lerde aynı denetim ASN'in kendi üst satırına göre yapılır
/// (<see cref="ListableAsns"/>). Birim, taban ve "InternetDB cevabı bilinen" sayıları kapsama sayısıdır (bizim toplama durumumuz,
/// site özelliği değil); onların arasındaki fark bilerek gizlenmez. Bu kurallar tek rapor içindir, iki raporun farkını korumaz.</para>
/// <para><b>Aralık:</b> Ölçüm raporundaki gibi küme ve (pozitifte) bülten düzeyinde bootstrap: Aynı operatörün ya da aynı toplu
/// kararın siteleri birbirinden bağımsız değildir.</para>
/// <para><b>ASN:</b> Numara yalnızca pozitiflerde ve en az 5 pozitifte (tümleyeni de en az 5) ortak olduğunda yazılır. Kontrol
/// grubunda hiçbir ASN, sağlayıcı ya da NS adı yazılmaz (Kural 4).</para>
/// </remarks>
public static class NetworkDescription
{
    /// <summary>Yoğunlaşmada "en büyük k ağ". 3 seçildi: Önceden yazıldı, veriye bakılarak seçilmedi.</summary>
    public const int TopK = 3;

    /// <summary>Web portları. Bunların dışındaki her açık port "80/443 dışında" sayılır.</summary>
    private static readonly int[] WebPorts = [80, 443];

    /// <param name="seedScope">Bootstrap tohumuna eklenen bölüm adı. Sinyal bölümünde boş (eski tohumlar aynen kalır);
    /// "karardan sonra" bölümünde ayrı bir ad, böylece iki bölüm aynı rastgele diziyi paylaşmaz.</param>
    public static IReadOnlyList<NetworkGroupRow> Compute(
        IReadOnlyList<Subject> subjects, Func<Subject, NetworkProfile> profileOf, EvaluationConfig config, string seedScope = "")
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(profileOf);
        ArgumentNullException.ThrowIfNull(config);

        // Referansı olmayan birim görünüm alamaz; pozitife bağlı kontrol (E05) ölçüm raporundaki gibi ana satırlara girmez.
        var groups = subjects
            .Where(s => s.ReferenceTime is not null && !s.LinkedToPositive)
            .GroupBy(Label, StringComparer.Ordinal)
            .OrderBy(g => g.First().Group).ThenBy(g => g.First().Subgroup);
        var rows = new List<NetworkGroupRow>();
        foreach (var g in groups)
        {
            var members = g.OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
            rows.Add(Row(g.Key, members, members.ToDictionary(s => s.Id, profileOf, StringComparer.Ordinal), config, seedScope));
        }

        return rows;
    }

    /// <summary>Grup adı: pozitiflerde "Positive" (alt grup ayrılmaz), kontrolde ölçüm raporundaki gibi "grup / alt grup".</summary>
    public static string Label(Subject s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return s.IsPositive ? "Positive" : s.Group + " / " + s.Subgroup;
    }

    /// <summary>
    /// Yoğunlaşma. Her birim toplam 1 ağırlık taşır; birden çok ağı varsa ağırlığı onlara eşit bölünür (2 ASN → 0,5 + 0,5).
    /// Böylece çok IP'li bir site tek başına bir ağı "büyük" gösteremez. Pay = ağırlık / birim sayısı; HHI = Σ pay².
    /// </summary>
    /// <param name="keysPerSubject">Her birimin ağları. Ağı olmayan birim hesaba girmez.</param>
    public static Concentration? Concentrate(IReadOnlyList<IReadOnlyList<string>> keysPerSubject)
    {
        ArgumentNullException.ThrowIfNull(keysPerSubject);
        var weights = new Dictionary<string, double>(StringComparer.Ordinal);
        var n = 0;
        foreach (var keys in keysPerSubject)
        {
            var distinct = keys.Distinct(StringComparer.Ordinal).ToList();
            if (distinct.Count == 0)
            {
                continue;
            }

            n++;
            foreach (var key in distinct)
            {
                weights[key] = weights.GetValueOrDefault(key) + 1.0 / distinct.Count;
            }
        }

        if (n == 0)
        {
            return null;
        }

        var sorted = weights.Values.OrderDescending().ToList();
        var top = sorted.Take(TopK).Sum();
        var hhi = sorted.Sum(w => (w / n) * (w / n));
        return new Concentration(n, weights.Count, top / n, top, hhi);
    }

    private static NetworkGroupRow Row(
        string label, List<Subject> members, Dictionary<string, NetworkProfile> profiles, EvaluationConfig config, string seedScope)
    {
        // Tohum anahtarı: bölüm adı + grup adı. Bölüm adı boşken anahtar eskisiyle birebir aynıdır.
        var key = seedScope + label;
        var isPositive = members[0].IsPositive;
        NetworkProfile P(Subject s) => profiles[s.Id];
        static bool AsnKnown(IpView ip) => ip.CdnOrCloud is not null;
        static bool OutsideCdn(IpView ip) => ip.CdnOrCloud == false;
        static bool BeyondWeb(IpView ip) => ip.PortsListed == true && ip.Ports.Any(p => !WebPorts.Contains(p));

        // Taban: DNS kaydı bilinen birimler. Bütün oranlar bu tabanda.
        var dnsKnown = members.Where(s => P(s).Dns is not null).ToList();
        RateResult Rate(Func<Subject, bool> hit, string rowKey) => RateOf(dnsKnown, hit, config, key + "|" + rowKey);

        // Önceden kayıtlı "yeterli örnek yok" kuralı (G2, DECISIONS 2026-11-24): Tek birim bile işaretliyse oran hesaplanmaz.
        var belowMinimum = members.Any(s => s.BuildBelowMinimum);

        // Yalnız port satırları iç içe: CDN dışı IP'si olan → InternetDB cevabı bilinen → InternetDB'de kaydı olan.
        var portsAnswered = dnsKnown.Where(s => P(s).Ips.Any(ip => OutsideCdn(ip) && ip.PortsListed is not null)).ToList();
        var listed = portsAnswered.Where(s => P(s).Ips.Any(ip => OutsideCdn(ip) && ip.PortsListed == true)).ToList();

        // ASN listesi yalnızca pozitiflerde. Kontrol grubunun ASN'i hiçbir biçimde basılmaz.
        var shared = new List<(long Asn, RateResult Share)>();
        if (isPositive && !belowMinimum)
        {
            // Üst satırlar: "CDN dışında" ve "yalnız CDN". Her birimin yalnızca o satırı ilgilendiren ASN'leri.
            var outside = dnsKnown.Where(s => P(s).Ips.Any(OutsideCdn)).Select(s => AsnSet(P(s).Ips.Where(OutsideCdn))).ToList();
            var onlyCdn = dnsKnown.Where(s => P(s).Ips.Any(AsnKnown) && !P(s).Ips.Any(OutsideCdn)).Select(s => AsnSet(P(s).Ips.Where(AsnKnown))).ToList();
            var units = dnsKnown.Select(s => AsnSet(P(s).Ips.Where(AsnKnown))).ToList();
            shared.AddRange(ListableAsns(units, [outside, onlyCdn])
                .Select(asn => (asn, Rate(s => P(s).Ips.Any(ip => AsnKnown(ip) && ip.Asns.Contains(asn)), "asn-" + asn.ToString(CultureInfo.InvariantCulture)))));
        }

        return new NetworkGroupRow(
            label, isPositive, members.Count, belowMinimum, dnsKnown.Count,
            Rate(s => P(s).Dns == DnsState.NxDomain, "nx"),
            Rate(s => P(s).Dns == DnsState.ServerFailure, "servfail"),
            Rate(s => P(s).NsProviders.Count > 0, "ns"),
            Concentrate([.. dnsKnown.Select(s => P(s).NsProviders)]),
            // "Yalnız CDN/bulut": ASN'si bilinen en az bir IP var ve hepsi CDN/bulut. "Dışında": en az bir IP CDN/bulut dışı.
            Rate(s => P(s).Ips.Any(AsnKnown) && !P(s).Ips.Any(OutsideCdn), "only-cdn"),
            Rate(s => P(s).Ips.Any(OutsideCdn), "outside-cdn"),
            Concentrate([.. dnsKnown.Select(s => AsnKeys(P(s).Ips.Where(AsnKnown)))]),
            Concentrate([.. dnsKnown.Select(s => AsnKeys(P(s).Ips.Where(OutsideCdn)))]),
            shared,
            portsAnswered.Count,
            RateOf(portsAnswered, s => P(s).Ips.Any(ip => OutsideCdn(ip) && ip.PortsListed == true), config, key + "|ports-listed"),
            RateOf(listed, s => P(s).Ips.Any(ip => OutsideCdn(ip) && BeyondWeb(ip)), config, key + "|ports-beyond-web"));
    }

    private static HashSet<long> AsnSet(IEnumerable<IpView> ips) => [.. ips.SelectMany(ip => ip.Asns)];

    /// <summary>
    /// Yazılabilecek ASN'ler, en çok birimi olan önce. Üç koşul:
    /// <list type="number">
    /// <item>Tabandaki sayısı ve tümleyeni en az 5.</item>
    /// <item>Geçtiği her üst satırda (CDN dışında, yalnız CDN) sayısı ve tümleyeni en az 5. Örnek: CDN dışında 12 birim varken
    /// "AS… 10" yazılsaydı kalan 2 birimin yalnızca başka ağlarda olduğu görülürdü.</item>
    /// <item>Bir üst satırda, yazılan ASN'lerin hiçbirinde olmayan birim sayısı 5'ten küçük olmamalı (ör. 20 birimde 10 + 8
    /// yazılırsa 2 kalır). Küçükse o üst satırdaki en küçük ASN listeden çıkar. 0 da küçüktür: ASN'lerin toplamı, tümleyeni
    /// küçük diye gizlenen bir üst satırı geri verirdi.</item>
    /// </list>
    /// </summary>
    /// <param name="units">Tabandaki her birimin ASN'leri.</param>
    /// <param name="parents">Üst satırlar; her biri kendi birimlerinin ASN'leri.</param>
    public static IReadOnlyList<long> ListableAsns(IReadOnlyList<HashSet<long>> units, IReadOnlyList<IReadOnlyList<HashSet<long>>> parents)
    {
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(parents);
        static bool Small(IReadOnlyList<HashSet<long>> of, long asn) =>
            EvaluationReport.IsSmallCell(new RateResult(of.Count(u => u.Contains(asn)), of.Count, null, null, null));

        var listed = units.SelectMany(u => u).Distinct()
            .Where(asn => !Small(units, asn) && parents.All(p => !p.Any(u => u.Contains(asn)) || !Small(p, asn)))
            .OrderByDescending(asn => units.Count(u => u.Contains(asn))).ThenBy(asn => asn)
            .ToList();

        // Her turda bir ASN çıkar, bu yüzden döngü biter.
        while (parents.FirstOrDefault(p => p.Any(u => u.Overlaps(listed)) && p.Count(u => !u.Overlaps(listed)) < EvaluationReport.SmallCellLimit) is { } parent)
        {
            listed.Remove(listed.Last(asn => parent.Any(u => u.Contains(asn))));
        }

        return listed;
    }

    /// <summary>Birbirini dışlayan dört satır. Sıra, gizlenme sırasıdır.</summary>
    private enum Cell
    {
        ServerFailure,
        NxDomain,
        OnlyCdn,
        OutsideCdn,
    }

    /// <summary>
    /// Tek başına yazılabilir olduğu halde gizlenmesi gereken satırlar. Kalan = taban − açık yazılan satırlar. Kalan 5'ten küçükse
    /// (0 dahil: gizlenen bir satırın 0 olduğu da anlaşılırdı) bir satır daha gizlenir.
    /// </summary>
    /// <remarks>
    /// Kalan 10'a ulaşana kadar sürer. Neden 5 değil: Gizlenen satır en az 5'tir; yeni kalan 6 olsaydı "5 + 1" diye neredeyse
    /// çözülürdü. Sıra sonuca göre değil sabittir: Altında başka satır olmayan SERVFAIL ve NXDOMAIN önce gizlenir.
    /// </remarks>
    private static HashSet<Cell> HiddenByRemainder(NetworkGroupRow r)
    {
        var printed = new List<(Cell Cell, RateResult Rate)>
        {
            (Cell.ServerFailure, r.ServerFailure), (Cell.NxDomain, r.NxDomain), (Cell.OnlyCdn, r.OnlyCdn), (Cell.OutsideCdn, r.OutsideCdn),
        }.Where(x => !EvaluationReport.IsSmallCell(x.Rate)).ToList();
        var hidden = new HashSet<Cell>();
        var remainder = r.DnsKnown - printed.Sum(x => x.Rate.Hits);
        if (remainder >= EvaluationReport.SmallCellLimit)
        {
            return hidden;
        }

        foreach (var (cell, rate) in printed.TakeWhile(_ => remainder < 2 * EvaluationReport.SmallCellLimit))
        {
            hidden.Add(cell);
            remainder += rate.Hits;
        }

        return hidden;
    }

    private static List<string> AsnKeys(IEnumerable<IpView> ips) =>
        [.. ips.SelectMany(ip => ip.Asns).Select(a => a.ToString(CultureInfo.InvariantCulture))];

    /// <summary>
    /// Bir oran, ölçüm raporundaki <c>MetricsCalculator</c> kuralıyla: 10'dan az birimde oran ve aralık yok. Aralık küme
    /// düzeyinde; pozitifte ayrıca bülten düzeyinde. Tohum grup ve satır adından gelir: Aynı veri her zaman aynı aralığı verir.
    /// </summary>
    private static RateResult RateOf(List<Subject> of, Func<Subject, bool> hit, EvaluationConfig config, string key)
    {
        var hits = of.Count(hit);
        if (of.Count < config.MinCountForRates)
        {
            return new RateResult(hits, of.Count, null, null, null);
        }

        var seed = config.Seed + "|network|" + key;
        var byCluster = Bootstrap.PercentileInterval([.. of.Select(s => new BootstrapRow(s.ClusterId, hit(s)))], config.BootstrapIterations, seed + "|cluster");
        var byBulletin = of.All(s => s.Bulletin is not null)
            ? Bootstrap.PercentileInterval([.. of.Select(s => new BootstrapRow(s.Bulletin!.Value.ToString(), hit(s)))], config.BootstrapIterations, seed + "|bulletin")
            : null;
        return new RateResult(hits, of.Count, (double)hits / of.Count, byCluster, byBulletin);
    }

    /// <summary>Konsol metni. Her sayının yanında "sınır:" notu var (Kural 7).</summary>
    /// <param name="dnsLimit">Grup satırının DNS sınır notu. Boşsa sinyal bölümünün notu (<see cref="Limits.Dns"/>);
    /// "karardan sonra" bölümü kendi notunu verir, çünkü orada ölçüm günü kuralı farklıdır.</param>
    /// <param name="ipLimitSuffix">ASN, CDN ve port satırlarının sınır notuna eklenen metin. "Karardan sonra" bölümü
    /// <see cref="Limits.IpAfter"/> verir: Orada ASN ve port kaydı 7 günlük pencereyle sınırlı değildir (DECISIONS 2026-12-25 madde 4a).</param>
    public static string ToText(IReadOnlyList<NetworkGroupRow> rows, int minCountForRates, string? dnsLimit = null, string? ipLimitSuffix = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        // IP kayıtlarına dayanan satırların notu. Sinyal bölümünde ek yok; "sonra" bölümünde pencere sınırı açıkça yazılır.
        var asnLimit = Limits.Asn + ipLimitSuffix;
        var cdnLimit = Limits.Cdn + ipLimitSuffix;
        var concentrationLimit = Limits.Concentration + ipLimitSuffix;
        var portsLimit = Limits.Ports + ipLimitSuffix;
        var sb = new StringBuilder();
        foreach (var r in rows)
        {
            // Birim ve taban kapsama sayılarıdır (ölçüm raporundaki "test birimi" gibi): yalnızca 5'ten küçükse gizlenir.
            sb.Append("Grup ").Append(r.Label).Append(": birim=").Append(EvaluationReport.Cell(r.Subjects))
                .Append(", taban (DNS kaydı bilinen)=").Append(EvaluationReport.Cell(r.DnsKnown))
                .Append(" | sınır: ").AppendLine(dnsLimit ?? Limits.Dns);
            if (r.BelowMinimum)
            {
                sb.AppendLine("  " + EvaluationReport.BelowMinimumText + " (kurulumda 100'den az üye): ağ oranları verilmez.");
                continue;
            }

            var hidden = HiddenByRemainder(r);
            Line(sb, 1, "NXDOMAIN", r.NxDomain, Limits.Outcome, hidden.Contains(Cell.NxDomain));
            Line(sb, 1, "SERVFAIL", r.ServerFailure, Limits.Outcome, hidden.Contains(Cell.ServerFailure));
            Line(sb, 1, "NS sağlayıcısı bilinen", r.NsKnown, Limits.Ns);
            // Yoğunlaşma yüzdeleri paydayı ele verebilir (ör. %54,5 = 6/11). Bu yüzden yalnızca paydası basılabilen satırlarda yazılır.
            ConcentrationLine(sb, 2, "NS sağlayıcı yoğunlaşması", r.Ns, !EvaluationReport.IsSmallCell(r.NsKnown), minCountForRates, Limits.Ns);
            Line(sb, 1, "Yalnız CDN/bulut arkasında (ASN'si bilinen bütün IP'leri)", r.OnlyCdn, cdnLimit, hidden.Contains(Cell.OnlyCdn));
            Line(sb, 1, "En az bir IP'si CDN/bulut dışında", r.OutsideCdn, cdnLimit, hidden.Contains(Cell.OutsideCdn));
            // ASN'si bilinen birim = "yalnız CDN" + "CDN dışında". Biri gizliyken bu payda öbürünü geri verirdi.
            var outsideOk = !EvaluationReport.IsSmallCell(r.OutsideCdn) && !hidden.Contains(Cell.OutsideCdn);
            var cdnOk = outsideOk && !EvaluationReport.IsSmallCell(r.OnlyCdn) && !hidden.Contains(Cell.OnlyCdn);
            ConcentrationLine(sb, 1, "ASN yoğunlaşması (bütün IP'ler)", r.Asn, cdnOk, minCountForRates, concentrationLimit);
            ConcentrationLine(sb, 1, "ASN yoğunlaşması (yalnız CDN/bulut dışı IP'ler)", r.AsnOutsideCdn, outsideOk, minCountForRates, concentrationLimit);
            if (r.IsPositive)
            {
                sb.Append("  Ortak ASN (en az 5 pozitif ve tümleyeni en az 5): ")
                    .Append(r.SharedAsns.Count == 0
                        ? "yok ya da küçük hücre"
                        : string.Join("; ", r.SharedAsns.Select(x => "AS" + x.Asn.ToString(CultureInfo.InvariantCulture) + " " + EvaluationReport.Format(x.Share))))
                    .Append(" | sınır: ").AppendLine(asnLimit);
            }

            // Port satırları iç içe: Üst satır küçük hücreyse alt satırın paydası onu açık ederdi, yazılmaz.
            sb.Append("    InternetDB cevabı bilinen (CDN/bulut dışı IP'si olanlardan): ")
                .Append(outsideOk ? EvaluationReport.Cell(r.PortsAnswered) : "- (üst satır küçük hücre: yazılmadı)")
                .Append(" | sınır: ").AppendLine(portsLimit);
            Line(sb, 3, "InternetDB'de kaydı olan (404 değil)", outsideOk ? r.PortsListed : null, portsLimit);
            Line(sb, 4, "80/443 dışında açık port", outsideOk && !EvaluationReport.IsSmallCell(r.PortsListed) ? r.PortsBeyondWeb : null, portsLimit);
        }

        return sb.ToString();
    }

    /// <summary>Bir oran satırı. <paramref name="rate"/> boşsa üst satır küçük hücredir: "-" yazılır, sayı yazılmaz.</summary>
    /// <param name="hiddenByRemainder">Satırın kendisi küçük değil, ama yazılsaydı kalan küçük hücre çıkarmayla bulunurdu.</param>
    private static void Line(StringBuilder sb, int depth, string label, RateResult? rate, string limit, bool hiddenByRemainder = false) =>
        sb.Append(new string(' ', depth * 2)).Append(label).Append(": ")
            .Append(hiddenByRemainder ? "- (yazılmadı: öteki satırlarla birlikte küçük bir hücreyi ele verirdi)"
                : rate is null ? "- (üst satır küçük hücre: yazılmadı)"
                : EvaluationReport.Format(rate))
            .Append(" | sınır: ").AppendLine(limit);

    /// <summary>
    /// Yoğunlaşma satırı. Birim sayısı yazılmaz; ama yüzde, küçük sayılarda paydayı ele verebilir. Bu yüzden
    /// <paramref name="parentOk"/> yanlışsa (paydanın satırı küçük hücre) hiçbir şey yazılmaz. Pay ve HHI ancak en az 5 farklı ağ ve en az <paramref name="minCount"/> birim
    /// varsa yazılır: 2–4 ağda HHI ve en büyük pay, ağ başına sayıyı geri hesaplatabilirdi. En büyük k ağın birim cinsinden
    /// karşılığı ya da tümleyeni 5'ten küçükse o pay da HHI da yazılmaz: HHI üç haneyle, birim ve ağ sayısı bilinirken çoğu kez
    /// dağılımı tek çözümle geri verir (THREAT_MODEL D2).
    /// </summary>
    private static void ConcentrationLine(StringBuilder sb, int depth, string label, Concentration? c, bool parentOk, int minCount, string limit)
    {
        sb.Append(new string(' ', depth * 2)).Append(label).Append(": ");
        if (!parentOk)
        {
            sb.Append("- (paydası küçük hücre: yazılmadı)");
        }
        else if (c is null)
        {
            sb.Append("- (veri yok)");
        }
        else if (c.Subjects < minCount || c.Distinct < EvaluationReport.SmallCellLimit)
        {
            sb.Append("farklı ağ=").Append(EvaluationReport.Cell(c.Distinct)).Append(" (az birim ya da az ağ: pay ve HHI yazılmaz)");
        }
        else
        {
            var topHidden = c.TopWeight < EvaluationReport.SmallCellLimit || c.Subjects - c.TopWeight < EvaluationReport.SmallCellLimit;
            sb.Append("farklı ağ=").Append(EvaluationReport.Cell(c.Distinct))
                .Append(", en büyük ").Append(TopK.ToString(CultureInfo.InvariantCulture)).Append(" ağın payı=")
                .Append(topHidden ? "- (küçük hücre)" : Percent(c.TopShare))
                .Append(", HHI=").Append(topHidden ? "- (küçük hücre)" : c.Hhi.ToString("0.000", CultureInfo.InvariantCulture));
        }

        sb.Append(" | sınır: ").AppendLine(limit);
    }

    private static string Percent(double value) => (value * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";

    /// <summary>Her satırın yanına yazılan veri sınırları. Kısa tutuldu; ayrıntı başlıkta ve DECISIONS.md'de.</summary>
    public static class Limits
    {
        public const string Dns = "tek ölçüm konumu, yalnız DoH, referanstan önceki son ölçüm günü; DNS ölçümü 2026-11-13'te başladı";
        public const string DnsAfter = "tek ölçüm konumu, yalnız DoH, referans gününden sonra ve ortak 7 günlük penceredeki son ölçüm günü; sinyal değil";
        public const string Outcome = "payda taban; o günkü çözücü cevabı, engel DNS cevabını değiştirebilir (DoH ile azaltıldı, kanıtlanmadı)";
        public const string Ns = "payda taban; sağlayıcı = NS sunucu adının kayıtlı alan adı, adı hiç yazılmaz";
        public const string Asn = "payda taban; RIPEstat yalnız sorgu günündeki ASN'i verir, ASN'si bilinmeyen IP sayılmaz";
        public const string Cdn = "payda taban (adres dönmeyenler dahil); CDN/bulut = RipeStat:CdnAsns, listede olmayan büyük barındırıcı 'dışında' sayılır";
        public const string Concentration = "aralık hesaplanmadı; çok ağlı birimin ağırlığı ağlarına bölünür";
        public const string Ports = "InternetDB haftalık ve geçmişsiz; CDN/bulut IP'leri hariç; hata 'kayıt yok' sayılmaz";

        /// <summary>
        /// "Karardan sonra" bölümünde IP satırlarına eklenen not. <see cref="NetworkIndex.ProfileAfter"/> ASN ve port için
        /// karardan sonraki EN SON kaydı alır, 7 günlük pencereyle sınırlamaz (InternetDB haftalık, pencereye düşmeyebilir).
        /// Bu yüzden bu satırlar pencereden daha eski bir RIPEstat ya da InternetDB kaydına dayanabilir; okuyan bunu bilmelidir.
        /// </summary>
        public const string IpAfter = "; karardan sonra: ASN ve port kaydı 7 günlük pencereyle sınırlı değil, karardan sonraki en son kayıt (pencereden eski olabilir)";
    }
}
