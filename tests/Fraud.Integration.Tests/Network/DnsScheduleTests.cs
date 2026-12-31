using System.Net;
using Fraud.Collectors;
using Fraud.Collectors.Collection;
using Fraud.Collectors.Control;
using Fraud.Collectors.Dns;
using Fraud.Collectors.Monitoring;
using Fraud.Collectors.Network;
using Fraud.Domain.Collection;
using Fraud.Domain.Control;
using Fraud.Domain.DomainNames;
using Fraud.Domain.Network;
using Fraud.Domain.OfficialActions;
using Fraud.Infrastructure.Persistence;
using Fraud.Integration.Tests.Infrastructure;
using Fraud.Integration.Tests.Monitoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace Fraud.Integration.Tests.Network;

// DNS günlük takvimi, ağ ön kontrolü ve satır değiştirme kuralı. Worker gerçek DI kaydıyla (AddCollectors) kurulur;
// yalnızca DNS istemcisi, diğer kaynaklar ve saat sahtedir. Ağ yok.
[Trait("Category", "Integration")]
public sealed class DnsScheduleTests(PostgresFixture postgres) : IDisposable
{
    /// <summary>Cumartesi 23:00 Türkiye saati (UTC 20:00).</summary>
    private static readonly DateTimeOffset SaturdayNight = new(2026, 11, 21, 20, 0, 0, TimeSpan.Zero);

    private readonly MetricCapture _capture = new();
    private readonly FakeDns _dns = new();
    private readonly List<ServiceProvider> _hosts = [];

    public void Dispose()
    {
        _hosts.ForEach(h => h.Dispose());
        _capture.Dispose();
    }

    private static readonly DnsQueryResult Answer =
        new(DnsOutcome.Success, DnsErrorKind.None, 0, [new DnsAnswer("A", "192.0.2.1", 300)], null, false, 1, TimeSpan.Zero);

    private static readonly DnsQueryResult ServFail =
        new(DnsOutcome.Error, DnsErrorKind.ServerFailure, 2, [], null, false, 1, TimeSpan.Zero);

    private static readonly DnsQueryResult Refused = ServFail with { ErrorKind = DnsErrorKind.Refused, Rcode = 5 };

    private static readonly DnsQueryResult Timeout =
        new(DnsOutcome.Error, DnsErrorKind.Timeout, null, [], null, false, 2, TimeSpan.Zero);

    private static readonly DnsQueryResult TlsError = Timeout with { ErrorKind = DnsErrorKind.NetworkError };

    private sealed class FakeDns : IDnsQueryClient
    {
        public Func<string, string, DnsTransport, DnsQueryResult> Respond { get; set; } = (_, _, _) => Answer;

        public List<string> Hosts { get; } = [];

        public int Probes { get; private set; }

        public int Asked(string host)
        {
            lock (Hosts)
            {
                return Hosts.Count(h => h == host) / 2; // alan adı başına 2 sorgu (UDP ve DoH)
            }
        }

        public Task<DnsQueryResult> QueryAsync(
            DnsResolver resolver, DnsTransport transport, string name, DnsRecordType type, CancellationToken cancellationToken)
        {
            if (name == DnsPreflight.ProbeName)
            {
                Probes++;
            }
            else
            {
                lock (Hosts)
                {
                    Hosts.Add(name);
                }
            }

            return Task.FromResult(Respond(name, resolver.Name, transport));
        }
    }

    /// <summary>crt.sh yerine: açık bırakılırsa saatlerce süren bir tur gibi davranır.</summary>
    private sealed class SlowCrtSh(Task finish) : ISourceCollector
    {
        public static int Started;

        public CollectionSource Source => CollectionSource.CrtSh;

        public TimeSpan CacheTtl => TimeSpan.FromDays(7);

        public async Task<CollectionLogEntry> CollectAsync(
            FraudDbContext db, CollectionTarget target, string measurementLocation, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Started);
            await finish.WaitAsync(cancellationToken);
            throw new InvalidOperationException("sahte kaynak");
        }
    }

    private sealed class CountingIpSource : IIpSourceCollector
    {
        public List<IPAddress> Ips { get; } = [];

        public CollectionSource Source => CollectionSource.RipeStat;

        public TimeSpan CacheTtl => TimeSpan.FromDays(7);

        public TimeSpan DnsLookback => TimeSpan.FromDays(3);

        public Task<HashSet<IPAddress>> RecentlyAnsweredAsync(FraudDbContext db, DateTimeOffset since, CancellationToken cancellationToken) =>
            Task.FromResult(new HashSet<IPAddress>());

        public Task<IpCollectResult> CollectAsync(FraudDbContext db, IPAddress ip, string location, CancellationToken cancellationToken)
        {
            Ips.Add(ip);
            return Task.FromResult(new IpCollectResult(CollectionOutcome.Empty, CollectionErrorKind.None, 1, false));
        }
    }

    private readonly CountingIpSource _ripe = new();

    private CollectionWorker Worker(string connectionString, TimeProvider time, Task? crtShFinish = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:FraudDb"] = connectionString,
            ["Collection:MeasurementLocation"] = "test-lab",
            ["Dns:Location"] = "test-lab",
            ["Dns:Resolvers:0"] = "cloudflare",
            ["Dns:Transports:0"] = "Udp",
            ["Dns:Transports:1"] = "Doh",
            ["Dns:QueryTypes:0"] = "A",
            ["Worker:Sources:0"] = "Dns",
            ["Worker:Sources:1"] = "RipeStat",
        };
        if (crtShFinish is not null)
        {
            settings["Worker:Sources:2"] = "CrtSh";
        }

        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(time)
            .AddSingleton(_capture.Factory)
            .AddScoped(_ => PostgresFixture.CreateContext(connectionString))
            .AddCollectors(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.Replace(ServiceDescriptor.Singleton<IDnsQueryClient>(_dns));
        services.Replace(ServiceDescriptor.Singleton(new IpTargetFilter(_ => true)));
        services.RemoveAll<IIpSourceCollector>();
        services.AddSingleton<IIpSourceCollector>(_ripe);
        services.RemoveAll<ISourceCollector>();
        services.AddScoped<ISourceCollector, DnsCollector>();
        services.AddScoped<ISourceCollector>(_ => new SlowCrtSh(crtShFinish ?? Task.CompletedTask));
        services.AddSingleton<CollectionWorker>();
        var host = services.BuildServiceProvider();
        _hosts.Add(host);
        return host.GetRequiredService<CollectionWorker>();
    }

    /// <summary>Bir uyanış. Ön kontrolün 5 saniyelik beklemesi sahte saatle geçirilir.</summary>
    private static async Task TickAsync(CollectionWorker worker, FakeTimeProvider time)
    {
        var tick = worker.NetworkTickAsync(TestContext.Current.CancellationToken);
        while (!tick.IsCompleted)
        {
            await Task.WhenAny(tick, Task.Delay(20, TestContext.Current.CancellationToken));
            if (!tick.IsCompleted)
            {
                time.Advance(TimeSpan.FromSeconds(1));
            }
        }

        await tick;
    }

    private static DomainName Domain(string host) => new(new NormalizedDomain(host, host, null, "example", host), SaturdayNight);

    private static async Task<string> SeedAsync(FraudDbContext db, string[] positives, params string[] controls)
    {
        foreach (var host in positives)
        {
            db.OfficialActions.Add(new OfficialAction(
                Domain(host), OfficialActionSource.SpkBulletin, "2026/46", new DateOnly(2026, 8, 14), OfficialActionCategory.Crypto,
                new Uri("https://spk.gov.tr/bulten/2026-46"), host, SaturdayNight));
        }

        foreach (var host in controls)
        {
            db.ControlMembers.Add(new ControlMember(
                Domain(host), ControlGroup.G4a, null, SaturdayNight, null, "kontrol-g4a-x", "AB12C", null));
        }

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();
        return db.Database.GetConnectionString()!;
    }

    private static string ControlOn(DayOfWeek day) => Enumerable.Range(0, 50).Select(i => $"uye-{i}.example")
        .First(h => ControlDnsSchedule.Slot(h) == (day == DayOfWeek.Saturday ? 0 : 1));

    private static Task<List<DateOnly>> DaysAsync(FraudDbContext db) => db.DnsSnapshots.AsNoTracking()
        .Select(s => s.MeasuredOn).Distinct().Order().ToListAsync(TestContext.Current.CancellationToken);

    [Fact]
    public async Task Dns_gets_a_round_on_the_next_day_while_the_previous_crtsh_round_is_still_running()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var connection = await SeedAsync(db, ["ornek-a.example"]);
        var time = new FakeTimeProvider(SaturdayNight);
        var never = new TaskCompletionSource();
        var worker = Worker(connection, time, never.Task);

        await worker.StartAsync(ct);
        async Task AskedAsync(int times)
        {
            for (var i = 0; i < 1000 && _dns.Asked("ornek-a.example") < times; i++)
            {
                await Task.Delay(20, ct);
                time.Advance(TimeSpan.FromMinutes(1));
            }
        }

        await AskedAsync(1);
        time.Advance(TimeSpan.FromHours(8)); // cumartesi 22:53 - pazar 06:50 gibi
        await AskedAsync(2);
        await worker.StopAsync(ct);

        Assert.True(SlowCrtSh.Started > 0);
        Assert.False(never.Task.IsCompleted);
        Assert.Equal([new DateOnly(2026, 11, 21), new DateOnly(2026, 11, 22)], await DaysAsync(db));
    }

    [Fact]
    public async Task Control_members_are_asked_once_on_their_turkish_day_and_positives_once_per_utc_day()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var saturday = ControlOn(DayOfWeek.Saturday);
        var sunday = ControlOn(DayOfWeek.Sunday);
        const string positive = "ornek-a.example";
        var connection = await SeedAsync(db, [positive], saturday, sunday);
        var time = new FakeTimeProvider(SaturdayNight);
        var worker = Worker(connection, time);

        async Task ExpectAsync(DateTimeOffset at, int positiveCount, int saturdayCount, int sundayCount)
        {
            time.SetUtcNow(at);
            await TickAsync(worker, time);
            Assert.Equal((positiveCount, saturdayCount, sundayCount), (_dns.Asked(positive), _dns.Asked(saturday), _dns.Asked(sunday)));
        }

        await ExpectAsync(SaturdayNight, 1, 1, 0);
        await ExpectAsync(SaturdayNight.AddHours(1.5), 1, 1, 1);  // pazar 00:30 TR, UTC hâlâ cumartesi
        await ExpectAsync(SaturdayNight.AddHours(4.25), 2, 1, 1); // pazar 03:15 TR: yeni UTC günü; üye ikinci kez sorulmaz
        await ExpectAsync(SaturdayNight.AddHours(20), 2, 1, 1);
        await ExpectAsync(SaturdayNight.AddHours(25.5), 2, 1, 1); // pazartesi 00:30 TR
        await ExpectAsync(SaturdayNight.AddHours(28.5), 3, 1, 1); // pazartesi 03:30 TR
    }

    [Fact]
    public async Task Sunday_member_is_asked_when_the_machine_first_opens_on_sunday_evening()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var sunday = ControlOn(DayOfWeek.Sunday);
        var connection = await SeedAsync(db, ["ornek-a.example"], sunday);
        var time = new FakeTimeProvider(SaturdayNight.AddHours(24.5)); // pazar 23:30 TR

        await TickAsync(Worker(connection, time), time);

        Assert.Equal((1, 1), (_dns.Asked("ornek-a.example"), _dns.Asked(sunday)));
    }

    [Fact]
    public async Task Domain_without_an_answer_is_tried_three_times_a_day_even_across_restarts()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var connection = await SeedAsync(db, ["ornek-a.example", "ornek-b.example"]);
        _dns.Respond = (name, _, _) => name == "ornek-b.example" ? ServFail : Answer;
        var dayStart = new DateTimeOffset(2026, 11, 24, 0, 1, 0, TimeSpan.Zero);
        var time = new FakeTimeProvider(dayStart);
        var worker = Worker(connection, time);
        var askedAt = new List<DateTimeOffset>();

        for (var t = dayStart; t < dayStart.AddMinutes(1435); t += CollectionWorker.PollInterval)
        {
            if (t == dayStart.AddHours(1) || t == dayStart.AddHours(10))
            {
                worker = Worker(connection, time); // yeniden başlatma sınırı sıfırlamaz
            }

            var before = _dns.Asked("ornek-b.example");
            time.SetUtcNow(t);
            await TickAsync(worker, time);
            if (_dns.Asked("ornek-b.example") > before)
            {
                askedAt.Add(t);
            }
        }

        Assert.Equal(DnsDayPlan.MaxAttemptsPerDay, askedAt.Count);
        Assert.All(askedAt.Zip(askedAt.Skip(1)), p => Assert.True(p.Second - p.First >= DnsDayPlan.RetryDelay));
        Assert.Equal(1, _dns.Asked("ornek-a.example"));

        time.SetUtcNow(dayStart.AddDays(1)); // ertesi gün hak yenilenir
        await TickAsync(worker, time);
        Assert.Equal(4, _dns.Asked("ornek-b.example"));
    }

    [Fact]
    public async Task Failed_preflight_stores_nothing_and_the_round_runs_after_the_network_recovers()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var connection = await SeedAsync(db, ["ornek-a.example"]);
        var time = new FakeTimeProvider(SaturdayNight.AddHours(-10));
        var worker = Worker(connection, time);
        _dns.Respond = (_, _, transport) => transport == DnsTransport.Doh ? TlsError : Answer; // güvenilmeyen sertifika

        await TickAsync(worker, time);
        Assert.Equal(3, _dns.Probes); // 2 yol, sonra yalnızca kapalı yol bir kez daha
        await TickAsync(worker, time); // bekleme dolmadan yeniden denenmez
        Assert.Equal(3, _dns.Probes);

        Assert.Empty(_dns.Hosts);
        Assert.Empty(_ripe.Ips);
        Assert.Equal(0, await db.DnsSnapshots.CountAsync(ct));
        Assert.Equal(0, await db.CollectionLog.CountAsync(ct));
        _capture.Observe();
        Assert.Equal(1, _capture.Last("fraud_dns_round_blocked"));
        Assert.Equal(0, _capture.Last("fraud_dns_preflight_path_up", "resolver=cloudflare", "transport=Doh"));
        Assert.Equal(1, _capture.Last("fraud_dns_preflight_path_up", "resolver=cloudflare", "transport=Udp"));
        Assert.Equal(1, _capture.Sum("fraud_collection_runs", "source=Dns", "outcome=PreflightBlocked"));
        Assert.Null(_capture.Last("fraud_collection_last_success_timestamp_seconds", "source=Dns"));

        _dns.Respond = (_, _, _) => Answer;
        time.Advance(CollectionWorker.RetryDelay);
        await TickAsync(worker, time);

        Assert.Equal(1, _dns.Asked("ornek-a.example"));
        Assert.Equal(2, await db.DnsSnapshots.CountAsync(ct));
        Assert.Single(_ripe.Ips); // DNS'ten sonra, taze IP ile
        _capture.Observe();
        Assert.Equal(0, _capture.Last("fraud_dns_round_blocked"));
    }

    [Fact]
    public async Task One_lost_preflight_packet_does_not_block_the_round()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var connection = await SeedAsync(db, ["ornek-a.example"]);
        var time = new FakeTimeProvider(SaturdayNight);
        var lost = false;
        _dns.Respond = (_, _, _) =>
        {
            var result = lost ? Answer : Timeout;
            lost = true;
            return result;
        };

        await TickAsync(Worker(connection, time), time);

        Assert.Equal(1, _dns.Asked("ornek-a.example"));
    }

    [Fact]
    public async Task Round_stops_and_drops_the_current_domain_when_the_network_changes_midway()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var connection = await SeedAsync(db, ["ornek-a.example", "ornek-b.example", "ornek-c.example"]);
        var time = new FakeTimeProvider(SaturdayNight.AddHours(-10));
        var worker = Worker(connection, time);
        // İlk alan adından sonra UDP kapanır; DoH çalışmaya devam eder.
        _dns.Respond = (_, _, transport) => transport == DnsTransport.Udp && _dns.Hosts.Count > 2 ? Timeout : Answer;

        await TickAsync(worker, time);

        Assert.Equal(4, _dns.Hosts.Count); // üçüncü alan adı hiç sorulmadı
        Assert.Equal(2, await db.DnsSnapshots.CountAsync(ct)); // yalnızca ilk alan adının satırları
        Assert.All(await db.DnsSnapshots.AsNoTracking().ToListAsync(ct), s => Assert.Equal(DnsOutcome.Success, s.Outcome));
        Assert.Equal(1, await db.CollectionLog.CountAsync(l => l.ErrorKind == CollectionErrorKind.Cancelled, ct));
        Assert.Empty(_ripe.Ips);
        _capture.Observe();
        Assert.Equal(1, _capture.Last("fraud_dns_round_blocked"));

        _dns.Respond = (_, _, _) => Answer;
        time.Advance(CollectionWorker.RetryDelay);
        await TickAsync(worker, time);
        Assert.Equal(6, await db.DnsSnapshots.CountAsync(ct)); // kalan iki alan adı aynı gün tamamlandı
    }

    [Fact]
    public async Task Timeouts_that_belong_to_the_domain_are_stored_when_the_network_is_fine()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var connection = await SeedAsync(db, ["ornek-a.example", "ornek-b.example"]);
        var time = new FakeTimeProvider(SaturdayNight.AddHours(-10));
        _dns.Respond = (name, _, _) => name == "ornek-a.example" ? Timeout : Answer;

        await TickAsync(Worker(connection, time), time);

        Assert.Equal(2, await db.DnsSnapshots.CountAsync(s => s.ErrorKind == DnsErrorKind.Timeout, ct));
        Assert.Equal(1, _dns.Asked("ornek-b.example"));
    }

    [Fact]
    public async Task Round_that_slept_for_half_a_day_ends_so_that_targets_are_chosen_again()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var saturday = ControlOn(DayOfWeek.Saturday);
        var connection = await SeedAsync(db, ["ornek-a.example"], saturday);
        var time = new FakeTimeProvider(SaturdayNight);
        _dns.Respond = (name, _, _) =>
        {
            if (name == "ornek-a.example" && _dns.Hosts.Count == 1)
            {
                time.Advance(TimeSpan.FromHours(40)); // makine uyudu, pazartesi açıldı
            }

            return Answer;
        };

        await TickAsync(Worker(connection, time), time);

        Assert.Equal(0, _dns.Asked(saturday)); // cumartesi üyesi pazartesi sorulmaz
    }

    [Fact]
    public async Task Restart_restores_error_share_and_last_success_from_the_database()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var connection = await SeedAsync(db, ["ornek-a.example", "ornek-b.example"]);
        var time = new FakeTimeProvider(SaturdayNight.AddHours(-10));
        _dns.Respond = (name, _, transport) => (name, transport) switch
        {
            ("ornek-a.example", DnsTransport.Udp) => Timeout,
            ("ornek-b.example", _) => ServFail,
            _ => Answer,
        };
        await TickAsync(Worker(connection, time), time);
        var finished = await db.CollectionLog.Where(l => l.Source == CollectionSource.Dns && l.Outcome == CollectionOutcome.Success).MaxAsync(l => l.FinishedAt, ct);

        using var fresh = new MetricCapture();
        using var collection = new CollectionMetrics(fresh.Factory, time);
        using var dns = new DnsMetrics(fresh.Factory);
        var dispatcher = new CollectionDispatcher(null!, null!, NetworkSourceLock.Unlocked,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CollectionDispatcher>.Instance, collection, dns,
            new DnsCompareReportBuilder(db), new DnsOptions { Location = "test-lab" }, preflight: null, db);
        await dispatcher.RestoreMetricsAsync([CollectionSource.Dns], ct);

        fresh.Observe();
        Assert.Equal(1, fresh.Last("fraud_dns_last_run_queries", "transport=Udp", "result=error"));
        Assert.Equal(1, fresh.Last("fraud_dns_last_run_queries", "transport=Udp", "result=servfail"));
        Assert.Equal(1, fresh.Last("fraud_dns_last_run_queries", "transport=Doh", "result=answer"));
        Assert.Equal(finished.ToUnixTimeMilliseconds() / 1000.0, fresh.Last("fraud_collection_last_success_timestamp_seconds", "source=Dns"));
        Assert.Null(fresh.Last("fraud_dns_round_blocked")); // bilinmiyor; 0 yazılmaz
    }

    public static TheoryData<string, string, string> Replacements => new()
    {
        { "ServFail", "Timeout", "ServerFailure" },  // cevap yok, çözücünün cevabını silemez
        { "ServFail", "Answer", "None" },
        { "ServFail", "Refused", "ServerFailure" },  // iki hata cevabı: günün ilki kalır
        { "Timeout", "ServFail", "ServerFailure" },
        { "Timeout", "TlsError", "Timeout" },
        { "Timeout", "Answer", "None" },
        { "Answer", "ServFail", "None" },
    };

    [Theory]
    [MemberData(nameof(Replacements))]
    public async Task Second_measurement_on_the_same_day_only_replaces_a_less_informative_row(string first, string second, string expected)
    {
        static DnsQueryResult Result(string name) => name switch
        {
            "ServFail" => ServFail,
            "Refused" => Refused,
            "Timeout" => Timeout,
            "TlsError" => TlsError,
            _ => Answer,
        };
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        await SeedAsync(db, ["ornek-a.example"]);
        var target = new CollectionTarget(await db.Domains.Select(d => d.Id).SingleAsync(ct), "ornek-a.example");
        var time = new FakeTimeProvider(SaturdayNight.AddHours(-10));
        var options = new DnsOptions { Location = "test-lab" };
        options.Resolvers.Add("cloudflare");
        options.Transports.Add(DnsTransport.Udp);
        options.QueryTypes.Add(DnsRecordType.A);
        var collector = new DnsCollector(_dns, options, time);

        foreach (var name in new[] { first, second })
        {
            _dns.Respond = (_, _, _) => Result(name);
            await collector.CollectAsync(db, target, "test-lab", ct);
            time.Advance(TimeSpan.FromHours(2));
        }

        var row = await db.DnsSnapshots.AsNoTracking().SingleAsync(ct);
        Assert.Equal(expected, row.ErrorKind.ToString());
    }
}
