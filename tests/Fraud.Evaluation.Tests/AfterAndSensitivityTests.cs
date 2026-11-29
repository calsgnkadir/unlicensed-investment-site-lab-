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

    // --- Duyarlılık satırı ---

    /// <summary>Yalnızca verilen kimliklere 1 puan veren sinyal. Kontroller 0 alır, eşik 0'ın hemen üstüne düşer.</summary>
    private sealed class FixedSignal(IReadOnlySet<string> alarmed) : ISignal
    {
        public string Name => "sabit";

        public double Score(AsOfView view) => alarmed.Contains(view.SubjectId) ? 1 : 0;
    }

    private static string P(int i) => "p" + i.ToString("D4", CultureInfo.InvariantCulture);

    /// <summary>Ayar pozitifi p0000 ile verilen test pozitifleri aynı sertifikayı (c-ortak), iki tarafın kararından önce taşır.</summary>
    private static (List<Subject> Subjects, List<Observation> Observations) WithSharedCertificate(IEnumerable<int> testIndexes, DateTimeOffset knownAt)
    {
        var (subjects, observations) = Synthetic.Build(tuningPositives: 100, testPositives: 100, controls: 500);
        observations.Add(new Observation(P(0), ObservationKinds.Certificate, knownAt, knownAt, "c-ortak"));
        observations.AddRange(testIndexes.Select(i => new Observation(P(i), ObservationKinds.Certificate, knownAt, knownAt, "c-ortak")));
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
            new("t1", ObservationKinds.Certificate, known, known, "c-ortak"),
            new("x1", ObservationKinds.Certificate, known, known, "c-ortak"),
            new("x2", ObservationKinds.Certificate, Synthetic.DecisionOf(31), Synthetic.DecisionOf(31), "c-ortak"),
        };
        NetworkProfile NoNetwork(Subject s) => new(s.Id, NetworkIndex.AsOf(s), null, [], []);

        var tied = PositiveClusters.SameClusterAsTuning([tuning, early, late], observations, NoNetwork, new HashSet<string> { "t1" });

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
