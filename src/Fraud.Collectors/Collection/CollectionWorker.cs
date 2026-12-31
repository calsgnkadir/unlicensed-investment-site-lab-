using System.Diagnostics.CodeAnalysis;
using Fraud.Collectors.Dns;
using Fraud.Collectors.Monitoring;
using Fraud.Collectors.Network;
using Fraud.Domain.Collection;
using Fraud.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fraud.Collectors.Collection;

/// <summary>
/// Arka planda kaynakları toplar (<c>worker</c> komutu). İki bağımsız döngü vardır; her tur kendi DI kapsamını açar.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>Ağ döngüsü:</b> DNS, ardından RIPEstat ve InternetDB. DNS'in "bugünkü işi" bitmediyse tur başlar
/// (<see cref="DnsDayPlan"/>). RIPEstat ve InternetDB, IP'leri DNS cevaplarından aldığı için hep DNS'ten sonra gelir.</item>
/// <item><b>Arşiv döngüsü:</b> crt.sh ve Wayback, eskisi gibi tur bittikten <see cref="WorkerOptions.Interval"/> sonra.</item>
/// </list>
/// <para>
/// Neden iki döngü: Tek döngü bütün kaynaklar bittikten 24 saat sonra uyanıyordu. crt.sh ve Wayback'in gece boyu sürdüğü bir
/// cumartesi turu yüzünden 2026-12-27 pazar günü hiç DNS ölçülmedi. Kaynak kilitleri ve hız sınırları kaynak başına olduğu
/// için iki döngü aynı anda çalışsa da hiçbir kaynağa giden istek hızı artmaz.
/// </para>
/// <para>
/// Neden kısa uyanma (<see cref="PollInterval"/>): Uzun bir bekleme, bilgisayar uyurken sayılmaz ve uyanınca kaldığı yerden
/// sürer. Burada her uyanışta duvar saatine bakılır; en kötü gecikme bir uyanma aralığıdır.
/// </para>
/// </remarks>
public sealed class CollectionWorker(
    IServiceScopeFactory scopeFactory,
    WorkerOptions options,
    CollectionOptions collectionOptions,
    TimeProvider timeProvider,
    ILogger<CollectionWorker> logger,
    CollectionMetrics? metrics = null) : BackgroundService
{
    /// <summary>İki uyanış arası. Uyanış yalnızca veritabanına bakar; iş yoksa dışarı istek gitmez.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Bir DNS denemesinden (biten, kesilen, engellenen ya da çöken) sonra yeni deneme için en kısa bekleme. Alan adı başına
    /// günlük sınır <see cref="DnsDayPlan"/> içindedir; bu bekleme, log satırı yazılamadığında da sıkı döngüyü önler.
    /// </summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(30);

    private readonly CollectionSource[] _networkFollowUps =
        [.. options.EffectiveSources.Where(s => s is CollectionSource.RipeStat or CollectionSource.InternetDb)];

    private readonly CollectionSource[] _archiveSources =
        [.. options.EffectiveSources.Where(s => s is not (CollectionSource.Dns or CollectionSource.RipeStat or CollectionSource.InternetDb))];

    private readonly bool _hasDns = options.EffectiveSources.Contains(CollectionSource.Dns);

    // Hepsi duvar saati (UTC). Süreç yeniden başlayınca sıfırlanır; asıl bilgi (kim soruldu) veritabanındadır.
    private DateTimeOffset _dnsNotBefore = DateTimeOffset.MinValue;
    private DateTimeOffset _followUpsNotBefore = DateTimeOffset.MinValue;
    private DateTimeOffset _archiveNotBefore = DateTimeOffset.MinValue;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        LoopAsync(NetworkTickAsync, options.EffectiveSources.Except(_archiveSources).ToArray(), stoppingToken),
        LoopAsync(ArchiveTickAsync, _archiveSources, stoppingToken));

    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "Ör. açılışta veritabanı hazır değilse döngü ölmemeli; hata türü loglanır ve sonraki uyanışta yeniden denenir.")]
    private async Task LoopAsync(Func<CancellationToken, Task> tick, CollectionSource[] sources, CancellationToken stoppingToken)
    {
        if (sources.Length == 0)
        {
            return;
        }

        var restored = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!restored)
                {
                    await RestoreMetricsAsync(sources, stoppingToken).ConfigureAwait(false);
                    restored = true;
                }

                await tick(stoppingToken).ConfigureAwait(false);
                await Task.Delay(PollInterval, timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Crashed(sources[0], ex);
                await Task.Delay(PollInterval, timeProvider, stoppingToken)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    /// <summary>Ağ döngüsünün bir uyanışı. Testler saati ilerletip bunu doğrudan çağırır.</summary>
    public async Task NetworkTickAsync(CancellationToken cancellationToken)
    {
        if (_hasDns)
        {
            if (timeProvider.GetUtcNow() < _dnsNotBefore)
            {
                return;
            }

            if (await DnsHasWorkAsync(cancellationToken).ConfigureAwait(false))
            {
                var summary = await RunSourceAsync(CollectionSource.Dns, cancellationToken).ConfigureAwait(false);
                _dnsNotBefore = timeProvider.GetUtcNow() + RetryDelay;
                if (summary is null or { PreflightBlocked: true } or { LockedOut: true } or { Cancelled: true })
                {
                    return; // DNS bitmedi: RIPEstat ve InternetDB sırasını bekler
                }

                _followUpsNotBefore = DateTimeOffset.MinValue; // yeni IP'ler gelmiş olabilir
            }
        }

        if (timeProvider.GetUtcNow() < _followUpsNotBefore)
        {
            return;
        }

        _followUpsNotBefore = timeProvider.GetUtcNow() + options.Interval;
        foreach (var source in _networkFollowUps)
        {
            await RunSourceAsync(source, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Arşiv döngüsünün bir uyanışı.</summary>
    public async Task ArchiveTickAsync(CancellationToken cancellationToken)
    {
        if (timeProvider.GetUtcNow() < _archiveNotBefore)
        {
            return;
        }

        var crashed = false;
        foreach (var source in _archiveSources)
        {
            crashed |= await RunSourceAsync(source, cancellationToken).ConfigureAwait(false) is null;
        }

        // Çökme (ör. açılışta veritabanı hazır değil) bir günü kaybettirmesin.
        var wait = crashed && options.Interval > RetryDelay ? RetryDelay : options.Interval;
        _archiveNotBefore = timeProvider.GetUtcNow() + wait;
        CollectorLog.NextRun(logger, wait);
    }

    private async Task<bool> DnsHasWorkAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FraudDbContext>();
        var plan = await DnsDayPlan
            .LoadAsync(db, timeProvider.GetUtcNow(), collectionOptions.EffectiveControlDnsDays, cancellationToken)
            .ConfigureAwait(false);
        if (!plan.HasWork)
        {
            // Bekleyen tur yok; öyleyse engellenen tur da yok (ör. günü elle collect-dns tamamladı).
            scope.ServiceProvider.GetService<DnsMetrics>()?.RoundBlocked(false);
        }

        return plan.HasWork;
    }

    /// <summary>Tek kaynağın turu. Beklenmeyen hatada <c>null</c>: Hata diğer kaynakları ve sonraki turları durdurmaz.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "Bir kaynağın beklenmeyen hatası diğer kaynakları ve sonraki turları durdurmamalı; hata türü loglanır.")]
    private async Task<CollectionRunSummary?> RunSourceAsync(CollectionSource source, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var dispatcher = scope.ServiceProvider.GetRequiredService<CollectionDispatcher>();
            return await dispatcher.RunAsync(source, force: false, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Crashed(source, ex);
            return null;
        }
    }

    private async Task RestoreMetricsAsync(CollectionSource[] sources, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<CollectionDispatcher>();
        await dispatcher.RestoreMetricsAsync(sources, cancellationToken).ConfigureAwait(false);
    }

    private void Crashed(CollectionSource source, Exception ex)
    {
        // Yalnızca istisna türü yazılır; mesaj, sorgu adresi veya veri içerebilir.
        CollectorLog.RunCrashed(logger, source, ex.GetType().Name);
        metrics?.RunCrashed(source);
    }
}
