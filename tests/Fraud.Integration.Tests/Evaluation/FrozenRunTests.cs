using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fraud.Collectors.Evaluation;
using Fraud.Domain.Control;
using Fraud.Domain.DomainNames;
using Fraud.Domain.OfficialActions;
using Fraud.Domain.Runs;
using Fraud.Evaluation;
using Fraud.Evaluation.Model;
using Fraud.Evaluation.Running;
using Fraud.Evaluation.Splitting;
using Fraud.Infrastructure.DomainNames;
using Fraud.Infrastructure.Persistence;
using Fraud.Integration.Tests.Infrastructure;
using Fraud.Signals;
using Microsoft.EntityFrameworkCore;

namespace Fraud.Integration.Tests.Evaluation;

/// <summary>
/// Dondurma: eşik yalnızca ayar verisinden çıkar, dondurulan değer tutmazsa kilitli test kilit almadan durur, F'den sonra gelen
/// kontrol üyesi ve satır hiçbir şeyi değiştirmez. Bütün veri uydurmadır (.example, .test).
/// </summary>
[Trait("Category", "Integration")]
public sealed class FrozenRunTests(PostgresFixture postgres) : IDisposable
{
    private static readonly DateTimeOffset Cutoff = new(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Freeze = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Before = Cutoff.AddDays(-10);
    private static readonly DateTimeOffset After = Freeze.AddDays(5);
    private static readonly JsonSerializerOptions EnumNames = new() { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fraud-frozen-it-" + Guid.NewGuid().ToString("N"));
    private int _nextCertificate;

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    internal static FrozenValues Values(EvaluationConfig config, double threshold = 1) => new()
    {
        Threshold = threshold, RulesSha256 = FrozenInputs.RulesSha256(config),
        TuningInputsSha256 = new string('a', 64), OtherInputsSha256 = new string('b', 64),
    };

    /// <summary>Geçerli (ama verisi uydurma) dondurma bloğu olan yapılandırma metni.</summary>
    internal static string FrozenJson(EvaluationConfig config)
    {
        config.DataCutoff ??= config.FreezeDate!.Value.AddDays(-30);
        config.Frozen = Values(config);
        return Json(config);
    }

    private static string Json(EvaluationConfig config)
    {
        var node = JsonSerializer.SerializeToNode(config, EnumNames)!.AsObject();
        // Salt okunur (hesaplanan) özellikler dosyada yoktur.
        foreach (var computed in new[] { "LockFile", "LockedWindow", "ArchiveKnownDelay" })
        {
            node.Remove(computed);
        }

        node["Signal"]!.AsObject().Remove("UsesBrand");
        (node["Frozen"] as JsonObject)?.Remove("IsComplete");
        return node.ToJsonString();
    }

    private static EvaluationConfig Config() => new()
    {
        FreezeDate = Freeze, DataCutoff = Cutoff, BootstrapIterations = 100, TargetFalseAlarmRate = 0.10,
        Signal = new SignalConfig { Name = "sum", Parts = ["numbered", "cert-burst"] },
    };

    private static ISignal Signal(EvaluationConfig config) => SignalCatalog.Create(config.Signal, new SignalResources(null, null));

    // ---- Saf testler (veritabanı yok) ----

    private static (List<Subject> Subjects, List<Observation> Observations) Build()
    {
        var subjects = new List<Subject>();
        var observations = new List<Observation>();
        for (var i = 0; i < 80; i++)
        {
            var number = i < 40 ? 1 + (i % 18) : 20 + (i % 58);
            var decision = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(3)).AddDays(number * 4);
            Add("p" + i, SubjectGroup.Positive, Subgroup.PositiveNew, decision, new BulletinNumber(2026, number), decision.AddDays(-20 - (i % 40)), i);
        }

        for (var i = 0; i < 200; i++)
        {
            // G4b'nin ilk sertifika ayları pozitiflerinkiyle aynı: Eski ay oranı kuralı bir bölümünü teste gönderirdi.
            Add("r" + i, SubjectGroup.ControlRandom, i % 2 == 0 ? Subgroup.None : Subgroup.FrameNeutral, null, null,
                new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(i), i);
        }

        // Referansı kilitli pencereye düşen G4b: kesimde vardır, ama puanı eşiğe girmez.
        for (var i = 0; i < 40; i++)
        {
            Add("w" + i, SubjectGroup.ControlRandom, Subgroup.FrameNeutral, null, null, Freeze.AddDays(-(i % 45)), i);
        }

        return (subjects, observations);

        void Add(string id, SubjectGroup group, Subgroup subgroup, DateTimeOffset? reference, BulletinNumber? bulletin, DateTimeOffset first, int i)
        {
            subjects.Add(new Subject(id, group, subgroup, reference, bulletin, id, firstCertificateAt: first));
            observations.Add(new Observation(id, ObservationKinds.Name, DateTimeOffset.MinValue, DateTimeOffset.MinValue,
                (i % 9 == 0 ? "ornekyatirim" : "ornek") + i + ".example"));
            for (var k = 0; k < (i % 7 == 0 ? 6 : 1); k++)
            {
                observations.Add(new Observation(id, ObservationKinds.Certificate, first.AddDays(k), first, "c-" + id + "-" + k, 1));
            }
        }
    }

    private static Dictionary<string, SplitPart> Parts(EvaluationConfig config, IReadOnlyList<Subject> subjects, DateTimeOffset now)
    {
        var assigned = ReferenceTimeAssigner.Assign(subjects, config, now).Subjects;
        return Splitter.Split(assigned, config).Parts.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
    }

    /// <summary>Hangi birimlerin puanlandığını kaydeder.</summary>
    private sealed class RecordingSignal(ISignal inner) : ISignal
    {
        public HashSet<string> Scored { get; } = new(StringComparer.Ordinal);

        public string Name => inner.Name;

        public double Score(AsOfView view)
        {
            Scored.Add(view.SubjectId);
            return inner.Score(view);
        }
    }

    [Fact]
    public void Threshold_output_ignores_poisoned_test_units_and_never_scores_them()
    {
        var config = Config();
        var (subjects, observations) = Build();
        var clean = Lines(ThresholdCommand.Report(config, subjects, observations, Signal(config)));
        var parts = Parts(config, subjects, Cutoff);
        Assert.Contains(SplitPart.Historical, parts.Values);

        // Zehir: Test pozitifleri yarıya iner, bültenleri, tarihleri, sertifikaları ve adları değişir; ayar dışındaki kontroller her gün
        // patlama ve terim taşır; kilitli pencereye yeni pozitifler eklenir.
        var poisoned = new List<Subject>();
        foreach (var s in subjects)
        {
            if (!s.IsPositive || parts[s.Id] == SplitPart.Tuning)
            {
                poisoned.Add(s);
            }
            else if (int.Parse(s.Id[1..], CultureInfo.InvariantCulture) % 2 == 0)
            {
                poisoned.Add(new Subject(s.Id, s.Group, Subgroup.PositiveNew, s.ReferenceTime!.Value.AddDays(-9), new BulletinNumber(2026, 21), s.Id,
                    firstCertificateAt: new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero)));
            }
        }

        poisoned.AddRange(Enumerable.Range(0, 50).Select(i => new Subject("z" + i, SubjectGroup.Positive, Subgroup.PositiveNew, Freeze.AddDays(3),
            new BulletinNumber(2027, 1), "z" + i, firstCertificateAt: Freeze.AddDays(-2))));
        var poisonObservations = observations.Where(o => parts[o.SubjectId] == SplitPart.Tuning).ToList();
        foreach (var s in poisoned.Where(s => !parts.TryGetValue(s.Id, out var part) || part != SplitPart.Tuning))
        {
            poisonObservations.Add(new Observation(s.Id, ObservationKinds.Name, DateTimeOffset.MinValue, DateTimeOffset.MinValue, "borsayatirim.example"));
            poisonObservations.AddRange(Enumerable.Range(0, 60).Select(k => new Observation(
                s.Id, ObservationKinds.Certificate, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(k), Before, "c-zehir-" + k, 1)));
        }

        var recording = new RecordingSignal(Signal(config));
        var dirty = Lines(ThresholdCommand.Report(config, poisoned, poisonObservations, recording));

        // Son satır test verisinin parmak izidir: değişmek ZORUNDA. Ondan önceki her satır birebir aynı.
        Assert.Contains("otherInputsSha256", clean[^1], StringComparison.Ordinal);
        Assert.NotEqual(clean[^1], dirty[^1]);
        Assert.Equal(clean[..^1], dirty[..^1]);
        Assert.NotEmpty(recording.Scored);
        Assert.All(recording.Scored, id => Assert.Equal(SplitPart.Tuning, parts[id]));
        Assert.DoesNotContain("recall", string.Concat(dirty), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("precision", string.Concat(dirty), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("example", string.Concat(dirty), StringComparison.Ordinal);
    }

    [Fact]
    public void Threshold_command_and_eval_run_compute_the_same_threshold()
    {
        var config = Config();
        var (subjects, observations) = Build();
        var signal = Signal(config);

        var report = EvaluationRunner.Run(config, EvaluationMode.Historical, subjects, observations, signal, now: Cutoff);
        var text = ThresholdCommand.Report(config, subjects, observations, signal);

        Assert.Contains("\"threshold\": " + report.Threshold.ToString("R", CultureInfo.InvariantCulture), text, StringComparison.Ordinal);
        Assert.Equal(report.TuningCalibrationControls, ThresholdCalibration.Compute(config, subjects, observations, signal, Cutoff).ControlCount);
    }

    [Fact]
    public void G4b_never_goes_to_the_historical_test_and_only_window_members_reach_the_locked_test()
    {
        var config = Config();
        var (subjects, _) = Build();
        var groups = subjects.ToDictionary(s => s.Id, StringComparer.Ordinal);

        var atCutoff = Parts(config, subjects, Cutoff);
        Assert.All(atCutoff.Where(p => groups[p.Key].Subgroup == Subgroup.FrameNeutral),
            p => Assert.Contains(p.Value, new[] { SplitPart.Tuning, SplitPart.Excluded }));

        // Pencere sonunda: DECISIONS 2026-11-16, referansı [F, F+120] içinde olan üye kilitli teste girer. Aynı üye eşikte yoktur.
        var later = Parts(config, subjects, Freeze.AddDays(120));
        Assert.DoesNotContain(later, p => groups[p.Key].Subgroup == Subgroup.FrameNeutral && p.Value == SplitPart.Historical);
        var locked = later.Where(p => p.Value == SplitPart.Locked).Select(p => p.Key).ToList();
        Assert.NotEmpty(locked);
        Assert.All(locked, id => Assert.NotEqual(SplitPart.Tuning, atCutoff[id]));
    }

    [Fact]
    public void Digest_ignores_order_and_culture_and_changes_with_every_frozen_fact()
    {
        var (subjects, observations) = Build();
        var digest = FrozenInputs.Sha256(subjects, observations);
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("ar-SA");
            Assert.Equal(digest, FrozenInputs.Sha256(Enumerable.Reverse(subjects), Enumerable.Reverse(observations)));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        var at = observations.FindIndex(o => o.Kind == ObservationKinds.Certificate);
        string With(Observation changed)
        {
            var copy = observations.ToList();
            copy[at] = changed;
            return FrozenInputs.Sha256(subjects, copy);
        }

        Assert.NotEqual(digest, With(observations[at] with { KnownAt = observations[at].KnownAt.AddSeconds(1) }));
        Assert.NotEqual(digest, With(observations[at] with { Value = "c-baska" }));
        Assert.NotEqual(digest, With(observations[at] with { SiteCount = 2 }));
        Assert.NotEqual(digest, With(observations[at] with { SiteCount = null }));
        // "Çok siteli" ile "bilinmiyor" ikisi de kenar kurmaz: aynı özet.
        Assert.Equal(With(observations[at] with { SiteCount = null }), With(observations[at] with { SiteCount = 11 }));
        Assert.NotEqual(digest, FrozenInputs.Sha256(subjects.Skip(1), observations));
        Assert.NotEqual(digest, FrozenInputs.Sha256(subjects, observations.Append(
            new Observation(subjects[0].Id, ObservationKinds.Archive, Before, Before))));
    }

    [Fact]
    public void Config_refuses_changed_rules_and_incomplete_or_unknown_frozen_fields()
    {
        var good = FrozenJson(Config());
        EvaluationConfig.Parse(good).ValidateFor(EvaluationMode.Locked);

        Assert.All(new Action<JsonObject>[]
        {
            n => n["Signal"]!["Name"] = "baseline",
            n => n["Signal"]!["BurstMinCertificates"] = 6,
            n => n["TargetFalseAlarmRate"] = 0.05,
            n => n["Seed"] = "baska",
            n => n["LockedWindowDays"] = 60,
            n => n["FreezeDate"] = "2026-12-22T00:00:00+00:00",
            n => n["DataCutoff"] = "2026-12-19T00:00:00+00:00",
            n => n["DataCutoff"] = "2026-12-22T00:00:00+00:00", // F'den sonra
            n => n["DataCutoff"] = null,
            n => n["Frozen"]!["Threshold"] = null,
            n => n["Frozen"]!["TuningInputsSha256"] = "kisa",
            n => n["Frozen"]!.AsObject().Remove("OtherInputsSha256"),
            n => n["Frozen"]!["Esik"] = 1,
        }, change =>
        {
            var node = JsonNode.Parse(good)!.AsObject();
            change(node);
            Assert.ThrowsAny<Exception>(() => EvaluationConfig.Parse(node.ToJsonString()));
        });

        var none = JsonNode.Parse(good)!.AsObject();
        none["Frozen"] = null;
        var unfrozen = EvaluationConfig.Parse(none.ToJsonString());
        unfrozen.ValidateFor(EvaluationMode.Historical);
        Assert.Throws<InvalidOperationException>(() => unfrozen.ValidateFor(EvaluationMode.Locked));
    }

    // ---- Veritabanıyla ----

    private async Task AddAsync(FraudDbContext db, string host, DateTimeOffset first, DateTimeOffset observedAt, (int Bulletin, DateOnly Date)? decision,
        ControlGroup? group, CancellationToken ct, int certificates = 1)
    {
        var domain = await db.Domains.SingleOrDefaultAsync(d => d.Host == host, ct)
            ?? db.Domains.Add(new DomainName(new NormalizedDomain(host, host, null, "example", host), observedAt)).Entity;
        if (decision is { } d)
        {
            db.OfficialActions.Add(new OfficialAction(domain, OfficialActionSource.SpkBulletin, "2026/" + d.Bulletin, d.Date, OfficialActionCategory.Other,
                new Uri("https://spk.gov.tr/bulten/ornek"), host, observedAt));
        }

        if (group is { } g)
        {
            var framed = g == ControlGroup.G4b;
            db.ControlMembers.Add(new ControlMember(domain, g, framed ? SamplingFrame.N : null, observedAt, framed ? "2026-W50" : null, "tohum", null,
                "kontrol-" + g, firstCertificateAt: framed ? first : null));
        }

        await db.SaveChangesAsync(ct);
        for (var i = 0; i < certificates; i++)
        {
            await AddCertificateAsync(db, domain.Id, host, first.AddDays(i), observedAt, ct);
        }
    }

    private async Task AddCertificateAsync(FraudDbContext db, long domainId, string host, DateTimeOffset notBefore, DateTimeOffset observedAt, CancellationToken ct)
    {
        var id = ++_nextCertificate;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO certificates (crtsh_id, serial_number, issuer_name, names, not_before, not_after, observed_at)
            VALUES ({id}, {id.ToString("x", CultureInfo.InvariantCulture)}, 'C=US, O=Test CA', ARRAY[{host}], {notBefore}, {notBefore.AddDays(90)}, {observedAt})
            """, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO certificate_domains (certificate_id, domain_id, observed_at)
            SELECT id, {domainId}, {observedAt} FROM certificates WHERE crtsh_id = {id}
            """, ct);
    }

    private async Task SeedAsync(FraudDbContext db, CancellationToken ct)
    {
        for (var i = 0; i < 12; i++)
        {
            var date = new DateOnly(2026, 1, 10).AddDays(i);
            await AddAsync(db, $"ayar{i}.example", new DateTimeOffset(date, TimeOnly.MinValue, TimeSpan.Zero).AddDays(-30 - i), Before, (1 + i, date), null, ct);
            var test = new DateOnly(2026, 5, 1).AddDays(i);
            await AddAsync(db, $"gecmis{i}.example", new DateTimeOffset(test, TimeOnly.MinValue, TimeSpan.Zero).AddDays(-20), Before, (30 + i, test), null, ct);
        }

        for (var i = 0; i < 30; i++)
        {
            await AddAsync(db, $"kontrol{i}.test", new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero).AddDays(i), Before, null,
                i % 3 == 0 ? ControlGroup.G4a : ControlGroup.G4b, ct, certificates: i % 5 == 0 ? 6 : 1);
        }

        // Referansı pencereye düşecek G4b üyeleri (gecikme 30–41 gün).
        for (var i = 0; i < 12; i++)
        {
            await AddAsync(db, $"pencere{i}.test", Freeze.AddDays(-15), Before, null, ControlGroup.G4b, ct);
        }
    }

    /// <summary>F'den sonra olan her şey: yeni üyeler, eski birimlere geç gelen eski tarihli sertifikalar, yenilenen sayılar.</summary>
    private async Task AddLateRowsAsync(FraudDbContext db, CancellationToken ct)
    {
        for (var i = 0; i < 15; i++)
        {
            await AddAsync(db, $"yatirimgec{i}.test", new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero), After, null, ControlGroup.G4b, ct, certificates: 6);
            await AddAsync(db, $"yatirimgecpencere{i}.test", Freeze.AddDays(-15), After, null, ControlGroup.G4b, ct, certificates: 6);
        }
    }

    /// <summary>Pencere dolmadan çalıştırma tek hakkı harcardı; bitiş anı pencereye dahildir.</summary>
    [Fact]
    public void Locked_run_is_refused_until_the_window_has_passed()
    {
        var config = new EvaluationConfig { FreezeDate = Freeze };

        Assert.NotNull(EvaluationCommands.LockedWindowOpenProblem(config, Freeze.AddDays(28).AddTicks(1)));
        Assert.NotNull(EvaluationCommands.LockedWindowOpenProblem(config, Freeze.AddDays(120)));
        Assert.Null(EvaluationCommands.LockedWindowOpenProblem(config, Freeze.AddDays(120).AddTicks(1)));
    }

    [Fact]
    public async Task Later_rows_change_neither_the_threshold_output_nor_the_locked_report()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        await SeedAsync(db, ct);
        var config = Config();
        var path = await WriteAsync(Json(config), ct);
        // Kesimden sonra listeye giren pozitif: kilitli testin pozitifi.
        await AddAsync(db, "yeni0.example", Freeze.AddDays(-40), After, (90, new DateOnly(2026, 12, 25)), null, ct);

        var output = await ThresholdAsync(db, path, ct);
        var locked = await LockedReportAsync(db, config, ct);
        Assert.Contains("Locked=", locked, StringComparison.Ordinal);

        await AddLateRowsAsync(db, ct);

        Assert.Equal(output, await ThresholdAsync(db, path, ct));
        Assert.Equal(locked, await LockedReportAsync(db, config, ct));

        // Eski birimlere geç gelen, eski tarihli sertifikalar: gecikme havuzunu ve puanları değiştirebilirdi.
        var old = await db.Domains.Where(d => d.Host.StartsWith("ayar") || d.Host.StartsWith("kontrol")).Select(d => new { d.Id, d.Host }).ToListAsync(ct);
        foreach (var d in old)
        {
            await AddCertificateAsync(db, d.Id, d.Host, new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), After, ct);
        }

        Assert.Equal(output, await ThresholdAsync(db, path, ct));

        // Dondurulmuş bir olgu yerinde değişirse özet değişir.
        await db.Database.ExecuteSqlAsync($"UPDATE certificates SET not_before = not_before - interval '1 day' WHERE crtsh_id = 1", ct);
        Assert.NotEqual(output, await ThresholdAsync(db, path, ct));
    }

    [Fact]
    public async Task Site_count_read_after_the_cutoff_is_not_part_of_the_frozen_data()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        await AddAsync(db, "ayar0.example", Before.AddDays(-300), Before, (3, new DateOnly(2026, 1, 20)), null, ct);
        var loader = new EvaluationDataLoader(db, new PublicSuffixDomainNormalizer(), new byte[32]);
        async Task<string> DigestAsync()
        {
            var data = await loader.LoadAsync(null, TimeSpan.FromDays(7), prospective: false, ct, Cutoff);
            return FrozenInputs.Sha256(data.Subjects, data.Observations);
        }

        var unknown = await DigestAsync();
        await db.Database.ExecuteSqlAsync($"UPDATE certificates SET san_name_count = 3, san_registrable_domain_count = 3, san_status = 'Known', san_checked_at = {After}", ct);
        Assert.Equal(unknown, await DigestAsync());
        await db.Database.ExecuteSqlAsync($"UPDATE certificates SET san_checked_at = {Before}", ct);
        Assert.NotEqual(unknown, await DigestAsync());
    }

    [Fact]
    public async Task Locked_run_stops_before_the_lock_when_a_frozen_value_does_not_match()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        using var git = new GitTestRepo();
        await SeedAsync(db, ct);
        var good = await FreezeAsync(db, Config(), git, ct);
        var frozen = good["Frozen"]!;

        // Her değer tutuyor ama pencere dolmadı: kilit alınmadan reddedilir.
        var (early, earlyText) = await RunAsync("Locked", good, Freeze.AddDays(119));
        Assert.Equal(2, early);
        Assert.Contains("daha dolmadı", earlyText, StringComparison.Ordinal);
        Assert.Contains("frozen.threshold", await RefusalAsync(Changed(f => f["threshold"] = 7.5)), StringComparison.Ordinal);
        Assert.Contains("frozen.tuningInputsSha256", await RefusalAsync(Changed(f => f["tuningInputsSha256"] = new string('0', 64))), StringComparison.Ordinal);
        Assert.Contains("frozen.otherInputsSha256", await RefusalAsync(Changed(f => f["otherInputsSha256"] = new string('0', 64))), StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => RefusalAsync(Changed(f => f["rulesSha256"] = new string('0', 64))));
        var missing = good.DeepClone().AsObject();
        missing["Frozen"] = null;
        await Assert.ThrowsAsync<InvalidOperationException>(() => RefusalAsync(missing));

        // Geçmiş veri testi de aynı dondurulmuş değerlerle çalışır ya da durur.
        var (code, text) = await RunAsync("Historical", good);
        Assert.Equal(0, code);
        Assert.Contains("Eşik: " + frozen["threshold"]!.ToJsonString(), text, StringComparison.Ordinal);
        Assert.Equal(2, (await RunAsync("Historical", Changed(f => f["threshold"] = 7.5))).Code);
        Assert.Empty(Directory.EnumerateFiles(git.Root, "locked-run*", SearchOption.AllDirectories));
        Assert.Equal(0, await db.EvaluationRuns.CountAsync(r => r.Mode == EvaluationRun.Locked, ct));

        JsonObject Changed(Action<JsonNode> change)
        {
            var copy = good.DeepClone().AsObject();
            change(copy["Frozen"]!);
            return copy;
        }

        async Task<string> RefusalAsync(JsonObject node)
        {
            var (exit, message) = await RunAsync("Locked", node);
            Assert.NotEqual(0, exit);
            Assert.Contains("kilit alınmadı", message, StringComparison.Ordinal);
            return message;
        }

        Task<(int Code, string Text)> RunAsync(string mode, JsonObject node, DateTimeOffset? now = null) => CommandAsync(db, git, mode, node, ct, now);
    }

    // ---- Kilitli testin açıkları (DECISIONS 2027-01-01) ----

    /// <summary>Dondurulmuş yapılandırma: eval-threshold'un bastığı dört satır, olduğu gibi yazılabilen JSON'dur.</summary>
    private static async Task<JsonObject> FreezeAsync(FraudDbContext db, EvaluationConfig config, GitTestRepo git, CancellationToken ct)
    {
        git.Commit("eval.json", Json(config));
        using var output = new StringWriter();
        Assert.Equal(0, await ThresholdCommand.RunAsync(db, new PublicSuffixDomainNormalizer(),
            EvaluationCommands.ParseArgs(["--config", Path.Combine(git.Root, "eval.json")]), output, git.Context, ct));
        var good = JsonNode.Parse(Json(config))!.AsObject();
        good["Frozen"] = JsonNode.Parse("{" + string.Concat(Lines(output.ToString())[^4..]) + "}")!;
        return good;
    }

    /// <summary>
    /// Yapılandırmayı commit edip komutu çalıştırır. Kanca yalnızca temiz worktree derlemesini atlatır ve "derlenen commit"i verir;
    /// git, özet, pencere ve kilit denetimleri aynen çalışır.
    /// </summary>
    private static async Task<(int Code, string Text)> CommandAsync(
        FraudDbContext db, GitTestRepo git, string mode, JsonObject node, CancellationToken ct, DateTimeOffset? now = null, Action? afterLock = null,
        TextWriter? writer = null, params string[] extra)
    {
        using var own = new StringWriter();
        var head = git.Commit("eval.json", node.ToJsonString());
        db.ChangeTracker.Clear();
        var code = await EvaluationCommands.EvalRunCoreAsync(db, new PublicSuffixDomainNormalizer(),
            EvaluationCommands.ParseArgs(["--mode", mode, "--config", Path.Combine(git.Root, "eval.json"), "--commit", head, .. extra]),
            writer ?? own, git.Context, Hooks(head, now, afterLock), ct);
        return (code, (writer ?? own).ToString()!);
    }

    private static EvaluationCommands.TestHooks Hooks(string head, DateTimeOffset? now = null, Action? afterLock = null) =>
        new(new HashSet<string>(StringComparer.Ordinal), _ => null, now ?? Freeze.AddDays(121), head, afterLock);

    private static string ReportFile(GitTestRepo git) => Path.Combine(git.Root, ".git", "fraud-lab", "locked-run-report.txt");

    private async Task<(FraudDbContext Db, GitTestRepo Git, JsonObject Config)> LockedSetupAsync(CancellationToken ct)
    {
        var db = await postgres.CreateMigratedContextAsync();
        var git = new GitTestRepo();
        await SeedAsync(db, ct);
        var config = await FreezeAsync(db, Config(), git, ct);
        await AddAsync(db, "yeni0.example", Freeze.AddDays(-40), After, (90, new DateOnly(2026, 12, 25)), null, ct);
        return (db, git, config);
    }

    [Theory]
    [InlineData("2026/20", "2026/78")]
    [InlineData("2026/20", "2026/80")]
    [InlineData("2026/20", "2027/1")]
    [InlineData("2026/78", "2026/77")]
    public void Historical_range_cannot_be_moved_past_2026_77(string from, string to)
    {
        var config = new EvaluationConfig { HistoricalBulletins = new() { From = from, To = to } };

        Assert.Contains("2026/77", Assert.Throws<InvalidOperationException>(config.Validate).Message, StringComparison.Ordinal);
    }

    /// <summary>F ayarla oynanarak da F'den sonraki bir karar geriye dönük testte görünmez.</summary>
    [Fact]
    public void A_decision_after_F_is_never_in_the_historical_part()
    {
        Subject Positive(string id, DateTimeOffset decision) =>
            new(id, SubjectGroup.Positive, Subgroup.PositiveNew, decision, new BulletinNumber(2026, 70), id, firstCertificateAt: decision.AddDays(-5));

        var split = Splitter.Split([Positive("once", Freeze.AddDays(-1)), Positive("sonra", Freeze)], new EvaluationConfig { FreezeDate = Freeze });

        Assert.Equal(SplitPart.Historical, split.PartOf("once"));
        Assert.Equal(SplitPart.Excluded, split.PartOf("sonra"));
    }

    [Fact]
    public async Task Historical_run_and_ablation_need_a_frozen_tracked_config_and_a_clean_repo_and_every_run_is_recorded()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        using var git = new GitTestRepo();
        await SeedAsync(db, ct);
        var good = await FreezeAsync(db, Config(), git, ct);
        var ablation = good.DeepClone().AsObject();
        ablation["Signal"]!["Ablation"] = true;

        foreach (var config in new[] { good, ablation })
        {
            // 1) Dondurma bloğu yok.
            var unfrozen = config.DeepClone().AsObject();
            unfrozen["Frozen"] = null;
            await RefusedAsync(await CommandAsync(db, git, "Historical", unfrozen, ct), "frozen");

            // 2) Yapılandırma commit'ten sonra değişti. 3) İzlenmeyen bir yapılandırma. 4) Depoda başka bir değişiklik.
            var head = git.Commit("eval.json", config.ToJsonString());
            var path = Path.Combine(git.Root, "eval.json");
            await File.AppendAllTextAsync(path, "\n", ct);
            await RefusedAsync(await RawAsync(path, head), "temiz değil");
            git.Commit("eval.json", config.ToJsonString());
            var untracked = Path.Combine(git.Root, "data", "eval.json"); // git'in yok saydığı klasör: ağaç temiz görünür
            Directory.CreateDirectory(Path.GetDirectoryName(untracked)!);
            await File.WriteAllTextAsync(untracked, config.ToJsonString(), ct);
            await RefusedAsync(await RawAsync(untracked, git.Head), "izlenmiyor");
            var stray = Path.Combine(git.Root, "ek.txt");
            await File.WriteAllTextAsync(stray, "x", ct);
            await RefusedAsync(await RawAsync(path, git.Head), "temiz değil");
            File.Delete(stray);
        }

        // Kapıdan geçen her çalıştırma bir satırdır.
        var (code, text) = await CommandAsync(db, git, "Historical", good, ct);
        Assert.Equal(0, code);
        Assert.Contains("geriye dönük test", text, StringComparison.Ordinal);
        Assert.Contains("kör test değildir", text, StringComparison.Ordinal);
        Assert.DoesNotContain(".example", text, StringComparison.Ordinal);
        var goodCommit = git.Head;
        Assert.Equal(0, (await CommandAsync(db, git, "Historical", good, ct)).Code);
        var (ablationCode, table) = await CommandAsync(db, git, "Historical", ablation, ct);
        Assert.Equal(0, ablationCode);
        Assert.Contains("baseline (kıyas, toplama girmez)", table, StringComparison.Ordinal);
        Assert.DoesNotContain("TOPLAM − baseline", table, StringComparison.Ordinal);
        Assert.DoesNotContain(".example", table, StringComparison.Ordinal);

        var runs = await db.EvaluationRuns.AsNoTracking().OrderBy(r => r.Id).ToListAsync(ct);
        Assert.Equal([(goodCommit, false), (goodCommit, false), (git.Head, true)], runs.Select(r => (r.Commit, r.Ablation)));
        Assert.Equal(runs[0].ConfigSha256, runs[1].ConfigSha256);
        Assert.NotEqual(runs[0].ConfigSha256, runs[2].ConfigSha256);
        Assert.All(runs, r => Assert.Equal((EvaluationRun.Historical, (int?)null), (r.Mode, r.Attempt)));

        async Task<(int, string)> RawAsync(string path, string head)
        {
            using var output = new StringWriter();
            var exit = await EvaluationCommands.EvalRunCoreAsync(db, new PublicSuffixDomainNormalizer(),
                EvaluationCommands.ParseArgs(["--mode", "Historical", "--config", path]), output, git.Context, Hooks(head), ct);
            return (exit, output.ToString());
        }

        async Task RefusedAsync((int Code, string Text) result, string reason)
        {
            Assert.NotEqual(0, result.Code);
            Assert.Contains(reason, result.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("recall", result.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, await db.EvaluationRuns.CountAsync(ct));
        }
    }

    /// <summary>DECISIONS 2026-11-25 madde 2: duyarlılık satırı ve ağ kenarı kullanılıp kullanılmadığı raporda yazar.</summary>
    [Fact]
    public async Task Historical_report_says_whether_network_edges_were_used()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        using var git = new GitTestRepo();
        await SeedAsync(db, ct);
        var head = git.Commit("eval.json", (await FreezeAsync(db, Config(), git, ct)).ToJsonString());
        var args = EvaluationCommands.ParseArgs(["--mode", "Historical", "--config", Path.Combine(git.Root, "eval.json")]);

        using var with = new StringWriter();
        Assert.Equal(0, await EvaluationCommands.EvalRunCoreAsync(db, new PublicSuffixDomainNormalizer(), args, with, git.Context, Hooks(head), ct,
            new Fraud.Collectors.RipeStat.RipeStatOptions().CdnAsns, _ => true));
        using var without = new StringWriter();
        Assert.Equal(0, await EvaluationCommands.EvalRunCoreAsync(db, new PublicSuffixDomainNormalizer(), args, without, git.Context, Hooks(head), ct));

        Assert.Contains("ağ kenarı: kullanıldı", with.ToString(), StringComparison.Ordinal);
        Assert.Contains("Recall, ayardaki bir pozitifle aynı kümedekiler çıkarılmış", with.ToString(), StringComparison.Ordinal);
        Assert.Contains("ağ verisi verilmedi", without.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_finished_locked_run_is_refused_in_every_clone_and_points_to_the_stored_report()
    {
        var ct = TestContext.Current.CancellationToken;
        var (db, git, config) = await LockedSetupAsync(ct);
        await using var _ = db;
        using var __ = git;

        var (code, text) = await CommandAsync(db, git, "Locked", config, ct);

        Assert.True(code == 0, text);
        Assert.Contains("Kilitli test denemesi: 1 ", text, StringComparison.Ordinal);
        Assert.Matches("Recall: [01]/1 [(]birim sayısı az: yalnızca ham sayı[)]", text); // 10'dan az site: oran yok
        var stored = await File.ReadAllTextAsync(ReportFile(git), ct);
        Assert.EndsWith(stored, text, StringComparison.Ordinal); // ekrana basılan, saklananın aynısı
        Assert.Equal(stored, (await db.LockedRunReports.AsNoTracking().SingleAsync(ct)).Report);

        // Aynı kopya, --allow-rerun ile bile; sonra aynı veritabanına bağlı yepyeni bir kopya.
        foreach (var clone in new[] { git, new GitTestRepo() })
        {
            await StoredRefusalAsync(await CommandAsync(db, clone, "Locked", config, ct), clone);
            await StoredRefusalAsync(await CommandAsync(db, clone, "Locked", config, ct, extra: ["--allow-rerun", "true", "--reason", "yeniden"]), clone);
            Assert.Equal(stored, await File.ReadAllTextAsync(ReportFile(clone), ct));
            if (clone != git)
            {
                clone.Dispose();
            }
        }

        Assert.Equal(1, await db.EvaluationRuns.CountAsync(ct));
    }

    private static Task StoredRefusalAsync((int Code, string Text) result, GitTestRepo git)
    {
        Assert.Equal(2, result.Code);
        Assert.Contains("locked-run-report.txt", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Recall", result.Text, StringComparison.Ordinal);
        Assert.True(File.Exists(ReportFile(git)));
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Two_simultaneous_starts_have_one_winner()
    {
        var ct = TestContext.Current.CancellationToken;
        var (db, git, config) = await LockedSetupAsync(ct);
        await using var _ = db;
        using var __ = git;
        using var clone = new GitTestRepo();
        await using var otherDb = PostgresFixture.CreateContext(db.Database.GetConnectionString()!);

        // Gerçek bir kopyada data/private da taşınır: kimlik anahtarı farklı olsaydı veri özeti tutmaz, kopya daha kilide varmadan dururdu.
        var key = Path.Combine("data", "private", "evaluation", "subject_id.key");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(clone.Root, key))!);
        File.Copy(Path.Combine(git.Root, key), Path.Combine(clone.Root, key));

        // İkinci kopya tam birincinin hesabı sırasında başlar. Süren deneme "yarıda kalmış" sanılmamalı.
        (int Code, string Text) second = default;
        var (first, _) = await CommandAsync(db, git, "Locked", config, ct,
            afterLock: () => second = Task.Run(() => CommandAsync(otherDb, clone, "Locked", config, ct)).GetAwaiter().GetResult());

        Assert.Equal((0, 75), (first, second.Code));
        Assert.DoesNotContain("Recall", second.Text, StringComparison.Ordinal);
        Assert.Equal(1, await db.EvaluationRuns.CountAsync(ct));

        // Danışma kilidi olmasa da veritabanı aynı numaralı denemeyi ve ikinci raporu kabul etmez.
        var ticket = LockedRunGuard.Acquire(Path.Combine(_dir, "a", "bilet.json"), new string('c', 64), new string('b', 40), Freeze);
        Assert.False(await LockedRunStore.TryAddAttemptAsync(otherDb, ticket, ct));
        Assert.False(await LockedRunStore.TryStoreReportAsync(otherDb, clone.Context, ticket, "ikinci", Freeze, ct));
    }

    [Fact]
    public async Task A_locked_run_entry_at_head_refuses_any_start()
    {
        var ct = TestContext.Current.CancellationToken;
        var (db, git, config) = await LockedSetupAsync(ct);
        await using var _ = db;
        using var __ = git;
        // Yorum satırı kayıt değildir; ağaçtaki değil HEAD'deki dosyaya bakılır.
        git.Commit("docs/LOCKED_RUNS.txt", "# açıklama\n");
        Assert.False(git.Context.HasCommittedLockedRun());
        git.Commit("docs/LOCKED_RUNS.txt", "# açıklama\nlocked-run " + new string('d', 64) + "\n");

        var (code, text) = await CommandAsync(db, git, "Locked", config, ct, extra: ["--allow-rerun", "true", "--reason", "x"]);

        Assert.Equal(2, code);
        Assert.Contains("docs/LOCKED_RUNS.txt", text, StringComparison.Ordinal);
        Assert.Equal(0, await db.EvaluationRuns.CountAsync(ct));
    }

    [Fact]
    public async Task An_interrupted_run_prints_nothing_and_resumes_only_with_the_same_commit_and_config()
    {
        var ct = TestContext.Current.CancellationToken;
        var (db, git, config) = await LockedSetupAsync(ct);
        await using var _ = db;
        using var __ = git;
        using var output = new StringWriter();

        // Kilitten sonra, hesap bitmeden ölüm.
        await Assert.ThrowsAsync<IOException>(() => CommandAsync(db, git, "Locked", config, ct, afterLock: () => throw new IOException("kesildi"), writer: output));
        Assert.DoesNotContain("Yüklendi", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Recall", output.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(ReportFile(git)));
        Assert.Equal(0, await db.LockedRunReports.CountAsync(ct));

        // Yapılandırma (ve commit) değişti: gerekçe olmadan sürdürülemez, deneme yazılmaz.
        var spaced = JsonNode.Parse(config.ToJsonString())!.AsObject();
        spaced["TimestampAuthorityRootFile"] = "baska.pem";
        var (changed, why) = await CommandAsync(db, git, "Locked", spaced, ct);
        Assert.Equal(2, changed);
        Assert.Contains("sürdürülemez", why, StringComparison.Ordinal);
        Assert.Equal(1, await db.EvaluationRuns.CountAsync(ct));

        // Gerekçeyle çalışır ama rapor bunu en üstte söyler ve iki denemeyi sayar.
        var (rerun, text) = await CommandAsync(db, git, "Locked", spaced, ct, extra: ["--allow-rerun", "true", "--reason", "hata düzeltmesi"]);
        Assert.Equal(0, rerun);
        Assert.Contains("YENİDEN ÇALIŞTIRMA", text, StringComparison.Ordinal);
        Assert.Contains("Kilitli test denemesi: 2 ", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_interrupted_run_resumes_with_the_attempt_count_in_the_report()
    {
        var ct = TestContext.Current.CancellationToken;
        var (db, git, config) = await LockedSetupAsync(ct);
        await using var _ = db;
        using var __ = git;
        for (var i = 0; i < 2; i++)
        {
            await Assert.ThrowsAsync<IOException>(() => CommandAsync(db, git, "Locked", config, ct, afterLock: () => throw new IOException("kesildi")));
        }

        var (code, text) = await CommandAsync(db, git, "Locked", config, ct);

        Assert.Equal(0, code);
        Assert.Contains("Kilitli test denemesi: 3 ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("YENİDEN ÇALIŞTIRMA", text, StringComparison.Ordinal);
        Assert.Equal([1, 2, 3], await db.EvaluationRuns.OrderBy(r => r.Id).Select(r => r.Attempt!.Value).ToListAsync(ct));
        Assert.Equal(3, (await db.LockedRunReports.SingleAsync(ct)).Attempts);
    }

    [Fact]
    public async Task A_report_stored_in_the_database_survives_a_crash_before_the_file_or_the_screen()
    {
        var ct = TestContext.Current.CancellationToken;
        var (db, git, config) = await LockedSetupAsync(ct);
        await using var _ = db;
        using var __ = git;
        using var output = new StringWriter();

        // Rapor dosyasının yerinde bir klasör var: veritabanına yazılır, dosyaya yazılamaz.
        Directory.CreateDirectory(ReportFile(git));
        await Assert.ThrowsAnyAsync<Exception>(() => CommandAsync(db, git, "Locked", config, ct, writer: output));
        Assert.DoesNotContain("Recall", output.ToString(), StringComparison.Ordinal);
        Directory.Delete(ReportFile(git));

        // Sonraki çağrı hesap yapmaz: raporu veritabanından dosyaya yazar ve yerini söyler.
        var (code, text) = await CommandAsync(db, git, "Locked", config, ct);
        await StoredRefusalAsync((code, text), git);
        Assert.Contains("Recall", await File.ReadAllTextAsync(ReportFile(git), ct), StringComparison.Ordinal);
        Assert.Equal(1, await db.EvaluationRuns.CountAsync(ct));
    }

    /// <summary>Kilitli çalıştırmanın komuttaki adımları (git ve kilit dışında): kesimdeki veri, bugünkü veri, birim listesi, rapor.</summary>
    private async Task<string> LockedReportAsync(FraudDbContext db, EvaluationConfig source, CancellationToken ct)
    {
        var config = EvaluationConfig.Parse(Json(source));
        var signal = Signal(config);
        var loader = new EvaluationDataLoader(db, new PublicSuffixDomainNormalizer(), new byte[32]);
        var atCutoff = await loader.LoadAsync(null, config.ArchiveKnownDelay, prospective: false, ct, config.DataCutoff);
        var current = await loader.LoadAsync(null, config.ArchiveKnownDelay, prospective: false, ct);
        var calibration = ThresholdCalibration.Compute(config, atCutoff.Subjects, atCutoff.Observations, signal, Cutoff);
        config.Frozen = Values(config, calibration.Threshold);
        var ticket = LockedRunGuard.Acquire(Path.Combine(_dir, Guid.NewGuid().ToString("N"), "bilet.json"), "cfg", new string('b', 40), Freeze);
        var data = EvaluationCommands.LockedData(config, atCutoff, current);
        var report = EvaluationRunner.Run(config, EvaluationMode.Locked, data.Subjects, data.Observations, signal, ticket, Freeze.AddDays(121),
            calibration: calibration);
        Assert.Equal(1, report.TestPositives);
        Assert.Equal(12, report.TestControls);
        return data.Counts + report.ToText();
    }

    private async Task<string> ThresholdAsync(FraudDbContext db, string config, CancellationToken ct)
    {
        using var output = new StringWriter();
        Assert.Equal(0, await ThresholdCommand.RunAsync(db, new PublicSuffixDomainNormalizer(),
            EvaluationCommands.ParseArgs(["--config", config]), output, Repo(), ct));
        return output.ToString();
    }

    private async Task<string> WriteAsync(string json, CancellationToken ct)
    {
        _ = Repo();
        var path = Path.Combine(_dir, "eval.json");
        await File.WriteAllTextAsync(path, json, ct);
        return path;
    }

    private RepoContext Repo()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, RepoContext.MarkerFile), "<Solution />");
        return RepoContext.At(_dir);
    }

    private static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
