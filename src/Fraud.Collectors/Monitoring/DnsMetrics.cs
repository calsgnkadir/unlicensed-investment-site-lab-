using System.Diagnostics.Metrics;
using Fraud.Collectors.Dns;
using Fraud.Domain.Network;
using Fraud.Infrastructure.Observability;

namespace Fraud.Collectors.Monitoring;

/// <summary>
/// DNS ölçüm metrikleri. Etiketler: çözücü kısa adı (cloudflare, google), yol (Udp, Tcp, Doh), sonuç ve hata türü.
/// Sorgulanan ad ve cevaptaki IP hiçbir etikete girmez.
/// </summary>
/// <remarks>
/// <para>
/// <c>fraud_dns_last_run_*</c> göstergeleri SON ÖLÇÜM GÜNÜNÜ anlatır ve bellekten değil <c>dns_snapshots</c>'tan hesaplanır
/// (tur bitince ve süreç açılırken). Eskiden tur sayımı bellekteydi: 2026-12-28'de yeniden başlatma sayımı sildi ve uyarı,
/// sorun sürerken kayboldu. Ayrıca aynı gün içindeki küçük yeniden deneme turu günün oranını artık ezmez. Metrik adı, eski
/// panel ve kayıtlar bozulmasın diye aynı kaldı.
/// </para>
/// <para>Sınıflar (<c>result</c> etiketi):</para>
/// <list type="bullet">
/// <item><c>answer</c>: NOERROR (kayıtlı veya boş cevap).</item>
/// <item><c>nxdomain</c>: Çözücü "ad yok" dedi. Gerçek bir cevaptır; kapatılmış sitelerde sık görülür.</item>
/// <item><c>servfail</c>: SERVFAIL. Çözücü cevap verdi ama adı çözemedi (ör. yetkili sunucu yok veya DNSSEC
/// bozuk). Engellenen ve terk edilen alan adlarında sık görülür; bizim ağımızın veya çözücünün arızası değildir.
/// Bu yüzden hata oranı uyarısına girmez, panelde ayrı gösterilir.</item>
/// <item><c>error</c>: Cevap alınamadı veya cevap geçersiz (zaman aşımı, bağlantı hatası, bozuk paket, REFUSED,
/// DoH HTTP hatası ...). Ölçüm altyapısının sorununu gösterir; uyarı bu orana bakar.</item>
/// </list>
/// İptal edilen sorgular hiçbir sınıfa girmez.
/// </remarks>
public sealed class DnsMetrics : IDisposable
{
    public const string MeterName = "Fraud.Collectors.Dns";

    /// <summary>Gecikme kovaları (saniye). UDP ~10-50 ms, DoH ilk bağlantıda 100+ ms, zaman aşımı 5 sn.</summary>
    private static readonly double[] LatencyBuckets = [0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10];

    private readonly Meter _meter;
    private readonly bool _ownsMeter;
    private readonly Counter<long> _queries;
    private readonly Counter<long> _blockMarkers;
    private readonly Histogram<double> _latency;
    private readonly Lock _gate = new();
    private IReadOnlyDictionary<(DnsTransport Transport, string Class), long> _lastDay = new Dictionary<(DnsTransport, string), long>();
    private Dictionary<(string Resolver, DnsTransport Transport), bool> _paths = [];
    private bool? _roundBlocked;
    private Dictionary<string, (int Compared, int Differing)> _mismatch = new(StringComparer.Ordinal);

    public DnsMetrics(IMeterFactory? meterFactory = null)
    {
        _ownsMeter = meterFactory is null;
        _meter = meterFactory?.Create(MeterName) ?? new Meter(MeterName);

        _queries = _meter.CreateCounter<long>("fraud_dns_queries", null, "DNS sorgusu (çözücü, yol, sonuç ve hata türüne göre)");
        _blockMarkers = _meter.CreateCounter<long>("fraud_dns_block_marker", null, "Cevabında bilinen engel sayfası IP'si olan sorgu");
        _latency = _meter.CreateHistogram("fraud_dns_query_duration_seconds", "s",
            "Sorgu süresi (tekrar deneme ve TCP'ye geçiş dahil, hız sınırı beklemesi hariç)",
            tags: null, advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = LatencyBuckets });

        _meter.CreateObservableGauge("fraud_dns_last_run_queries", ObserveLastRun, null,
            "Son ölçüm gününde (UTC) DNS sorgu sayısı (yol ve sınıfa göre: answer, nxdomain, servfail, error)");
        _meter.CreateObservableGauge("fraud_dns_last_run_udp_doh_compared_domains", () => ObserveMismatch(m => m.Compared), null,
            "Son ölçüm gününde, A/AAAA sorusunda hem UDP hem DoH cevabı olan alan adı sayısı (çözücü başına)");
        _meter.CreateObservableGauge("fraud_dns_last_run_udp_doh_mismatch_domains", () => ObserveMismatch(m => m.Differing), null,
            "Bunlardan UDP ve DoH cevabı farklı olanlar. Araya girme kanıtı değildir (yük dağıtımı da farklı IP döndürür).");
        _meter.CreateObservableGauge("fraud_dns_round_blocked", ObserveBlocked, null,
            "1: Bekleyen bir DNS turu ağ ön kontrolü yüzünden başlayamıyor. 0: engel yok. Ön kontrol yalnızca erişilebilirliğe bakar.");
        _meter.CreateObservableGauge("fraud_dns_preflight_path_up", ObservePaths, null,
            "Son ağ ön kontrolünde bu yoldan çözücü cevabı geldi mi (1/0). Tarafsız bir adla sorulur.");
    }

    /// <summary>Son ölçüm gününün sınıf sayımı (<see cref="DnsCompareReport.Classes"/>).</summary>
    public void LastDay(IReadOnlyDictionary<(DnsTransport Transport, string Class), long> classes)
    {
        ArgumentNullException.ThrowIfNull(classes);
        lock (_gate)
        {
            _lastDay = classes;
        }
    }

    /// <summary>Ağ ön kontrolünün sonucu: yol başına ayakta mı. Bir yol bile kapalıysa tur engellenmiştir.</summary>
    public void Preflight(IEnumerable<(string Resolver, DnsTransport Transport, bool Up)> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var next = paths.ToDictionary(p => (p.Resolver, p.Transport), p => p.Up);
        lock (_gate)
        {
            _paths = next;
            _roundBlocked = next.ContainsValue(false);
        }
    }

    /// <summary>Bekleyen tur engelli mi.</summary>
    public void RoundBlocked(bool blocked)
    {
        lock (_gate)
        {
            _roundBlocked = blocked;
        }
    }

    /// <summary>Bir sorgunun sonucu.</summary>
    public void Query(string resolver, DnsTransport transport, DnsQueryResult result, bool blockMarker)
    {
        ArgumentNullException.ThrowIfNull(result);
        var resolverTag = MetricLabels.Tag("resolver", resolver);
        var transportTag = MetricLabels.Tag("transport", transport);
        _queries.Add(1, resolverTag, transportTag, MetricLabels.Tag("outcome", result.Outcome), MetricLabels.Tag("error_kind", result.ErrorKind));
        _latency.Record(Math.Max(0, result.Latency.TotalSeconds), transportTag);
        if (blockMarker)
        {
            _blockMarkers.Add(1, resolverTag, transportTag);
        }
    }

    /// <summary>Son ölçüm gününün UDP-DoH karşılaştırması (dns-compare ile aynı hesap).</summary>
    public void Comparison(IEnumerable<ResolverComparison> resolvers)
    {
        ArgumentNullException.ThrowIfNull(resolvers);
        var next = resolvers.ToDictionary(r => r.Resolver, r => (r.DomainsComparedUdp, r.DomainsDifferingUdp), StringComparer.Ordinal);
        lock (_gate)
        {
            _mismatch = next;
        }
    }

    /// <summary>Bir satırın sınıfı; iptal edilen sorguda <c>null</c>. Kural sınıf açıklamasında.</summary>
    public static string? Classify(DnsOutcome outcome, DnsErrorKind errorKind) => outcome switch
    {
        DnsOutcome.Success or DnsOutcome.Empty => "answer",
        DnsOutcome.NxDomain => "nxdomain",
        _ when errorKind == DnsErrorKind.Cancelled => null,
        _ when errorKind == DnsErrorKind.ServerFailure => "servfail",
        _ => "error",
    };

    public void Dispose()
    {
        if (_ownsMeter)
        {
            _meter.Dispose();
        }
    }

    private IEnumerable<Measurement<long>> ObserveLastRun()
    {
        IReadOnlyDictionary<(DnsTransport Transport, string Class), long> snapshot;
        lock (_gate)
        {
            snapshot = _lastDay;
        }

        return snapshot.Select(kv => new Measurement<long>(
            kv.Value, MetricLabels.Tag("transport", kv.Key.Item1), MetricLabels.Tag("result", kv.Key.Item2)));
    }

    private IEnumerable<Measurement<int>> ObserveBlocked()
    {
        lock (_gate)
        {
            // Henüz bilinmiyorsa seri hiç yoktur; "0" yazmak "engel yok" anlamına gelirdi.
            return _roundBlocked is { } blocked ? [new Measurement<int>(blocked ? 1 : 0)] : [];
        }
    }

    private IEnumerable<Measurement<int>> ObservePaths()
    {
        Dictionary<(string Resolver, DnsTransport Transport), bool> snapshot;
        lock (_gate)
        {
            snapshot = _paths;
        }

        return snapshot.Select(kv => new Measurement<int>(
            kv.Value ? 1 : 0, MetricLabels.Tag("resolver", kv.Key.Resolver), MetricLabels.Tag("transport", kv.Key.Transport)));
    }

    private IEnumerable<Measurement<int>> ObserveMismatch(Func<(int Compared, int Differing), int> select)
    {
        Dictionary<string, (int Compared, int Differing)> snapshot;
        lock (_gate)
        {
            snapshot = _mismatch;
        }

        return snapshot.Select(kv => new Measurement<int>(select(kv.Value), MetricLabels.Tag("resolver", kv.Key)));
    }
}
