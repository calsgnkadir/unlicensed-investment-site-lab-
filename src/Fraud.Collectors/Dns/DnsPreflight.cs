using Fraud.Collectors.Collection;
using Fraud.Collectors.Monitoring;
using Fraud.Domain.Network;
using Microsoft.Extensions.Logging;

namespace Fraud.Collectors.Dns;

/// <summary>
/// DNS turu öncesi ağ ön kontrolü: Ayarlı her çözücü x yol (UDP, TCP, DoH) tarafsız bir adla (<see cref="ProbeName"/>)
/// denenir. Bir yol bile çözücüden cevap getirmezse tur başlamaz ve hiçbir alan adı satırı yazılmaz.
/// </summary>
/// <remarks>
/// <para>
/// Neden: 2026-12-28'de dizüstü bilgisayar 1.1.1.1'i engelleyen ve DoH'a güvenilmeyen sertifikayla cevap veren bir ağdaydı;
/// tur yine de çalıştı ve kendi ağ hatalarımız ev konumu etiketiyle yazıldı.
/// </para>
/// <para>
/// SINIR: Bu kontrol yalnızca ERİŞİLEBİLİRLİĞE bakar. Konumun gerçekten ev olduğunu KANITLAMAZ: Engelsiz başka bir ağda da
/// (ör. telefon bağlantısı) geçer ve satırlar yine <c>Dns:Location</c> etiketiyle yazılır. Cevabın doğruluğuna da bakmaz.
/// </para>
/// <para>
/// Sağlam yol = çözücüden bir RCODE geldi (SERVFAIL bile olsa). Zaman aşımı, bağlantı ve TLS hatası, bozuk paket ve DoH HTTP
/// hatasında RCODE yoktur. Sertifika doğrulaması kapatılmaz ve engelli ağı aşma yolu aranmaz; yalnızca sonra yeniden denenir.
/// </para>
/// </remarks>
public sealed class DnsPreflight(
    IDnsQueryClient client,
    DnsOptions options,
    TimeProvider timeProvider,
    ILogger<DnsPreflight> logger,
    DnsMetrics? metrics = null)
{
    /// <summary>IANA'nın belgeler için ayırdığı ad (RFC 2606). Hiçbir listede veya kontrol grubunda değildir.</summary>
    public const string ProbeName = "example.com";

    /// <summary>Cevap vermeyen yollar bu kadar sonra bir kez daha denenir: Tek bir kayıp paket günü durdurmasın.</summary>
    public static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(5);

    /// <summary>Bütün yollar cevap verirse <c>true</c>. Sorgular DNS turuyla aynı hız sınırından geçer.</summary>
    public async Task<bool> CheckAsync(CancellationToken cancellationToken)
    {
        var paths = (from resolver in DnsResolverCatalog.Select(options.EffectiveResolvers)
                     from transport in options.EffectiveTransports
                     select (Resolver: resolver, Transport: transport)).ToList();

        var failed = await FailedPathsAsync(paths, cancellationToken).ConfigureAwait(false);
        if (failed.Count > 0)
        {
            await Task.Delay(RetryPause, timeProvider, cancellationToken).ConfigureAwait(false);
            failed = await FailedPathsAsync(failed, cancellationToken).ConfigureAwait(false);
        }

        metrics?.Preflight(paths.Select(p => (p.Resolver.Name, p.Transport, !failed.Contains(p))));
        if (failed.Count > 0)
        {
            // Yalnızca sayı yazılır; hangi yolun kapalı olduğu metrikte görünür.
            CollectorLog.PreflightFailed(logger, failed.Count, paths.Count);
        }

        return failed.Count == 0;
    }

    private async Task<List<(DnsResolver Resolver, DnsTransport Transport)>> FailedPathsAsync(
        List<(DnsResolver Resolver, DnsTransport Transport)> paths, CancellationToken cancellationToken)
    {
        var failed = new List<(DnsResolver, DnsTransport)>();
        foreach (var path in paths)
        {
            var result = await client
                .QueryAsync(path.Resolver, path.Transport, ProbeName, DnsRecordType.A, cancellationToken)
                .ConfigureAwait(false);
            if (result.Rcode is null)
            {
                failed.Add(path);
            }
        }

        return failed;
    }
}
