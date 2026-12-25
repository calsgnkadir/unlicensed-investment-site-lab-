using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Fraud.Collectors;
using Fraud.Collectors.Collection;
using Fraud.Collectors.CrtSh;
using Fraud.Collectors.Network;
using Fraud.Domain.Certificates;
using Fraud.Domain.Collection;
using Fraud.Domain.DomainNames;
using Fraud.Domain.OfficialActions;
using Fraud.Infrastructure;
using Fraud.Infrastructure.DomainNames;
using Fraud.Infrastructure.Persistence;
using Fraud.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Fraud.Integration.Tests.Collectors;

/// <summary>
/// collect-shared-san (DECISIONS 2026-12-26). Sertifikalar testte üretilir, HTTP sahtedir; crt.sh'e istek gitmez.
/// </summary>
public sealed class SharedSanTests(PostgresFixture postgres)
{
    private const string Serial = "0a1b2c3d";
    private const string SecretName = "gizli-komsu";
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    // ---- Sayaç (veritabanı yok) ----

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(11)]
    public void Counts_every_dns_name_in_der_and_pem(int names)
    {
        var der = Der(Serial, Names(names));

        Assert.Equal(new SanCount(CertificateSanStatus.Known, names, names), Count(der, Serial));
        Assert.Equal(new SanCount(CertificateSanStatus.Known, names, names), Count(Pem(der), Serial));
    }

    [Fact]
    public void Repeated_names_count_once_and_serial_formatting_does_not_matter()
    {
        var der = Der(Serial, ["a.example", "A.example", "b.example"]);

        Assert.Equal(new SanCount(CertificateSanStatus.Known, 2, 2), Count(der, "00:0A:1B:2C:3D"));
    }

    /// <summary>İki sayı ayrı şeydir: joker ve alt adlar DNS adı sayısını artırır, kayıtlı alan adı sayısını artırmaz.</summary>
    [Theory]
    [InlineData("*.ornek.example ornek.example", 2, 1)]
    [InlineData("a.ornek.example b.ornek.example baska.example", 3, 2)]
    [InlineData("ornek.example alt_cizgi.ornek.example", 2, null)] // normalleştirilemeyen ad: ikinci sayı bilinmiyor
    [InlineData("ornek.example example", 2, null)]                  // yalnızca genel sonek
    public void Registrable_domains_are_counted_separately(string names, int dnsNames, int? registrable) =>
        Assert.Equal(new SanCount(CertificateSanStatus.Known, dnsNames, registrable), Count(Der(Serial, names.Split(' ')), Serial));

    [Fact]
    public void Wrong_serial_garbage_and_missing_names_are_never_a_count()
    {
        var der = Der(Serial, Names(3));

        Assert.Equal(new SanCount(CertificateSanStatus.SerialMismatch), Count(der, "0a1b2c3e"));
        Assert.Equal(new SanCount(CertificateSanStatus.Unreadable), Count(der.AsSpan(0, der.Length / 2), Serial));
        Assert.Equal(new SanCount(CertificateSanStatus.Unreadable), Count("<html>hata</html>"u8, Serial));
        Assert.Equal(new SanCount(CertificateSanStatus.Unreadable), Count([], Serial));
        Assert.Equal(new SanCount(CertificateSanStatus.Unreadable), Count(Der(Serial, []), Serial)); // SAN yok
        // SAN uzantısı var ama içi bozuk ASN.1.
        Assert.Equal(new SanCount(CertificateSanStatus.Unreadable),
            Count(Der(Serial, [], new X509Extension("2.5.29.17", [0x30, 0x7F, 0x82], critical: false)), Serial));
    }

    [Fact]
    public void Request_carries_only_the_numeric_id()
    {
        Assert.Equal("https://crt.sh/?d=1001", CrtShCertificateClient.BuildUri(1001).AbsoluteUri);
        Assert.Throws<ArgumentOutOfRangeException>(() => CrtShCertificateClient.BuildUri(0));
    }

    // ---- Toplayıcı ----

    /// <summary>Yalnızca iki farklı pozitifte ortak veriliş sorulur; ön ve son sertifika için tek istek gider, ikinci çalıştırmada hiç gitmez.</summary>
    [Fact]
    public async Task Queries_only_shared_issuances_once_and_a_rerun_sends_nothing()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var a = await PositiveAsync(db, "poz-a.example", "2026/12");
        var b = await PositiveAsync(db, "poz-b.example", "2026/13");
        var aSub = await DomainAsync(db, "alt.poz-a.example", "poz-a.example");
        var other = await DomainAsync(db, "kontrol.example", "kontrol.example");
        await CertificateAsync(db, 101, Serial, a);          // ön sertifika
        await CertificateAsync(db, 102, Serial, b);          // son sertifika, aynı veriliş
        await CertificateAsync(db, 201, "ff01", a);          // tek pozitif
        await CertificateAsync(db, 202, "ff02", a, aSub);    // aynı sitenin iki adı: yine tek pozitif
        await CertificateAsync(db, 203, "ff03", a, other);   // ikinci site pozitif değil
        var handler = new FakeHttpHandler().Enqueue(() => Bytes(Pem(Der(Serial, [.. Names(10), "*.ad0.example"]))));

        var first = await Collector(db, handler).CollectAsync(await HeldAsync(ct), ct);
        var second = await Collector(db, handler).CollectAsync(await HeldAsync(ct), ct);

        Assert.Equal(new SharedSanSummary(1, 0, 1, 0, 0, 0, false), first);
        Assert.Equal(new SharedSanSummary(1, 1, 0, 0, 0, 0, false), second);
        Assert.Equal("?d=101", Assert.Single(handler.Requests).Query);
        db.ChangeTracker.Clear();
        var stored = Assert.Single(await db.Certificates.Where(c => c.SanStatus != null).ToListAsync(ct));
        Assert.Equal((101L, 11, CertificateSanStatus.Known), (stored.CrtShId, stored.SanNameCount!.Value, stored.SanStatus!.Value));
        Assert.Equal(10, stored.SanRegistrableDomainCount);
        Assert.NotNull(stored.SanCheckedAt);
        Assert.Equal(["poz.example"], stored.Names); // çekilen adlar satıra eklenmedi
        var log = Assert.Single(await db.CollectionLog.ToListAsync(ct));
        Assert.Equal((CollectionSource.CrtSh, CollectionOutcome.Success, 1, 1), (log.Source, log.Outcome, log.ItemCount, log.Attempts));
        Assert.Null(log.DomainId);
    }

    public static TheoryData<string, CertificateSanStatus, CollectionErrorKind, int> Failures => new()
    {
        { "429", CertificateSanStatus.FetchFailed, CollectionErrorKind.RateLimited, 2 },
        { "503", CertificateSanStatus.FetchFailed, CollectionErrorKind.ServerError, 2 },
        { "404", CertificateSanStatus.FetchFailed, CollectionErrorKind.ClientError, 1 },
        { "buyuk", CertificateSanStatus.FetchFailed, CollectionErrorKind.ResponseTooLarge, 1 },
        { "bozuk", CertificateSanStatus.Unreadable, CollectionErrorKind.InvalidResponse, 1 },
        { "seri", CertificateSanStatus.SerialMismatch, CollectionErrorKind.InvalidResponse, 1 },
    };

    /// <summary>Her hata "bilinmiyor" ve collection_log'da Error olur (Empty değil). Sonraki çalıştırma öteki satırı dener ve tamamlar.</summary>
    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Failures_stay_unknown_and_only_the_missing_one_is_retried(
        string response, CertificateSanStatus status, CollectionErrorKind error, int attempts)
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var a = await PositiveAsync(db, "poz-a.example", "2026/12");
        var b = await PositiveAsync(db, "poz-b.example", "2026/13");
        await CertificateAsync(db, 101, Serial, a, b);
        await CertificateAsync(db, 102, Serial, a, b);
        var handler = new FakeHttpHandler();
        for (var i = 0; i < attempts; i++)
        {
            handler.Enqueue(() => response switch
            {
                "buyuk" => Bytes(new byte[CrtShOptions.MaxCertificateBytes + 1]),
                "bozuk" => Bytes("<html>gecici hata</html>"u8.ToArray()),
                "seri" => Bytes(Der("0badcafe", Names(3))),
                _ => new HttpResponseMessage((HttpStatusCode)int.Parse(response, System.Globalization.CultureInfo.InvariantCulture)),
            });
        }

        var summary = await Collector(db, handler).CollectAsync(await HeldAsync(ct), ct);

        Assert.False(summary.IsClean);
        Assert.Equal(attempts, handler.Requests.Count);
        db.ChangeTracker.Clear();
        var failed = await db.Certificates.SingleAsync(c => c.CrtShId == 101, ct);
        Assert.Equal((status, (int?)null), (failed.SanStatus!.Value, failed.SanNameCount));
        var log = Assert.Single(await db.CollectionLog.ToListAsync(ct));
        Assert.Equal((CollectionOutcome.Error, error, attempts), (log.Outcome, log.ErrorKind, log.Attempts));

        handler.Enqueue(() => Bytes(Der(Serial, Names(10))));
        var second = await Collector(db, handler).CollectAsync(await HeldAsync(ct), ct);

        Assert.Equal(new SharedSanSummary(1, 0, 1, 0, 0, 0, false), second);
        Assert.Equal("?d=102", handler.Requests[^1].Query);
        db.ChangeTracker.Clear();
        Assert.Equal(10, (await db.Certificates.SingleAsync(c => c.CrtShId == 102, ct)).SanNameCount);
    }

    [Fact]
    public async Task Lost_lock_stops_before_the_request_and_a_held_lock_exits_75()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var a = await PositiveAsync(db, "poz-a.example", "2026/12");
        var b = await PositiveAsync(db, "poz-b.example", "2026/13");
        await CertificateAsync(db, 101, Serial, a, b);
        var handler = new FakeHttpHandler(); // sırada cevap yok: istek giderse test düşer
        var held = await HeldAsync(ct);
        await held.DisposeAsync();

        Assert.True((await Collector(db, handler).CollectAsync(held, ct)).Stopped);

        var realLock = new NetworkSourceLock(db.Database.GetConnectionString()!);
        await using var otherProcess = await realLock.TryAcquireAsync(CollectionSource.CrtSh, ct);
        using var output = new StringWriter();
        Assert.Equal(75, await Collector(db, handler, realLock).RunCommandAsync("0", output, ct));
        Assert.Equal(64, await Collector(db, handler, realLock).RunCommandAsync("-1", output, ct));
        Assert.Empty(handler.Requests);
        Assert.Empty(await db.CollectionLog.ToListAsync(ct));
    }

    /// <summary>
    /// Kural 4: Gerçek servis kaydıyla (hız sınırı, kilit, EF logları en ayrıntılı düzeyde) ne loga ne konsola ne de
    /// veritabanına sertifikadaki bir ad yazılır. İkinci durum: ad, okunamayan bir hata sayfasının içindedir.
    /// </summary>
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 2)]
    public async Task Names_never_reach_log_console_or_database(bool valid, int exitCode)
    {
        var connectionString = await postgres.CreateEmptyDatabaseAsync();
        var ct = TestContext.Current.CancellationToken;
        await using (var setup = PostgresFixture.CreateContext(connectionString))
        {
            await setup.Database.MigrateAsync(ct);
            var a = await PositiveAsync(setup, "poz-a.example", "2026/12");
            var b = await PositiveAsync(setup, "poz-b.example", "2026/13");
            await CertificateAsync(setup, 101, Serial, a, b);
        }

        var body = valid
            ? Pem(Der(Serial, [SecretName + ".example", "b.example"]))
            : Encoding.UTF8.GetBytes("<html>" + SecretName + ".example</html>");
        var handler = new FakeHttpHandler().Enqueue(() => Bytes(body));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:FraudDb"] = connectionString }).Build();
        using var logs = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(l => l.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
        services.AddFraudInfrastructure(configuration);
        services.AddCollectors(configuration);
        services.AddHttpClient(nameof(ICrtShCertificateClient)).ConfigurePrimaryHttpMessageHandler(() => handler);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        using var output = new StringWriter();

        var exit = await scope.ServiceProvider.GetRequiredService<SharedSanCollector>().RunCommandAsync("0", output, ct);

        Assert.Equal(exitCode, exit);
        Assert.Single(handler.Requests);
        Assert.NotEmpty(logs.Lines); // yakalayıcı gerçekten bağlı
        Assert.Contains("Ortak sertifika: 1", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(".example", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(logs.Lines, l => l.Contains(SecretName, StringComparison.OrdinalIgnoreCase));
        await using var check = PostgresFixture.CreateContext(connectionString);
        var row = await check.Database.SqlQueryRaw<string>("SELECT row_to_json(c)::text AS \"Value\" FROM certificates c").SingleAsync(ct);
        Assert.DoesNotContain(SecretName, row, StringComparison.Ordinal);
    }

    // ---- Yardımcılar ----

    private static readonly PublicSuffixDomainNormalizer Normalizer = new();

    private static SanCount Count(ReadOnlySpan<byte> body, string serial) => SanNameCounter.Count(body, serial, Normalizer);

    private static SharedSanCollector Collector(FraudDbContext db, FakeHttpHandler handler, NetworkSourceLock? sourceLock = null) =>
        new(db, new CrtShCertificateClient(TestClients.Polite(handler, TestClients.FastCrtShOptions(maxRetries: 1).ForCertificateDownload())),
            Normalizer, new CollectionOptions { MeasurementLocation = "test-lab" }, sourceLock ?? NetworkSourceLock.Unlocked, TimeProvider.System);

    private static async Task<INetworkSourceLockHandle> HeldAsync(CancellationToken ct) =>
        (await NetworkSourceLock.Unlocked.TryAcquireAsync(CollectionSource.CrtSh, ct))!;

    private static string[] Names(int count) => [.. Enumerable.Range(0, count).Select(i => "ad" + i + ".example")];

    private static HttpResponseMessage Bytes(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    private static byte[] Pem(byte[] der) => Encoding.ASCII.GetBytes(PemEncoding.WriteString("CERTIFICATE", der));

    private static byte[] Der(string serial, string[] names, X509Extension? extra = null)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=test.example", key, HashAlgorithmName.SHA256);
        if (names.Length > 0)
        {
            var san = new SubjectAlternativeNameBuilder();
            foreach (var name in names)
            {
                san.AddDnsName(name);
            }

            request.CertificateExtensions.Add(san.Build());
        }

        if (extra is not null)
        {
            request.CertificateExtensions.Add(extra);
        }

        using var certificate = request.Create(new X500DistinguishedName("CN=Test CA"), X509SignatureGenerator.CreateForECDsa(key),
            Now.AddDays(-1), Now.AddDays(89), Convert.FromHexString(serial));
        return certificate.RawData;
    }

    private static async Task<long> DomainAsync(FraudDbContext db, string host, string registrable)
    {
        var domain = new DomainName(new NormalizedDomain(host, registrable, null, "example", host), Now);
        db.Domains.Add(domain);
        await db.SaveChangesAsync();
        return domain.Id;
    }

    private static async Task<long> PositiveAsync(FraudDbContext db, string host, string bulletin)
    {
        var id = await DomainAsync(db, host, host);
        db.OfficialActions.Add(new OfficialAction(await db.Domains.SingleAsync(d => d.Id == id), OfficialActionSource.SpkBulletin, bulletin,
            new DateOnly(2026, 6, 20), OfficialActionCategory.Other, new Uri("https://spk.gov.tr/bulten/ornek"), host, Now));
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task CertificateAsync(FraudDbContext db, long crtShId, string serial, params long[] domainIds)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO certificates (crtsh_id, serial_number, issuer_name, names, not_before, not_after, observed_at)
            VALUES ({crtShId}, {serial}, 'C=US, O=Test CA', ARRAY['poz.example'], {Now.AddDays(-1)}, {Now.AddDays(89)}, {Now})
            """);
        foreach (var domainId in domainIds)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO certificate_domains (certificate_id, domain_id, observed_at)
                SELECT id, {domainId}, {Now} FROM certificates WHERE crtsh_id = {crtShId}
                """);
        }
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue(formatter(state, exception) + exception);

        public void Dispose()
        {
        }
    }
}
