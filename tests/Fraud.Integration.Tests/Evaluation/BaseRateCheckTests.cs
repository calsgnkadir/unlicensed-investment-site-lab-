using System.Globalization;
using Fraud.Collectors.Evaluation;
using Fraud.Domain.CertificateTransparency;
using Fraud.Domain.Control;
using Fraud.Domain.DomainNames;
using Fraud.Domain.OfficialActions;
using Fraud.Infrastructure.Persistence;
using Fraud.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Fraud.Integration.Tests.Evaluation;

/// <summary>Taban oran yeterlilik denetimi (yöntem 8.2). Bütün veri uydurmadır (.example, .test); ağ yok.</summary>
[Trait("Category", "Integration")]
public sealed class BaseRateCheckTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Cutoff = new(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Mature = Cutoff.AddDays(-BaseRateCheckCommand.MaturityDays);
    private int _next;

    [Fact]
    public void All_three_conditions_are_required()
    {
        var enough = new BaseRateCounts(Mature.AddDays(-30), 100, 50, 100, 20, 10);
        string Text(BaseRateCounts c) => BaseRateCheckCommand.Report(c, Cutoff, 0.001);

        Assert.Contains("Sonuç: YETERLİ", Text(enough), StringComparison.Ordinal);
        Assert.All(new[]
        {
            enough with { StreamStart = Mature.AddDays(-29) },
            enough with { StreamStart = null },
            enough with { KnownFirstCertificate = 99 },
            enough with { SampleDomains = 0, KnownFirstCertificate = 0 },
            enough with { PositivesInMatureWindow = 9 },
        }, c => Assert.Contains("Sonuç: YETERSİZ. baseRate 0.001 kalır", Text(c), StringComparison.Ordinal));
    }

    [Fact]
    public void Small_counts_are_hidden()
    {
        // 0 ile 4 ayırt edilemez (küçük hücre kuralı).
        string Text(int n) => BaseRateCheckCommand.Report(new BaseRateCounts(Cutoff.AddDays(-40), 5000, 0, n, n, n), Cutoff, 0.001);

        Assert.Equal(Text(0), Text(4));
        Assert.Contains("SPK pozitifi: <5", Text(0), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Counts_use_only_rows_seen_before_the_cutoff_and_the_whole_listed_set()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await postgres.CreateMigratedContextAsync();
        var start = Mature.AddDays(-40);

        // Örnek: olgun 2, yeni 3, kesimden sonra 1. Hepsinde akıştaki sertifika "bugün" başlamış görünür (yenileme).
        foreach (var (name, seen) in new[]
        {
            ("eski0.example", start), ("eski1.example", Mature), ("yeni0.example", Mature.AddSeconds(1)),
            ("yeni1.example", Cutoff.AddDays(-1)), ("yeni2.example", Cutoff), ("sonra.example", Cutoff.AddSeconds(1)),
        })
        {
            db.CtNeutralSamples.Add(new CtNeutralSample(name, "test-log", ++_next, seen, seen, seen));
        }

        db.ControlMembers.Add(Member("yeni0.example", Cutoff));
        db.ControlMembers.Add(Member("yeni1.example", Cutoff.AddDays(1))); // kesimden sonra seçildi
        await db.SaveChangesAsync(ct);

        // Pozitiflerin hiçbiri örnekte değil; yine de sayılır, çünkü pay listenin tamamından gelir.
        await PositiveAsync(db, "akistan-once.test", start.AddDays(-1), Cutoff, ct);
        await PositiveAsync(db, "olgun.test", Mature, Cutoff, ct);
        await PositiveAsync(db, "taze.test", Mature.AddDays(5), Cutoff, ct);
        await PositiveAsync(db, "gec-yuklenen.test", Mature, Cutoff.AddDays(1), ct);

        var counts = await BaseRateCheckCommand.CountAsync(db, Cutoff, ct);

        Assert.Equal(new BaseRateCounts(start, 5, 2, 1, 2, 1), counts);
    }

    private static ControlMember Member(string host, DateTimeOffset assignedAt) => new(
        Domain(host), ControlGroup.G4b, SamplingFrame.N, assignedAt, "2026-W50", "tohum", null, "kontrol-g4b", firstCertificateAt: Mature);

    private static DomainName Domain(string host) => new(new NormalizedDomain(host, host, null, "example", host), Cutoff);

    private async Task PositiveAsync(FraudDbContext db, string host, DateTimeOffset firstCertificate, DateTimeOffset observedAt, CancellationToken ct)
    {
        var domain = db.Domains.Add(Domain(host)).Entity;
        db.OfficialActions.Add(new OfficialAction(domain, OfficialActionSource.SpkBulletin, "2026/70", new DateOnly(2026, 12, 1),
            OfficialActionCategory.Other, new Uri("https://spk.gov.tr/bulten/ornek"), host, observedAt));
        await db.SaveChangesAsync(ct);
        // İkinci sertifika yenilemedir: ilk sertifika en küçük not_before olmalı.
        foreach (var notBefore in new[] { firstCertificate.AddDays(60), firstCertificate })
        {
            var id = ++_next;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                WITH c AS (
                    INSERT INTO certificates (crtsh_id, serial_number, issuer_name, names, not_before, not_after, observed_at)
                    VALUES ({id}, {id.ToString("x", CultureInfo.InvariantCulture)}, 'C=US, O=Test CA', ARRAY[{host}], {notBefore}, {notBefore.AddDays(90)}, {observedAt})
                    RETURNING id)
                INSERT INTO certificate_domains (certificate_id, domain_id, observed_at) SELECT id, {domain.Id}, {observedAt} FROM c
                """, ct);
        }
    }
}
