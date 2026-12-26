using System.Globalization;
using Fraud.Domain.Network;
using Fraud.Evaluation.Clustering;
using Fraud.Evaluation.Model;
using Fraud.Evaluation.Network;
using Fraud.Evaluation.Running;

namespace Fraud.Evaluation.Tests;

/// <summary>
/// 2026-11-29: "Karardan sonra" ağ bölümü (sinyal değil) ve kilitli/geçmiş test raporundaki grup sızıntısı duyarlılık satırı.
/// Kimlikler uydurmadır, IP'ler belgeleme aralığındandır.
/// </summary>
public sealed class AfterAndSensitivityTests
{
    private static readonly DateTimeOffset Decision = Synthetic.DecisionOf(30);

    private static Subject Positive(string id, DateTimeOffset decision) =>
        new(id, SubjectGroup.Positive, Subgroup.PositiveNew, decision, new BulletinNumber(2026, 30), id, firstCertificateAt: decision.AddDays(-60));

    private static Subject Control(string id, DateTimeOffset reference) =>
        new(id, SubjectGroup.ControlRandom, Subgroup.FrameNeutral, reference, null, id, firstCertificateAt: reference.AddDays(-60));

    private static DnsFact A(string id, DateTimeOffset at, DnsOutcome outcome = DnsOutcome.Success, params string[] ips) =>
        new(id, at, "A", outcome, DnsErrorKind.None, false, ips, []);

    private static NetworkIndex Index(params DnsFact[] dns) => new(new NetworkData([.. dns], [], []));

    // --- "Karardan sonra" bölümü ---

    [Fact]
    public void After_profile_skips_the_decision_day_and_uses_the_last_day_inside_the_common_window()
    {
        var p = Positive("p1", Decision);
        // Karar günü öğlen: hiçbir bölüme girmez. Ertesi gün NXDOMAIN, iki gün sonra adres döner (son gün kazanır).
        var index = Index(
            A("p1", Decision.AddHours(12), DnsOutcome.Success, "192.0.2.1"),
            A("p1", Decision.AddDays(1).AddHours(2), DnsOutcome.NxDomain),
            A("p1", Decision.AddDays(2).AddHours(2), DnsOutcome.Success, "192.0.2.2"));
        var window = index.CommonAfterWindow(Decision.AddDays(30))!;

        var after = index.ProfileAfter(p, window);

        Assert.Equal(DnsState.Resolves, after.Dns);
        Assert.Equal(["192.0.2.2"], after.Ips.Select(ip => ip.Ip));
        // Sinyal bölümü değişmedi: karar gününden önce kayıt yok.
        Assert.Null(index.ProfileOf(p).Dns);
    }

    [Fact]
    public void Decision_day_measurement_alone_gives_no_after_profile()
    {
        var p = Positive("p1", Decision);
        var index = Index(A("p1", Decision.AddHours(20), DnsOutcome.NxDomain));

        var after = index.ProfileAfter(p, index.CommonAfterWindow(Decision.AddDays(30))!);

        Assert.Null(after.Dns);
    }

    [Fact]
    public void Window_is_common_to_all_groups_and_older_measurements_fall_out()
    {
        // Verideki son ölçüm günü pozitife ait. Kontrolün tek ölçümü 10 gün önce: ortak 7 günlük pencerenin dışında kalır.
        var p = Positive("p1", Decision);
        var c = Control("c1", Decision);
        var last = Decision.AddDays(20).AddHours(2);
        var index = Index(A("p1", last, DnsOutcome.NxDomain), A("c1", last.AddDays(-10), DnsOutcome.NxDomain));

        var window = index.CommonAfterWindow(Decision.AddDays(30))!;

        Assert.Equal(DateOnly.FromDateTime(last.UtcDateTime), window.LastDay);
        Assert.Equal(window.LastDay.AddDays(-(NetworkIndex.AfterWindowDays - 1)), window.FirstDay);
        Assert.NotNull(index.ProfileAfter(p, window).Dns);
        Assert.Null(index.ProfileAfter(c, window).Dns);
    }

    [Fact]
    public void Window_never_reads_records_after_the_evaluation_moment_and_is_null_without_data()
    {
        var at = Decision.AddDays(5);
        var index = Index(A("p1", at.AddDays(1), DnsOutcome.NxDomain));

        Assert.Null(index.CommonAfterWindow(at));
        Assert.Null(Index().CommonAfterWindow(at));
    }

    [Fact]
    public void After_rows_keep_the_small_cell_rule_and_the_after_limit_text()
    {
        // 3 pozitif: taban küçük hücre, oran yok. Not satırı "sinyal değil" der, sinyal bölümünün notunu kullanmaz.
        var subjects = Enumerable.Range(0, 3).Select(i => Positive("p" + i.ToString(CultureInfo.InvariantCulture), Decision)).ToList();
        var index = Index([.. subjects.Select(s => A(s.Id, Decision.AddDays(3), DnsOutcome.NxDomain))]);
        var window = index.CommonAfterWindow(Decision.AddDays(30))!;

        var rows = NetworkDescription.Compute(subjects, s => index.ProfileAfter(s, window), new EvaluationConfig(), seedScope: "after|");
        var text = NetworkDescription.ToText(rows, 10, NetworkDescription.Limits.DnsAfter);

        Assert.Equal(3, rows.Single().DnsKnown);
        Assert.Null(rows.Single().NxDomain.Rate);
        Assert.Contains("taban (DNS kaydı bilinen)=<5", text, StringComparison.Ordinal);
        Assert.Contains("sinyal değil", text, StringComparison.Ordinal);
        Assert.DoesNotContain(NetworkDescription.Limits.Dns, text, StringComparison.Ordinal);
    }

    [Fact]
    public void After_ip_rows_say_their_asn_and_port_records_are_not_limited_to_the_window()
    {
        // DECISIONS 2026-12-25 madde 4a: ProfileAfter ASN/port için pencereyle sınırlı olmayan en son kaydı alır; not bunu söylemeli.
        var subjects = Enumerable.Range(0, 3).Select(i => Positive("p" + i.ToString(CultureInfo.InvariantCulture), Decision)).ToList();
        var index = Index([.. subjects.Select(s => A(s.Id, Decision.AddDays(3), DnsOutcome.NxDomain))]);
        var window = index.CommonAfterWindow(Decision.AddDays(30))!;
        var rows = NetworkDescription.Compute(subjects, s => index.ProfileAfter(s, window), new EvaluationConfig(), seedScope: "after|");

        var after = NetworkDescription.ToText(rows, 10, NetworkDescription.Limits.DnsAfter, NetworkDescription.Limits.IpAfter);
        var signal = NetworkDescription.ToText(rows, 10);

        var ipLines = after.Split('\n').Where(l => l.Contains("CDN/bulut", StringComparison.Ordinal) || l.Contains("InternetDB", StringComparison.Ordinal)
            || l.Contains("Ortak ASN", StringComparison.Ordinal) || l.Contains("ASN yoğunlaşması", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(ipLines);
        Assert.All(ipLines, l => Assert.Contains("7 günlük pencereyle sınırlı değil", l, StringComparison.Ordinal));
        Assert.DoesNotContain("pencereyle sınırlı değil", signal, StringComparison.Ordinal);
    }

    // --- Duyarlılık satırı ---

    /// <summary>Yalnızca verilen kimliklere 1 puan veren sinyal. Kontroller 0 alır, eşik 0'ın hemen üstüne düşer.</summary>
    private sealed class FixedSignal(IReadOnlySet<string> alarmed) : ISignal
    {
        public string Name => "sabit";

        public double Score(AsOfView view) => alarmed.Contains(view.SubjectId) ? 1 : 0;
    }

    private static string P(int i) => "p" + i.ToString("D4", CultureInfo.InvariantCulture);

    /// <summary>Ayar pozitifi p0000 ile verilen test pozitifleri aynı sertifikayı (c-ortak), iki tarafın kararından önce taşır.</summary>
    private static (List<Subject> Subjects, List<Observation> Observations) WithSharedCertificate(
        IEnumerable<int> testIndexes, DateTimeOffset knownAt, int? names = 2)
    {
        var (subjects, observations) = Synthetic.Build(tuningPositives: 100, testPositives: 100, controls: 500);
        observations.Add(new Observation(P(0), ObservationKinds.Certificate, knownAt, knownAt, "c-ortak", names));
        observations.AddRange(testIndexes.Select(i => new Observation(P(i), ObservationKinds.Certificate, knownAt, knownAt, "c-ortak", names)));
        return (subjects, observations);
    }

    [Fact]
    public void Test_positives_sharing_a_cluster_with_a_tuning_positive_are_excluded_in_the_second_row_only()
    {
        // p0100–p0109 ayar pozitifi p0000 ile aynı kümede. Bunların yarısı ve geri kalan test pozitiflerinin yarısı alarm verir.
        var tied = Enumerable.Range(100, 10).ToList();
        var (subjects, observations) = WithSharedCertificate(tied, Synthetic.Year.AddDays(-30));
        var alarmed = Enumerable.Range(100, 100).Where(i => i % 2 == 0).Select(P).ToHashSet(StringComparer.Ordinal);

        var report = EvaluationRunner.Run(new EvaluationConfig { BootstrapIterations = 100 }, EvaluationMode.Historical, subjects, observations,
            new FixedSignal(alarmed), now: Synthetic.Now);

        // Ana sonuç değişmedi: bütün test pozitifleri, aynı eşik.
        Assert.Equal(100, report.TestPositives);
        Assert.Equal(50, report.Recall.Hits);
        Assert.NotNull(report.Sensitivity);
        Assert.Equal(10, report.Sensitivity!.Excluded);
        Assert.Equal(90, report.Sensitivity.RecallWithout.Total);
        Assert.Equal(45, report.Sensitivity.RecallWithout.Hits);
        Assert.False(report.Sensitivity.NetworkEdgesUsed);

        var text = report.ToText();
        Assert.Contains("Recall, bütün test pozitifleri: 50/100", text, StringComparison.Ordinal);
        Assert.Contains("Recall, ayardaki bir pozitifle aynı kümedekiler çıkarılmış: 45/90", text, StringComparison.Ordinal);
        Assert.Contains("Çıkarılan test pozitifi: 10", text, StringComparison.Ordinal);
        Assert.DoesNotContain("p0", text, StringComparison.Ordinal);
        // Onaylı ölçüt (DECISIONS 2026-11-30) metne bağlı; eski "fark büyükse" cümlesi yok.
        Assert.Contains("bülten bootstrap aralıkları örtüşmüyorsa \"grup sızıntısı var\", örtüşüyorsa \"grup sızıntısı bu ölçütle görülmedi\"", text, StringComparison.Ordinal);
        Assert.Contains("Hüküm (birincil, bülten aralığı): grup sızıntısı", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Fark büyükse", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0.40, 0.60, 0.50, 0.70, "grup sızıntısı bu ölçütle görülmedi")] // örtüşüyor
    [InlineData(0.40, 0.60, 0.60, 0.80, "grup sızıntısı bu ölçütle görülmedi")] // uçlar değiyor: örtüşme sayılır
    [InlineData(0.40, 0.60, 0.61, 0.80, "grup sızıntısı var")]                  // ayrık
    [InlineData(0.61, 0.80, 0.40, 0.60, "grup sızıntısı var")]                  // ayrık, ters sıra
    public void Leak_criterion_is_interval_overlap(double aLow, double aHigh, double bLow, double bHigh, string expected) =>
        Assert.Equal(expected, EvaluationReport.LeakVerdict(new Metrics.Interval(aLow, aHigh), new Metrics.Interval(bLow, bHigh)));

    [Fact]
    public void Leak_criterion_is_not_applied_without_intervals_or_when_the_second_row_is_hidden()
    {
        Assert.StartsWith("uygulanmadı", EvaluationReport.LeakVerdict(null, new Metrics.Interval(0, 1)), StringComparison.Ordinal);

        // Ayrık aralıklar, ama satırlar basılabilir: "var" yazılır. Aynı sayılar küçük hücrede hiç karar yazdırmaz.
        // 50/100 bütün; 20 çıkarılan (15 isabet), kalan 35/80. Aralıklar elle verildi, yalnızca metin kuralı sınanıyor.
        var none = new SkippedCertificates(0, 0);
        var all = new Metrics.RateResult(50, 100, 0.5, new Metrics.Interval(0.45, 0.55), new Metrics.Interval(0.46, 0.56));
        var without = new Metrics.RateResult(35, 80, 0.4375, new Metrics.Interval(0.38, 0.44), new Metrics.Interval(0.37, 0.45));
        var text = EvaluationReport.SensitivityText(all, new ClusterSensitivity(20, without, false, none));
        Assert.Contains("Hüküm (birincil, bülten aralığı): grup sızıntısı var", text, StringComparison.Ordinal);

        var hidden = EvaluationReport.SensitivityText(all, new ClusterSensitivity(3, without with { Total = 97 }, false, none));
        Assert.Contains("Hüküm (birincil, bülten aralığı): " + EvaluationReport.NotApplied, hidden, StringComparison.Ordinal);
        Assert.DoesNotContain("aralığı): grup sızıntısı", hidden, StringComparison.Ordinal);
    }

    /// <summary>
    /// Recall'lardan birinin kendi hücresi küçükse "Fark" ve hüküm yazılmaz: Fark, gizlenen isabet sayısını geri verirdi.
    /// </summary>
    [Theory]
    [InlineData(12, 100, 20, 3)]  // kalan 3/80 gizli; çıkarılanlar 9/20 küçük değil
    [InlineData(88, 100, 20, 77)] // kalan 77/80: tümleyeni 3, gizli; bütün 88/100 ve çıkarılanlar 11/20 küçük değil
    public void A_small_recall_cell_also_hides_the_difference(int hits, int total, int excluded, int hitsWithout)
    {
        static Metrics.RateResult Rate(int h, int t) => new(h, t, (double)h / t, new Metrics.Interval(0, 0.1), new Metrics.Interval(0, 0.1));
        var text = EvaluationReport.SensitivityText(Rate(hits, total),
            new ClusterSensitivity(excluded, Rate(hitsWithout, total - excluded), false, new SkippedCertificates(0, 0)));

        Assert.DoesNotContain("yüzde puanı", text, StringComparison.Ordinal);
        Assert.Contains("isabet hücrelerinden biri küçük", text, StringComparison.Ordinal);
        Assert.Contains("aralığı): " + EvaluationReport.NotApplied, text, StringComparison.Ordinal);
    }

    /// <summary>
    /// DECISIONS 2026-12-25, karar 3: İki aralık türü ters şey söylediğinde bile tek hüküm vardır ve bültenden gelir. Küme aralığı
    /// yine basılır (bilgi).
    /// </summary>
    [Theory]
    [InlineData(true, "grup sızıntısı bu ölçütle görülmedi")] // küme ayrık, bülten örtüşüyor
    [InlineData(false, "grup sızıntısı var")]                  // küme örtüşüyor, bülten ayrık
    public void Leak_verdict_comes_only_from_the_bulletin_interval(bool clusterDisjoint, string expected)
    {
        var (wide, wideWithout) = (new Metrics.Interval(0.30, 0.70), new Metrics.Interval(0.31, 0.71));
        var (apart, apartWithout) = (new Metrics.Interval(0.48, 0.52), new Metrics.Interval(0.42, 0.45));
        var all = new Metrics.RateResult(50, 100, 0.5, clusterDisjoint ? apart : wide, clusterDisjoint ? wide : apart);
        var without = new Metrics.RateResult(35, 80, 0.4375, clusterDisjoint ? apartWithout : wideWithout, clusterDisjoint ? wideWithout : apartWithout);

        var text = EvaluationReport.SensitivityText(all, new ClusterSensitivity(20, without, false, new SkippedCertificates(0, 0)));

        var verdict = Assert.Single(text.Split('\n'), l => l.Contains(": grup sızıntısı", StringComparison.Ordinal));
        Assert.Equal("    Hüküm (birincil, bülten aralığı): " + expected, verdict.TrimEnd());
        Assert.Contains("küme %95 [", text, StringComparison.Ordinal);
        Assert.Contains("küme aralığı yalnızca bilgidir", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Certificate_with_eleven_names_excludes_nobody_and_is_counted_in_the_report()
    {
        // Aynı veri 2 adla 10 test pozitifini çıkarıyordu (yukarıdaki test); 11 adla kenar yok.
        var (subjects, observations) = WithSharedCertificate(Enumerable.Range(100, 10), Synthetic.Year.AddDays(-30), names: 11);

        var report = EvaluationRunner.Run(new EvaluationConfig { BootstrapIterations = 100 }, EvaluationMode.Historical, subjects, observations,
            new FixedSignal(new HashSet<string>()), now: Synthetic.Now);

        Assert.Equal(0, report.Sensitivity!.Excluded);
        Assert.Equal(new SkippedCertificates(1, 0), report.Sensitivity.Skipped);
        Assert.Contains("10'dan fazla site=<5, site sayısı bilinmiyor=<5", report.ToText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Ablation_rows_carry_no_sensitivity_and_only_ablation_may_skip_it()
    {
        // DECISIONS 2026-12-25 madde 4b: Ablasyon duyarlılık satırını hesaplamaz (basmıyordu ve ağ verisi almıyordu).
        var (subjects, observations) = Synthetic.Build(tuningPositives: 40, testPositives: 40, controls: 200);
        var config = new EvaluationConfig { BootstrapIterations = 100 };

        var rows = Ablation.Run(config, subjects, observations, [new Signals.RandomSignal("a"), new Signals.RandomSignal("b")], Synthetic.Now);

        Assert.All(rows, r => Assert.Null(r.Report.Sensitivity));
        Assert.All(rows.Where(r => r.AtFullThreshold is not null), r => Assert.Null(r.AtFullThreshold!.Sensitivity));
        // Ana geçmiş veri raporu satırı hâlâ hesaplar.
        Assert.NotNull(EvaluationRunner.Run(config, EvaluationMode.Historical, subjects, observations, new Signals.RandomSignal("a"), now: Synthetic.Now)
            .Sensitivity);
        var refused = Assert.Throws<InvalidOperationException>(() => EvaluationRunner.Run(
            config, EvaluationMode.Locked, subjects, observations, new Signals.RandomSignal("a"), now: Synthetic.Now, withSensitivity: false));
        Assert.Contains("Duyarlılık", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Second_row_is_hidden_when_the_excluded_group_is_a_small_cell()
    {
        // Yalnızca 3 test pozitifi bağlı: İki satırın farkı 3 pozitifi açık ederdi.
        var (subjects, observations) = WithSharedCertificate([100, 101, 102], Synthetic.Year.AddDays(-30));
        var alarmed = Enumerable.Range(100, 100).Where(i => i % 2 == 0).Select(P).ToHashSet(StringComparer.Ordinal);

        var text = EvaluationRunner.Run(new EvaluationConfig { BootstrapIterations = 100 }, EvaluationMode.Historical, subjects, observations,
            new FixedSignal(alarmed), now: Synthetic.Now).ToText();

        Assert.Contains("aynı kümedekiler çıkarılmış: - (küçük hücre", text, StringComparison.Ordinal);
        Assert.Contains("Çıkarılan test pozitifi: <5", text, StringComparison.Ordinal);
        Assert.Contains("Hüküm (birincil, bülten aralığı): " + EvaluationReport.NotApplied, text, StringComparison.Ordinal);
        Assert.DoesNotContain("/97", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Cluster_rule_uses_only_what_each_positive_knew_before_its_own_decision()
    {
        // Ortak sertifika ancak test pozitifinin kararından SONRA bilindiyse test pozitifi bağlanmaz.
        var tuning = Positive("t1", Synthetic.DecisionOf(5));
        var early = Positive("x1", Synthetic.DecisionOf(30));
        var late = Positive("x2", Synthetic.DecisionOf(30));
        var known = Synthetic.DecisionOf(4);
        var observations = new List<Observation>
        {
            new("t1", ObservationKinds.Certificate, known, known, "c-ortak", 2),
            new("x1", ObservationKinds.Certificate, known, known, "c-ortak", 2),
            new("x2", ObservationKinds.Certificate, Synthetic.DecisionOf(31), Synthetic.DecisionOf(31), "c-ortak", 2),
        };
        NetworkProfile NoNetwork(Subject s) => new(s.Id, NetworkIndex.AsOf(s), null, [], []);

        var positives = new List<Subject> { tuning, early, late };
        var tied = PositiveClusters.SameClusterAsTuning(
            positives, PositiveClusters.Edges(positives, observations, NoNetwork).Edges, new HashSet<string> { "t1" });

        Assert.Contains("x1", tied);
        Assert.DoesNotContain("x2", tied);
    }

    [Fact]
    public void Prospective_report_has_no_sensitivity_row()
    {
        var (subjects, observations) = Synthetic.Build(20, 20, 100);

        var report = EvaluationRunner.RunProspective(new EvaluationConfig(), subjects, observations,
            new HashSet<string>(), Synthetic.Year, Synthetic.Now);

        Assert.Null(report.Sensitivity);
        Assert.DoesNotContain("Duyarlılık", report.ToText(), StringComparison.Ordinal);
    }
}
