using System.Globalization;
using Fraud.Collectors.Http;

namespace Fraud.Collectors.CrtSh;

/// <summary>Tek bir sertifikayı crt.sh kimliğiyle getirir.</summary>
public interface ICrtShCertificateClient
{
    /// <summary>Ham cevap (PEM ya da DER) veya hata türü. Cevap güvenilmezdir.</summary>
    Task<HttpFetchResult> DownloadAsync(long crtShId, CancellationToken cancellationToken);
}

/// <summary><c>https://crt.sh/?d=KİMLİK</c>. İstekte alan adı yoktur, yalnızca kayıt numarası gider.</summary>
public sealed class CrtShCertificateClient(PoliteHttpClient http) : ICrtShCertificateClient
{
    public static Uri BuildUri(long crtShId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(crtShId);
        return new Uri(CrtShOptions.BaseUri, "?d=" + crtShId.ToString(CultureInfo.InvariantCulture));
    }

    public Task<HttpFetchResult> DownloadAsync(long crtShId, CancellationToken cancellationToken) =>
        http.GetAsync(BuildUri(crtShId), cancellationToken);
}
