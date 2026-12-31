using Fraud.Collectors.Collection;
using Fraud.Collectors.Control;
using Fraud.Collectors.Network;
using Fraud.Domain.Collection;
using Fraud.Domain.Network;
using Fraud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fraud.Collectors.Dns;

/// <summary>
/// "Bugün DNS'te kim sorulmalı?" sorusunun tek cevabı. Hem worker (tur gerekli mi?) hem <see cref="CollectionRunner"/>
/// (kim atlanır?) bunu kullanır; iki yerde iki ayrı kural olmasın.
/// </summary>
/// <remarks>
/// <para>İki ayrı gün tanımı vardır:</para>
/// <list type="bullet">
/// <item><b>Pozitifler: UTC günü.</b> <c>dns_snapshots.measured_on</c> UTC günüdür ve bir soru günde tek satırdır. Türkiye günü
/// kullanılsaydı 00:00-03:00 arasındaki ölçüm, bir önceki günün satırıyla çakışır ve hiç yazılmazdı.</item>
/// <item><b>Kontrol üyeleri: Türkiye günü (UTC+3).</b> Haftalık gün kuralı böyle yazıldı (<see cref="ControlDnsSchedule"/>).
/// Üye, günü başlayınca (00:00 TR) sorulabilir ve o Türkiye günü içinde cevap aldıysa bir daha sorulmaz. Pazar 01:00'de
/// (UTC'de hâlâ cumartesi) sorulan üye, 03:00'te UTC günü değişince yeniden sorulmaz.</item>
/// </list>
/// <para>
/// Eskiden "son 20 saatte ölçüldüyse atla" kuralı vardı; geç biten bir tur ertesi günü atlatabiliyordu (2026-12-27).
/// Ölçüt <c>started_at</c>'tir: Gece yarısından önce başlayan alan adının sorgularının çoğu eski güne aittir.
/// </para>
/// <para>
/// Hiç cevap alamayan alan adı aynı gün en çok <see cref="MaxAttemptsPerDay"/> kez, aralarında en az
/// <see cref="RetryDelay"/> ile denenir. Sayım collection_log'dan yapılır; süreç yeniden başlasa da sınır korunur.
/// Yarıda kesilen (Cancelled) deneme sayılmaz: O alan adı hakkında bir sonuç vermedi.
/// </para>
/// </remarks>
/// <param name="Positives">Resmi listedeki bütün alan adları.</param>
/// <param name="Controls">Bugün (Türkiye günü) sırası gelen kontrol üyeleri.</param>
/// <param name="Skipped">Şu an sorulmayacaklar: bugün cevap aldı, hakkı bitti ya da yeniden deneme zamanı gelmedi.</param>
public sealed record DnsDayPlan(
    List<CollectionTarget> Positives, List<CollectionTarget> Controls, HashSet<long> Skipped)
{
    public const int MaxAttemptsPerDay = 3;

    public static readonly TimeSpan RetryDelay = TimeSpan.FromHours(2);

    private static readonly TimeSpan TurkeyOffset = TimeSpan.FromHours(3);

    /// <summary>Şu an sorulacak en az bir alan adı var mı?</summary>
    public bool HasWork => Positives.Concat(Controls).Any(t => !Skipped.Contains(t.DomainId));

    /// <summary>Yalnızca veritabanını okur; sorgu atmaz.</summary>
    public static async Task<DnsDayPlan> LoadAsync(
        FraudDbContext db, DateTimeOffset now, IReadOnlyList<DayOfWeek> controlDays, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        var positives = await NetworkTargetQuery.DomainsAsync(db, DomainSet.OfficialActions, cancellationToken).ConfigureAwait(false);
        var positiveIds = positives.Select(p => p.DomainId).ToHashSet();
        var turkeyNow = now.ToOffset(TurkeyOffset);
        var turkeyToday = DateOnly.FromDateTime(turkeyNow.DateTime);
        var controls = (await NetworkTargetQuery.DomainsAsync(db, DomainSet.ControlMembers, cancellationToken).ConfigureAwait(false))
            .Where(c => !positiveIds.Contains(c.DomainId) && ControlDnsSchedule.IsDue(c.Host, turkeyToday, controlDays))
            .ToList();

        var utcDayStart = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var turkeyDayStart = new DateTimeOffset(turkeyNow.Date, TurkeyOffset).ToUniversalTime();
        var since = utcDayStart < turkeyDayStart ? utcDayStart : turkeyDayStart;
        var attempts = (await db.CollectionLog
                .Where(l => l.Source == CollectionSource.Dns && l.DomainId != null && l.FinishedAt >= since && l.StartedAt >= since
                            && l.ErrorKind != CollectionErrorKind.Cancelled)
                .Select(l => new { DomainId = l.DomainId!.Value, l.StartedAt, l.FinishedAt, l.Outcome })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToLookup(l => l.DomainId);

        var skipped = new HashSet<long>();
        void SkipHandled(IEnumerable<CollectionTarget> targets, DateTimeOffset dayStart)
        {
            foreach (var target in targets)
            {
                var today = attempts[target.DomainId].Where(a => a.StartedAt >= dayStart).ToList();
                var answered = today.Any(a => a.Outcome != CollectionOutcome.Error);
                if (answered || today.Count >= MaxAttemptsPerDay || today.Any(a => now - a.FinishedAt < RetryDelay))
                {
                    skipped.Add(target.DomainId);
                }
            }
        }

        SkipHandled(positives, utcDayStart);
        SkipHandled(controls, turkeyDayStart);
        return new DnsDayPlan(positives, controls, skipped);
    }
}
