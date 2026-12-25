namespace Fraud.Domain.Fetching;

/// <summary>
/// İzin listesindeki bir resmi kaynaktan ham bayt (ör. PDF) çeker. Güvenlik kuralları <see cref="ISafeFetcher"/> ile aynıdır:
/// yalnızca https ve izinli ana bilgisayar, her yönlendirmede yeniden denetim, bağlantı anında IP denetimi, boyut ve süre sınırı.
/// </summary>
/// <remarks>Dönen baytlar güvenilmez veridir. Çalıştırılmaz, yalnızca sınırlı bir okuyucuyla metne çevrilir.</remarks>
public interface ISafeBinaryFetcher
{
    Task<SafeBinaryFetchResult> FetchBinaryAsync(SafeBinaryRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Tek bir çekme isteği.</summary>
/// <param name="Url">Mutlak https adresi.</param>
/// <param name="AcceptedContentTypes">
/// Bu istekte kabul edilen içerik türleri (parametresiz, küçük harf). Çekicinin genel izin listesinde de olmalıdır.
/// </param>
/// <param name="MaxBytes">Sıkıştırma açıldıktan sonraki en büyük gövde. Çekicinin genel sınırını aşamaz.</param>
/// <param name="IfNoneMatch">Önceki yanıtın <c>ETag</c> değeri (koşullu istek). Yoksa <c>null</c>.</param>
/// <param name="IfModifiedSince">Önceki yanıtın <c>Last-Modified</c> değeri (koşullu istek). Yoksa <c>null</c>.</param>
public sealed record SafeBinaryRequest(
    Uri Url,
    IReadOnlyCollection<string> AcceptedContentTypes,
    long MaxBytes,
    string? IfNoneMatch = null,
    DateTimeOffset? IfModifiedSince = null);

/// <summary>
/// Çekme sonucu. <see cref="Body"/> yalnızca <see cref="SafeFetchStatus.Success"/> durumunda doludur.
/// <see cref="SafeFetchStatus.NotModified"/> koşullu isteğe 304 cevabıdır: içerik değişmedi, gövde yok.
/// </summary>
public sealed record SafeBinaryFetchResult(
    SafeFetchStatus Status,
    SafeFetchBlockReason BlockReason,
    Uri? FinalUri,
    int? HttpStatus,
    string? ContentType,
    byte[]? Body,
    string? ETag,
    DateTimeOffset? LastModified,
    TimeSpan? RetryAfter,
    int Redirects)
{
    public static SafeBinaryFetchResult From(SafeFetchResult failure, TimeSpan? retryAfter = null)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return new(failure.Status, failure.BlockReason, failure.FinalUri, failure.HttpStatus, failure.ContentType, null, null, null,
            retryAfter, failure.Redirects);
    }
}
