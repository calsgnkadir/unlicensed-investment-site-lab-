using System.Globalization;
using System.Text;
using Fraud.Evaluation.Clustering;
using Fraud.Evaluation.Metrics;
using Fraud.Evaluation.Model;
using Fraud.Evaluation.Network;
using Fraud.Evaluation.Splitting;

namespace Fraud.Evaluation.Running;

/// <summary>Bir çalıştırmanın toplu sonucu. Alan adı ve birim kimliği içermez; yalnızca sayılar.</summary>
/// <param name="Threshold">Eşik. İleriye dönük testte eşik yoktur (alarmlar taahhüt dosyasından gelir): <see cref="double.NaN"/>.</param>
public sealed record EvaluationReport(
    EvaluationMode Mode,
    string SignalName,
    double Threshold,
    double TargetFalseAlarmRate,
    int TuningCalibrationControls,
    IReadOnlyDictionary<SplitPart, int> SplitCounts,
    int MovedForIntegrity,
    int LagPoolSize,
    int ControlsWithoutReference,
    int TestPositives,
    int TestControls,
    RateResult Recall,
    IReadOnlyList<(Subgroup Subgroup, RateResult Recall)> RecallBySubgroup,
    IReadOnlyList<StratumResult> Strata,
    EarlyWarning EarlyWarning,
    double BaseRate,
    int BootstrapIterations,
    LockedRunTicket? Lock)
{
    /// <summary>Bu sayının altındaki her sayı "&lt;5" olarak yazılır (E6, küçük hücre bastırma).</summary>
    public const int SmallCellLimit = 5;

    /// <summary>Ölçümden düşen birimlerin nedenleri (sayı). Kural değişikliklerinin etkisi buradan görünür.</summary>
    public IReadOnlyList<(string Reason, int Count)> Dropped { get; init; } = [];

    /// <summary>Veri kapsaması uyarıları (<see cref="CoverageCheck"/>).</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>Çalıştırmanın "şimdi" kabul ettiği an (kontrol referansının üst sınırı).</summary>
    public DateTimeOffset? EvaluatedAt { get; init; }

    /// <summary>Kontrol referans kuralı (MatchedLag ya da FirstCertificate).</summary>
    public ControlReferencePolicy? ControlReference { get; init; }

    /// <summary>Eşik kümesinin (ayar bölmesi) kaynak grubuna göre sayıları: G4a, G4b. İleriye dönük testte boş (eşik yok).</summary>
    public IReadOnlyList<(string Source, int Count)> CalibrationComposition { get; init; } = [];

    /// <summary>Grup sızıntısı duyarlılık satırı (DECISIONS 2026-11-25 madde 2). İleriye dönük testte yok.</summary>
    public ClusterSensitivity? Sensitivity { get; init; }

    /// <summary>G4b'de seçim anında "yeni" (ilk sertifikası en çok 28 günlük) üye yok: yeni sitelerde yanlış alarm ölçülemedi.</summary>
    public bool NewSitesNotMeasured { get; init; }

    public const string NewSitesNotMeasuredText =
        "SINIR: Yeni sitelerde yanlış alarm ölçülmedi. G4b'de seçildiği anda ilk sertifikası en çok 28 günlük olan üye yok.";

    /// <summary>Geriye dönük testin adı ve sınırı (DECISIONS 2027-01-01 karar 1).</summary>
    public const string NotBlindText =
        "Bu bir geriye dönük testtir, kör test değildir: Siteler bültenlerden elle incelendi ve adları görüldü.";

    /// <summary>Konsola basılan metin. Her oranın yanında ham sayı, aralık ve sınır notu var (Kural 7).</summary>
    public string ToText()
    {
        var sb = new StringBuilder();
        if (Lock is { IsRerun: true })
        {
            sb.AppendLine("*** YENİDEN ÇALIŞTIRMA: Kilitli test daha önce çalıştı. Bu sonuç ilk sonuç DEĞİLDİR. ***");
            sb.AppendLine(Line("İlk çalıştırma", Lock.First.StartedAt.ToString("u", CultureInfo.InvariantCulture) + " commit " + Lock.First.Commit));
            sb.AppendLine(Line("Gerekçe", Lock.Current.RerunReason ?? "-"));
        }

        if (Lock is not null)
        {
            sb.AppendLine(Line("Kilitli test denemesi", Lock.Attempts.ToString(CultureInfo.InvariantCulture)
                + " (ilk başlangıç " + Lock.First.StartedAt.ToString("u", CultureInfo.InvariantCulture) + "; yarıda kesilen denemeler sonuç basmadı)"));
        }

        if (Mode == EvaluationMode.Historical)
        {
            sb.AppendLine(NotBlindText);
        }

        if (NewSitesNotMeasured)
        {
            sb.AppendLine(NewSitesNotMeasuredText);
        }

        foreach (var warning in Warnings)
        {
            sb.AppendLine(warning);
        }

        sb.AppendLine(Line("Kip", Mode == EvaluationMode.Historical ? Mode + " (geriye dönük test)" : Mode.ToString()));
        sb.AppendLine(Line("Sinyal", SignalName));
        sb.AppendLine(Line("Eşik", double.IsNaN(Threshold)
            ? "yok (alarmlar taahhüt edilmiş listeden okundu)"
            : Threshold.ToString("R", CultureInfo.InvariantCulture)
              + " (ayar kontrollerinde hedef yanlış alarm " + Percent(TargetFalseAlarmRate) + ", n=" + TuningCalibrationControls + ")"));
        if (CalibrationComposition.Count > 0)
        {
            sb.AppendLine(Line("Eşik kümesi (ayar)", CompositionText(CalibrationComposition)));
        }

        if (EvaluatedAt is { } at)
        {
            sb.AppendLine(Line("Değerlendirme anı", at.ToString("u", CultureInfo.InvariantCulture)));
        }

        sb.AppendLine(Line("Bölme", string.Join(", ", SplitCounts.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value))
            + "; bütünlük için taşınan=" + MovedForIntegrity));
        sb.AppendLine(Line("Kontrol referansı", (ControlReference?.ToString() ?? "-") + ", gecikme havuzu (ayar pozitifi)=" + LagPoolSize
            + ", referanssız kontrol=" + ControlsWithoutReference));
        if (Dropped.Count > 0)
        {
            sb.AppendLine(Line("Dışarıda kalan", string.Join(", ", Dropped.Select(d => d.Reason + "=" + d.Count))));
        }

        sb.AppendLine(Line("Test", "pozitif=" + TestPositives + ", kontrol=" + Cell(TestControls)));
        sb.AppendLine(Line("Recall", FormatRecall(Recall)));
        foreach (var (subgroup, text) in SubgroupTexts(RecallBySubgroup))
        {
            sb.AppendLine(Line("  " + subgroup, text));
        }

        if (Sensitivity is { } sensitivity)
        {
            sb.Append(SensitivityText(Recall, sensitivity));
        }

        sb.AppendLine("Kontrol tabakaları (yanlış alarm = SPK listesinde olmayan alan adında alarm):");
        foreach (var s in Strata)
        {
            sb.Append("  ").Append(StratumLabel(s, " / pozitife bağlı (E05, ana orana girmez)")).Append(": ").Append(FormatStratum(s, Strata));
            // Az alarmda ya da az isabette precision ve günlük alarm yazılmaz: 2 alarmdan türeyen bir precision kesin görünürdü.
            // Bu satırda sayı gizlemek için değildir, ham sayılar zaten yazılı. Türkiye alt kümesinde ve "yeterli örnek yok"
            // satırında hiç yazılmaz. Betimleyici grupta (G3) precision da bir orandır, yazılmaz.
            if (s.TurkeyLinkedSubset || s.BuildBelowMinimum || s.DescriptiveOnly)
            {
                sb.AppendLine();
                continue;
            }

            var hideDerived = IsSmallCell(s.FalseAlarms) || IsSmallCell(Recall);
            sb.Append("; örneklem içi precision=").Append(hideDerived ? "-" : Number(s.SamplePrecision))
                .Append("; π=").Append(BaseRate.ToString(CultureInfo.InvariantCulture)).Append(" ile precision=")
                // DECISIONS 2027-01-01 madde 8: sınır her değerin yanında yazar, yalnızca dipnotta değil.
                .Append(hideDerived ? "-" : Number(s.AdjustedPrecision) + " (π varsayım, ölçülmedi; iyimser olabilir)");
            if (!hideDerived && s.ExpectedDailyFalseAlarms is { } daily)
            {
                sb.Append("; beklenen günlük yanlış alarm=").Append(daily.ToString("0.0", CultureInfo.InvariantCulture));
            }

            sb.AppendLine();
        }

        sb.AppendLine(Line("Erken uyarı", EarlyWarning.MedianDays is null
            ? "yakalanan pozitif=" + EarlyWarning.AlarmedPositives + " (10'dan az: süre yazılmaz)"
            : "n=" + EarlyWarning.AlarmedPositives + ", ortanca " + Number(EarlyWarning.MedianDays) + " gün (en az "
              + Number(EarlyWarning.MinDays) + ", en çok " + Number(EarlyWarning.MaxDays) + ")"));
        sb.AppendLine("Notlar:");
        sb.AppendLine("  - Aralıklar: %95 yüzdelik bootstrap, " + BootstrapIterations + " tekrar, küme ve bülten düzeyinde.");
        sb.AppendLine("  - 10'dan az birimde oran verilmez, yalnızca ham sayı. Genel recall ve kontrol satırlarında ham sayı hep yazılır; alt grup kırılımında küçük hücre gizlenir.");
        sb.AppendLine("  - Kontrolde 5'ten az alarm varsa oran yerine tek yönlü %95 kesin (Clopper-Pearson) üst sınır yazılır.");
        sb.AppendLine("  - π (taban oran) ÖLÇÜLMEDİ, varsayımdır. Yöntemde yalnızca adında anahtar kelime geçen yeni siteler için düşünülmüştür; bütün yeni siteler için gerçek oran büyük olasılıkla daha düşüktür, precision iyimser olabilir. Precision 'SPK etiketine göre'dir.");
        sb.AppendLine("  - Etiket 'SPK erişim engeli listesinde' demektir, 'dolandırıcı' demek değildir.");
        sb.AppendLine("  - Erken uyarı: SPK karar tarihi ilk tespit tarihi değildir.");
        if (Mode == EvaluationMode.Historical)
        {
            sb.AppendLine("  - Geriye dönük test temiz değildir: Aşama 0 analizi bu bültenlere baktı.");
        }

        sb.AppendLine("  - Bu bir yatırım tavsiyesi değildir.");
        return sb.ToString();
    }

    /// <summary>
    /// Küçük hücre bastırma (E6): 5'ten küçük sayılar yazılmaz. "1/1" yazılsaydı, tek birimli bir tabakada okuyan o
    /// birimin hangi site olduğunu biliyorsa sonucu adıyla çıkarabilirdi (Kural 4, çıkarım yoluyla). 0 da bastırılır,
    /// çünkü "hiç alarm yok" da tek bir site hakkında bilgi verir.
    /// </summary>
    public static string Cell(int count) => count < SmallCellLimit ? "<" + SmallCellLimit.ToString(CultureInfo.InvariantCulture) : count.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Eşik kümesinin dökümü, küçük hücre kuralıyla (E6). 5'ten küçük sayı "&lt;5" yazılır. Böyle bir sayı varsa öteki sayılar
    /// da yazılmaz ("-"): Toplam n zaten basıldığı için "n − öteki" gizlenen sayıyı geri verirdi (tümleyen kuralı).
    /// </summary>
    public static string CompositionText(IReadOnlyList<(string Source, int Count)> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var anySmall = parts.Any(p => p.Count < SmallCellLimit);
        return string.Join(", ", parts.Select(p => p.Source + "=" + (p.Count < SmallCellLimit ? Cell(p.Count) : anySmall ? "-" : Cell(p.Count))));
    }

    /// <summary>"Yeterli örnek yok" satırının metni (G2 kurulumu 100'den az üye, önceden kayıtlı kural).</summary>
    public const string BelowMinimumText = "yeterli örnek yok";

    /// <summary>G3 satırında oranın yerine yazılan metin.</summary>
    public const string DescriptiveOnlyText = "oran hesaplanmaz, çünkü grup küçük kaldı: haftalık seçimde finans kelimeli yeni ad az bulunuyor ve crt.sh sorgularının bir bölümü hata veriyor (karar 2026-12-25)";

    /// <summary>Tabaka adı: grup / alt grup [/ pozitife bağlı] [/ Türkiye bağlantılı alt küme].</summary>
    public static string StratumLabel(StratumResult s, string linkedText)
    {
        ArgumentNullException.ThrowIfNull(s);
        return s.Group + " / " + s.Subgroup + (s.LinkedToPositive ? linkedText : string.Empty)
               + (s.TurkeyLinkedSubset ? " / Türkiye bağlantılı alt küme" : string.Empty);
    }

    /// <summary>
    /// Bir tabakanın yanlış alarm metni. Dört durum (DECISIONS 2026-11-24 ve 2026-12-25):
    /// <list type="number">
    /// <item>Betimleyici grup (G3): üye ve alarm sayısı; oranın yerine gerekçe.</item>
    /// <item>Kurulum "yeterli örnek yok": Oran, isabet ve aralık yazılmaz; yalnızca birim sayısı (küçük hücre kuralıyla).</item>
    /// <item>Türkiye alt kümesi: Alt küme ya da tümleyeni (tamamı − alt küme) küçük hücreyse hiçbir sonuç sayısı yazılmaz.
    /// Tamamı zaten basılı olduğu için tümleyenin küçük sayısı "tamamı − alt küme" çıkarmasıyla geri bulunurdu. "≥36/40"
    /// biçimindeki kuyruk da yazılmaz: Bu da tümleyenin küçük olduğunu açığa vurur.</item>
    /// <item>Öteki tabakalar: <see cref="FormatControl"/>.</item>
    /// </list>
    /// </summary>
    public static string FormatStratum(StratumResult s, IReadOnlyList<StratumResult> strata)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(strata);
        if (s.DescriptiveOnly)
        {
            var hits = s.FalseAlarms.Total < SmallCellLimit ? Cell(0) : s.FalseAlarms.Hits.ToString(CultureInfo.InvariantCulture);
            return "üye=" + Cell(s.FalseAlarms.Total) + ", alarm=" + hits + "; " + DescriptiveOnlyText;
        }

        if (!s.TurkeyLinkedSubset)
        {
            return s.BuildBelowMinimum
                ? BelowMinimumText + " (kurulumda 100'den az üye): oran verilmez; test birimi=" + Cell(s.FalseAlarms.Total)
                : FormatControl(s.FalseAlarms);
        }

        // Alt kümenin tamamı: aynı anahtarlı, alt küme olmayan satır (MetricsCalculator onu her zaman alt kümeden önce yazar).
        var whole = strata.Single(x => !x.TurkeyLinkedSubset && x.Group == s.Group && x.Subgroup == s.Subgroup && x.LinkedToPositive == s.LinkedToPositive)
            .FalseAlarms;
        var complementTotal = whole.Total - s.FalseAlarms.Total;
        var complement = new RateResult(whole.Hits - s.FalseAlarms.Hits, complementTotal, null, null, null);
        // Birim sayısı da tümleyen kuralına uyar: Tümleyenin birim sayısı küçükse alt kümenin sayısı "-" yazılır.
        var total = s.FalseAlarms.Total < SmallCellLimit ? Cell(s.FalseAlarms.Total)
            : complementTotal < SmallCellLimit ? "-"
            : Cell(s.FalseAlarms.Total);
        if (s.BuildBelowMinimum)
        {
            return BelowMinimumText + ": oran verilmez; test birimi=" + total;
        }

        if (IsSmallCell(s.FalseAlarms) || IsSmallCell(complement))
        {
            return "test birimi=" + total + " (küçük hücre ya da tümleyeni küçük: sayı, oran ve aralık yazılmaz)";
        }

        return Format(s.FalseAlarms);
    }

    /// <summary>
    /// Duyarlılık satırı: Bütün test ve "ayardaki bir pozitifle aynı kümeye düşen test pozitifleri çıkarılmış" recall yan yana.
    /// </summary>
    /// <remarks>
    /// <para><b>Küçük hücre:</b> İki satır birlikte basıldığı için okuyan çıkarma yapabilir: Birim farkı çıkarılan sayıyı,
    /// isabet farkı çıkarılanların isabetini verir. Bu yüzden ikinci satır ancak şunların hiçbiri küçük hücre DEĞİLSE yazılır: iki recall'un kendisi,
    /// çıkarılan sayı (en az 5), kalan test pozitifi (en az 5) ve çıkarılanların isabet hücresi (isabet ve tümleyeni en az 5).
    /// Kalan küçükse çıkarılan sayısı da "-" yazılır: Toplam test pozitifi zaten basılı.</para>
    /// <para><b>Sızıntı ölçütü</b> (DECISIONS 2026-11-30 madde 1, kilitli testten önce koda bağlandı): İki recall'un %95
    /// bootstrap aralıkları örtüşmüyorsa "grup sızıntısı var", örtüşüyorsa "grup sızıntısı bu ölçütle görülmedi" yazılır. Sabit
    /// bir yüzde puanı sınırı yoktur. Ölçüt <see cref="LeakVerdict"/> içindedir ve sonuca göre değiştirilmez.</para>
    /// <para><b>Birincil aralık</b> (DECISIONS 2026-12-25, karar 3): Hüküm yalnızca BÜLTEN düzeyindeki aralıktan gelir. Küme
    /// aralığı recall satırlarında bilgi olarak kalır ama ondan hüküm yazılmaz; yoksa iki hükümden sonuca göre biri seçilebilirdi.</para>
    /// </remarks>
    public static string SensitivityText(RateResult recall, ClusterSensitivity s)
    {
        ArgumentNullException.ThrowIfNull(recall);
        ArgumentNullException.ThrowIfNull(s);
        var remaining = s.RecallWithout.Total;
        // Çıkarılanların hücresi: iki satırın farkı. Hiçbir yerde basılmaz, yalnızca küçük hücre denetimi için.
        var excludedCell = new RateResult(recall.Hits - s.RecallWithout.Hits, s.Excluded, null, null, null);
        // İki recall'un kendi hücresi de küçük olmamalı: Biri gizliyken "Fark" satırı onu ötekinden geri verirdi.
        var showSecond = s.Excluded >= SmallCellLimit && remaining >= SmallCellLimit && !IsSmallCell(excludedCell)
            && !IsSmallCell(recall) && !IsSmallCell(s.RecallWithout);
        var sb = new StringBuilder();
        sb.AppendLine("Duyarlılık (grup sızıntısı, önceden kayıtlı; bölme değişmedi; küme kuralı PositiveClusters, ağ kenarı: "
                      + (s.NetworkEdgesUsed ? "kullanıldı" : "ağ verisi verilmedi, yalnız sertifika ve ad gövdesi") + "):");
        sb.AppendLine(Line("  Recall, bütün test pozitifleri", FormatRecall(recall)));
        sb.AppendLine(Line("  Recall, ayardaki bir pozitifle aynı kümedekiler çıkarılmış", showSecond
            ? Format(s.RecallWithout)
            : "- (küçük hücre: çıkarılan grup, kalan grup ya da isabet hücrelerinden biri küçük; iki satırın farkından gizli sayı bulunurdu)"));
        sb.AppendLine(Line("  Çıkarılan test pozitifi", remaining < SmallCellLimit ? "-" : Cell(s.Excluded)));
        if (showSecond && recall.Rate is { } a && s.RecallWithout.Rate is { } b)
        {
            sb.AppendLine(Line("  Fark (bütün − çıkarılmış)", ((a - b) * 100).ToString("0.##", CultureInfo.InvariantCulture) + " yüzde puanı"));
        }

        // Karar ikinci satır basılabildiğinde yazılır: Gizli bir satırın aralığı hakkında "örtüşüyor/örtüşmüyor" demek de bilgi verirdi.
        // Tek hüküm var ve bülten aralığından gelir (karar 2026-12-25). LeakVerdict küme aralığıyla hiç çağrılmaz.
        sb.AppendLine("  Sızıntı ölçütü (önceden kayıtlı): iki recall'un %95 bülten bootstrap aralıkları örtüşmüyorsa \"grup sızıntısı var\", örtüşüyorsa \"grup sızıntısı bu ölçütle görülmedi\".");
        sb.AppendLine(Line("    Hüküm (birincil, bülten aralığı)", showSecond ? LeakVerdict(recall.BulletinInterval, s.RecallWithout.BulletinInterval) : NotApplied));
        sb.AppendLine("    Yukarıdaki satırlarda yazan küme aralığı yalnızca bilgidir, bu ölçüte girmez.");
        sb.Append("  ").AppendLine(PositiveClusters.SkippedText(s.Skipped));
        return sb.ToString();
    }

    /// <summary>Duyarlılık satırı basılamadığında (küçük hücre) sızıntı ölçütünün metni.</summary>
    public const string NotApplied = "uygulanmadı (ikinci satır küçük hücre)";

    /// <summary>
    /// Grup sızıntısı ölçütü (DECISIONS 2026-11-30 madde 1). Aralıklardan biri yoksa (oran için birim az) ölçüt uygulanamaz.
    /// </summary>
    /// <remarks>
    /// <para>Örtüşme: [a1, a2] ile [b1, b2], a1 ≤ b2 ve b1 ≤ a2 ise örtüşür. Uçların değmesi de örtüşmedir; böylece "sızıntı var"
    /// demek için aralıklar gerçekten ayrık olmalıdır.</para>
    /// <para>Bilinen sınır: İki küme iç içedir (ikincisi birincinin alt kümesi), bağımsız iki örneklem değildir. Aralık örtüşmesi
    /// bu durumda farkı görmekte tutucudur. Ölçüt yine de onaylandığı gibi uygulanır.</para>
    /// </remarks>
    public static string LeakVerdict(Interval? all, Interval? without)
    {
        if (all is null || without is null)
        {
            return "uygulanmadı (aralık yok: birim sayısı az)";
        }

        var overlap = all.Low <= without.High && without.Low <= all.High;
        return overlap ? "grup sızıntısı bu ölçütle görülmedi" : "grup sızıntısı var";
    }

    private static string Line(string key, string value) => key + ": " + value;

    private static string Percent(double value) => (value * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";

    private static string Number(double? value) => value is { } v ? v.ToString("0.####", CultureInfo.InvariantCulture) : "-";

    /// <summary>
    /// Küçük hücre (E6, mentör 5.4/2): İsabet ya da tümleyeni (toplam − isabet) 5'ten küçük. Böyle bir hücrede oran,
    /// aralık ve tümleyen yazılmaz: "&lt;5/40 = %7,5" yazısından isabet geri hesaplanırdı; "11/12" de tek kalan birimi
    /// (alarm vermeyen tek siteyi) ele verirdi.
    /// </summary>
    public static bool IsSmallCell(RateResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return r.Hits < SmallCellLimit || r.Total - r.Hits < SmallCellLimit;
    }

    /// <summary>İsabet sayısı; isabet küçükse "&lt;5", tümleyeni küçükse yalnızca alt sınır (ör. 40 birimde "≥36").</summary>
    private static string HitsCell(RateResult r) =>
        r.Hits < SmallCellLimit ? Cell(r.Hits)
        : r.Total - r.Hits < SmallCellLimit ? "≥" + (r.Total - SmallCellLimit + 1).ToString(CultureInfo.InvariantCulture)
        : Cell(r.Hits);

    /// <summary>
    /// Genel recall satırı (DECISIONS 2027-01-01 karar 4): Ham sayı her zaman; 10 ve daha fazla birimde oran ve aralık da her zaman.
    /// Bu satırda küçük hücre gizlenmez, çünkü pozitifler SPK'nın yayımladığı sitelerdir.
    /// </summary>
    public static string FormatRecall(RateResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var text = Raw(r);
        // Hiç isabet yoksa (ya da hepsi isabetse) bootstrap hep aynı sayıyı çeker ve aralık genişliksiz çıkar: "%0 [%0, %0]".
        // Bu, belirsizlik yokmuş gibi okunur; yanına kesin sınır yazılır.
        return r.Rate is null ? text
            : r.Hits == 0 ? text + ", tek yönlü %95 kesin sınır: " + ExactBound.UpperText(0, r.Total)
            : r.Hits == r.Total ? text + ", tek yönlü %95 kesin sınır: " + ExactBound.LowerText(r.Hits, r.Total)
            : text;
    }

    /// <summary>
    /// Kontrol tabakası satırı (DECISIONS 2027-01-01 karar 4): Ham sayı yazılır. 5'ten az alarmda oran yerine kesin üst sınır:
    /// "2/300, en fazla %2,1". Tek istisna 5'ten az ÜYELİ tabaka: Orada "1/1" tek bir sitenin sonucunu ele verirdi (Kural 4, E6).
    /// </summary>
    public static string FormatControl(RateResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return r.Total < SmallCellLimit ? Format(r)
            : r.Hits < SmallCellLimit ? r.Hits + "/" + r.Total + ", " + ExactBound.UpperText(r.Hits, r.Total) + " (tek yönlü %95 kesin üst sınır)"
            : Raw(r);
    }

    /// <summary>
    /// Alt grup recall satırları, küçük hücre kuralıyla. Genel satır ham sayıyı hep yazdığı için tek bir küçük alt grup "genel −
    /// ötekiler" çıkarmasıyla geri bulunurdu. Bu yüzden bir alt grubun hücresi küçükse HİÇBİR alt grubun isabeti yazılmaz.
    /// </summary>
    public static IReadOnlyList<(Subgroup Subgroup, string Text)> SubgroupTexts(IReadOnlyList<(Subgroup Subgroup, RateResult Recall)> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (!rows.Any(r => IsSmallCell(r.Recall)))
        {
            return [.. rows.Select(r => (r.Subgroup, Format(r.Recall)))];
        }

        // Birim sayısında da aynı kural (CompositionText): Biri 5'ten küçükse ötekiler de yazılmaz, toplam zaten basılı.
        var anySmallTotal = rows.Any(r => r.Recall.Total < SmallCellLimit);
        return [.. rows.Select(r => (r.Subgroup,
            "test birimi=" + (r.Recall.Total < SmallCellLimit ? Cell(r.Recall.Total) : anySmallTotal ? "-" : Cell(r.Recall.Total))
            + " (alt gruplardan birinin hücresi küçük: isabet yazılmaz)"))];
    }

    /// <summary>Ham sayı, varsa oran ve aralıklar.</summary>
    private static string Raw(RateResult r) =>
        r.Hits + "/" + r.Total + (r.Rate is { } rate ? " = " + Percent(rate) + Intervals(r) : " (birim sayısı az: yalnızca ham sayı)");

    private static string Intervals(RateResult r) =>
        (r.ClusterInterval is { } c ? ", küme %95 [" + Percent(c.Low) + ", " + Percent(c.High) + "]" : string.Empty)
        + (r.BulletinInterval is { } b ? ", bülten %95 [" + Percent(b.Low) + ", " + Percent(b.High) + "]" : string.Empty);

    /// <summary>Bir oranın metni. Küçük hücrede yalnızca aralık biçiminde sayı: "&lt;5/40" ya da "≥36/40".</summary>
    public static string Format(RateResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (IsSmallCell(r))
        {
            return HitsCell(r) + "/" + Cell(r.Total) + " (küçük hücre: sayı, oran ve aralık yazılmaz)";
        }

        return Raw(r);
    }
}

/// <summary>Duyarlılık satırının sayıları. Birim kimliği yok.</summary>
/// <param name="Excluded">Ayardaki bir pozitifle aynı kümeye düşen test pozitifi sayısı.</param>
/// <param name="RecallWithout">Bu pozitifler çıkarılınca recall (aynı eşik, aynı tahminler).</param>
/// <param name="NetworkEdgesUsed">Küme kuralında ağ kenarı kullanıldı mı (ağ verisi verildi mi).</param>
/// <param name="Skipped">Ad sayısı kuralı yüzünden kenar kurmayan ortak sertifikalar.</param>
public sealed record ClusterSensitivity(int Excluded, RateResult RecallWithout, bool NetworkEdgesUsed, SkippedCertificates Skipped);

/// <summary>
/// Bütün hat: referans → bölme → eşik (yalnızca ayarda) → test tahminleri → metrikler.
/// </summary>
/// <remarks>
/// Sıra önemlidir ve bilerek tek yerde yazılmıştır: Eşik test verisi görülmeden seçilir, sonra değişmez.
/// Test birimlerinin tahmini, eşik sabitlendikten SONRA yapılır.
/// </remarks>
public static class EvaluationRunner
{
    /// <summary>Geçmiş ve kilitli test. İleriye dönük test için <see cref="RunProspective"/>.</summary>
    /// <param name="now">Kontrol referansının üst sınırı. Boşsa sistem saati. Tekrar edilebilir çalıştırma için verilmeli.</param>
    /// <param name="fixedThreshold">Yalnızca ablasyon: eşik seçilmez, bu değer kullanılır ("TOPLAM'ın eşiği sabit"). Yalnızca
    /// geçmiş veri testinde kabul edilir.</param>
    /// <param name="calibration">Veri kesimindeki veriden hesaplanmış eşik. Kilitli testte ZORUNLU ve yapılandırmadaki dondurulmuş
    /// değerle birebir aynı olmalı. Boşsa eşik verilen birimlerden hesaplanır (dondurmadan önceki geçmiş veri testi).</param>
    /// <param name="withSensitivity">Duyarlılık satırı hesaplansın mı. Yalnızca ablasyon <c>false</c> verir: Ablasyon tablosu bu
    /// satırı basmaz ve ağ verisi almaz; hesaplansaydı ana rapordakinden farklı (ağ kenarsız) ve kullanılmayan bir sayı üretirdi
    /// (DECISIONS 2026-12-25 madde 4b). Kilitli testte her zaman hesaplanır.</param>
    public static EvaluationReport Run(
        EvaluationConfig config, EvaluationMode mode, IReadOnlyList<Subject> subjects, IReadOnlyList<Observation> observations,
        ISignal signal, LockedRunTicket? lockTicket = null, DateTimeOffset? now = null, double? fixedThreshold = null,
        Func<Subject, NetworkProfile>? networkProfileOf = null, bool withSensitivity = true, ThresholdCalibration? calibration = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(observations);
        ArgumentNullException.ThrowIfNull(signal);
        if (mode == EvaluationMode.Prospective)
        {
            throw new InvalidOperationException("İleriye dönük test taahhüt edilmiş listeyle çalışır: RunProspective.");
        }

        if (fixedThreshold is not null && mode != EvaluationMode.Historical)
        {
            throw new InvalidOperationException("Sabit eşik yalnızca geçmiş veri testindeki ablasyon içindir.");
        }

        if (!withSensitivity && mode != EvaluationMode.Historical)
        {
            throw new InvalidOperationException("Duyarlılık satırı yalnızca geçmiş veri testindeki ablasyonda atlanabilir.");
        }

        if (mode == EvaluationMode.Locked && lockTicket is null)
        {
            throw new InvalidOperationException("Kilitli test yalnızca LockedRunGuard biletiyle çalışır.");
        }

        config.ValidateFor(mode);
        if (mode == EvaluationMode.Locked && calibration?.Threshold != config.Frozen!.Threshold)
        {
            // Komut bunu kilitten ÖNCE de denetler; buradaki ikinci denetim, komutu atlayan bir çağrı içindir.
            throw new InvalidOperationException("Kilitli test yalnızca dondurulmuş eşikle çalışır.");
        }

        var at = now ?? DateTimeOffset.UtcNow;

        // 1) Kontrollerin referans zamanı (yalnızca ayar pozitiflerinden çekilen gecikmeyle, "şimdi"yi aşmadan).
        var assignment = ReferenceTimeAssigner.Assign(subjects, config, at);
        var all = assignment.Subjects;

        // 2) Bölme.
        var split = Splitter.Split(all, config);
        var byId = observations.GroupBy(o => o.SubjectId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<Observation>)[.. g], StringComparer.Ordinal);
        IReadOnlyList<Observation> ObservationsOf(Subject s) => byId.GetValueOrDefault(s.Id) ?? [];

        // 3) Eşik: yalnızca ayar bölmesindeki G4 kontrollerinden (ThresholdCalibration; eval-threshold ile aynı kod).
        calibration ??= ThresholdCalibration.Compute(config, subjects, observations, signal, at);
        var threshold = fixedThreshold ?? calibration.Threshold;

        // 4) Test kümesi ve tahminler (eşik artık sabit).
        var testPart = mode == EvaluationMode.Locked ? SplitPart.Locked : SplitPart.Historical;
        var test = all.Where(s => split.PartOf(s.Id) == testPart).ToList();
        var predictions = test.ToDictionary(s => s.Id, s => Predictor.Predict(signal, s, ObservationsOf(s), threshold), StringComparer.Ordinal);

        return Report(config, mode, signal.Name, threshold, calibration.ControlCount, assignment, split, test, observations, predictions, lockTicket, at)
            with
            {
                CalibrationComposition = calibration.Composition,
                Sensitivity = withSensitivity ? SensitivityOf(config, all, split, test, observations, predictions, networkProfileOf) : null,
            };
    }

    /// <summary>
    /// Duyarlılık satırının sayıları (DECISIONS 2026-11-25 madde 2). Eşik ve tahminler DEĞİŞMEZ: Aynı tahminlerle recall,
    /// yalnızca daha küçük bir test pozitifi kümesinde yeniden hesaplanır. Kontroller çıkarılmaz (soru pozitif tarafındadır).
    /// </summary>
    /// <param name="networkProfileOf">Ağ kenarları için her pozitifin karar gününden önceki ağ özeti. Boşsa ağ kenarı yok
    /// (rapor bunu yazar); sertifika ve ad gövdesi kenarları yine kullanılır.</param>
    private static ClusterSensitivity SensitivityOf(
        EvaluationConfig config, IReadOnlyList<Subject> all, SplitResult split, List<Subject> test, IReadOnlyList<Observation> observations,
        Dictionary<string, Prediction> predictions, Func<Subject, NetworkProfile>? networkProfileOf)
    {
        // Bütün pozitifler kümelenir (yalnızca ayar ve test değil): Dışarıda kalan bir pozitif de iki pozitifi zincirle bağlayabilir.
        var positives = all.Where(s => s.IsPositive && s.ReferenceTime is not null).ToList();
        var tuning = positives.Where(s => split.PartOf(s.Id) == SplitPart.Tuning).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var profileOf = networkProfileOf ?? (s => new NetworkProfile(s.Id, NetworkIndex.AsOf(s), null, [], []));
        var (edges, skipped) = PositiveClusters.Edges(positives, observations, profileOf);
        var tied = PositiveClusters.SameClusterAsTuning(positives, edges, tuning);

        var excluded = test.Count(s => s.IsPositive && tied.Contains(s.Id));
        var reduced = test.Where(s => !(s.IsPositive && tied.Contains(s.Id))).ToList();
        var (recallWithout, _, _, _) = MetricsCalculator.Compute(new MetricsInput(
            reduced, predictions, config.BaseRate, config.DailyNewDomains, config.MinCountForRates, config.BootstrapIterations,
            config.Seed + "|sensitivity"));
        return new ClusterSensitivity(excluded, recallWithout, networkProfileOf is not null, skipped);
    }

    /// <summary>
    /// İleriye dönük test (mentör maddesi 1). Alarm kümesi YENİDEN HESAPLANMAZ: Taahhüt dosyasında açılmış kayıtlardan
    /// okunur. Sinyal bugün yeniden çalıştırılsaydı, taahhütten sonra öğrenilen bilgi (ör. sonradan çekilmiş
    /// sertifika) "önceden biliniyordu" sayılabilirdi.
    /// </summary>
    /// <param name="committedSubjectIds">Taahhüt dosyasındaki kayıtların opak kimlikleri (kanıtları doğrulanmış olarak).</param>
    /// <param name="commitmentTime">Taahhüt anı C. Dış zaman damgasıyla (README) ayrıca doğrulanmalıdır.</param>
    /// <remarks>
    /// Test kümesi: Referansı C'den sonra ve "şimdi"den önce olan, ayarda olmayan ve ayardaki hiçbir birimle aynı
    /// bileşende bulunmayan birimler. Pozitif için referans karar tarihidir: C'den sonra karar verilmiş ve C'de listede
    /// olan pozitif "önceden yakalanmış" sayılır.
    /// </remarks>
    public static EvaluationReport RunProspective(
        EvaluationConfig config, IReadOnlyList<Subject> subjects, IReadOnlyList<Observation> observations,
        IReadOnlySet<string> committedSubjectIds, DateTimeOffset commitmentTime, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(observations);
        ArgumentNullException.ThrowIfNull(committedSubjectIds);
        // TSA kökü burada gerekmez: Zaman damgası komut tarafında doğrulanır ve buraya yalnızca doğrulanmış zaman gelir.
        config.Validate();
        var at = now ?? DateTimeOffset.UtcNow;

        var assignment = ReferenceTimeAssigner.Assign(subjects, config, at);
        var split = Splitter.Split(assignment.Subjects, config);
        var test = assignment.Subjects
            .Where(s => split.PartOf(s.Id) != SplitPart.Tuning && !split.TiedToTuning.Contains(s.Id)
                        // Mentör 5.4/1: İlk sertifikası bilinmeyen birim bu teste de girmez; pozitif ve kontrol için aynı
                        // kural. Bülten aralığı dışında olduğu için "dışarıda" kalan pozitif ise tam olarak bu testin
                        // birimidir (karar C'den sonra), o yüzden yalnızca bölme etiketi değil sertifika şartı uygulanır.
                        && s.FirstCertificateAt is not null
                        && s.ReferenceTime is { } r && r > commitmentTime)
            .ToList();
        var predictions = test.ToDictionary(
            s => s.Id,
            s => committedSubjectIds.Contains(s.Id) ? new Prediction(s.Id, 1, commitmentTime) : new Prediction(s.Id, 0, null),
            StringComparer.Ordinal);

        return Report(config, EvaluationMode.Prospective, "taahhüt", double.NaN, 0, assignment, split, test, observations, predictions, null, at);
    }

    private static EvaluationReport Report(
        EvaluationConfig config, EvaluationMode mode, string signalName, double threshold, int calibrationCount,
        ReferenceAssignment assignment, SplitResult split, List<Subject> test, IReadOnlyList<Observation> observations,
        Dictionary<string, Prediction> predictions, LockedRunTicket? lockTicket, DateTimeOffset at)
    {
        var (recall, bySubgroup, strata, early) = MetricsCalculator.Compute(new MetricsInput(
            test, predictions, config.BaseRate, config.DailyNewDomains, config.MinCountForRates, config.BootstrapIterations, config.Seed));

        var used = assignment.Subjects.Where(s => s.ReferenceTime is not null && split.PartOf(s.Id) != SplitPart.Excluded).ToList();
        var counts = Enum.GetValues<SplitPart>().ToDictionary(p => p, split.Count);
        return new EvaluationReport(
            mode, signalName, threshold, config.TargetFalseAlarmRate, calibrationCount, counts, split.MovedForIntegrity,
            assignment.LagPoolSize, assignment.ControlsWithoutCertificate, test.Count(s => s.IsPositive), test.Count(s => !s.IsPositive),
            recall, bySubgroup, strata, early, config.BaseRate, config.BootstrapIterations, lockTicket)
        {
            Dropped =
            [
                ("ilk sertifikası bilinmeyen pozitif", split.PositivesWithoutCertificate),
                ("ilk sertifikası bilinmeyen kontrol", assignment.ControlsWithoutCertificate),
                ("referansı şimdiden sonra olan kontrol", assignment.ControlsBeyondNow),
                ("referansı F'den sonra olan kontrol", split.ControlsAfterFreeze),
            ],
            Warnings = CoverageCheck.Warnings(used, observations, config.CoverageWarningGap),
            EvaluatedAt = at,
            NewSitesNotMeasured = !assignment.Subjects.Any(s => s.NewAtSelection),
            ControlReference = config.ControlReference,
        };
    }
}
