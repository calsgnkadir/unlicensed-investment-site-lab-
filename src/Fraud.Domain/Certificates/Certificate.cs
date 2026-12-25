namespace Fraud.Domain.Certificates;

/// <summary>
/// crt.sh üzerinden görülen bir sertifika (tablo: certificates). Anahtar crt.sh kimliğidir;
/// aynı sertifika ikinci kez gelirse yeni satır açılmaz.
/// </summary>
/// <remarks>
/// Kaynağın kendi tarihleri (<see cref="NotBefore"/>, <see cref="LoggedAt"/>) ile bu sistemin
/// sertifikayı ilk gördüğü an (<see cref="ObservedAt"/>) ayrı tutulur.
/// Kişi verisi saklanmaz: Sertifika adları yalnızca DNS adı biçimindeyse, issuer adı yalnızca
/// C, O, OU ve CN alanlarıyla ve e-posta içermiyorsa kaydedilir.
/// </remarks>
public sealed class Certificate
{
    // EF Core için.
    private Certificate()
    {
        SerialNumber = string.Empty;
        IssuerName = string.Empty;
        Names = [];
    }

    public long Id { get; private set; }

    /// <summary>crt.sh'teki kayıt numarası.</summary>
    public long CrtShId { get; private set; }

    public string SerialNumber { get; private set; }

    /// <summary>crt.sh'in CA kimliği. Issuer adından daha kararlı bir eşleştirme anahtarıdır.</summary>
    public int? IssuerCaId { get; private set; }

    /// <summary>Temizlenmiş issuer adı. Örnek: <c>C=US, O=Let's Encrypt, CN=R3</c>.</summary>
    public string IssuerName { get; private set; }

    /// <summary>Sertifikanın CN alanı; yalnızca DNS adı biçimindeyse dolu.</summary>
    public string? CommonName { get; private set; }

    /// <summary>
    /// crt.sh'in <c>name_value</c> alanındaki DNS adları. Sorguyla eşleşen adlardır; sertifikanın
    /// tüm SAN listesi olmayabilir. Başka bir alan adı sorgusunda yeni ad gelirse listeye eklenir.
    /// </summary>
    public string[] Names { get; private set; }

    public DateTimeOffset NotBefore { get; private set; }

    public DateTimeOffset NotAfter { get; private set; }

    /// <summary>crt.sh'in kaydı loga girmiş olarak gördüğü an (kaynağın tarihi).</summary>
    public DateTimeOffset? LoggedAt { get; private set; }

    /// <summary>
    /// Ön sertifika mı. crt.sh JSON çıktısı bunu söylemez; bu yüzden şimdilik boştur (bilinmiyor).
    /// Sertifika logu istemcisi (Hafta 3) doldurabilir.
    /// </summary>
    public bool? IsPrecertificate { get; private set; }

    /// <summary>Bu sistemin sertifikayı ilk gördüğü an.</summary>
    public DateTimeOffset ObservedAt { get; private set; }

    /// <summary>
    /// Sertifikanın kendisinden okunan farklı DNS adı sayısı (tam sayı). Yalnızca <see cref="CertificateSanStatus.Known"/>
    /// durumunda dolu. Adların kendisi saklanmaz: Listede SPK kararı olmayan siteler olabilir (Kural 4).
    /// </summary>
    public int? SanNameCount { get; private set; }

    /// <summary>
    /// Aynı adların farklı kayıtlı alan adı sayısı ("*.ornek.example" ile "ornek.example" iki DNS adı, tek kayıtlı alan adıdır).
    /// Bir ad bile normalleştirilemediyse <c>null</c>. Yalnızca saklanır; küme kuralı bunu KULLANMAZ (karar bekliyor).
    /// </summary>
    public int? SanRegistrableDomainCount { get; private set; }

    /// <summary>Son denemenin sonucu. <c>null</c>: bu satır için hiç denenmedi.</summary>
    public CertificateSanStatus? SanStatus { get; private set; }

    /// <summary>Son denemenin zamanı. Sayının "ne zaman bilindiği" değildir; o soru <see cref="NotBefore"/> ile cevaplanır.</summary>
    public DateTimeOffset? SanCheckedAt { get; private set; }

    /// <summary>Tam ad sayısı okundu.</summary>
    public void RecordSanCount(int names, int? registrableDomains, DateTimeOffset checkedAt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(names, 1);
        (SanNameCount, SanRegistrableDomainCount, SanStatus, SanCheckedAt) = (names, registrableDomains, CertificateSanStatus.Known, checkedAt);
    }

    /// <summary>Sayı alınamadı: bilinmiyor. "Ad yok" anlamına gelmez, bu yüzden sayı 0 değil boştur.</summary>
    public void RecordSanFailure(CertificateSanStatus status, DateTimeOffset checkedAt)
    {
        if (status == CertificateSanStatus.Known)
        {
            throw new ArgumentException("Başarılı sonuç RecordSanCount ile yazılır.", nameof(status));
        }

        (SanNameCount, SanRegistrableDomainCount, SanStatus, SanCheckedAt) = (null, null, status, checkedAt);
    }
}

/// <summary>Sertifikanın tam ad (SAN) sayısını okuma denemesinin sonucu.</summary>
public enum CertificateSanStatus
{
    Known = 1,

    /// <summary>İstek başarısız (429, 5xx, zaman aşımı, boyut sınırı ...). Ayrıntı collection_log'dadır.</summary>
    FetchFailed = 2,

    /// <summary>Cevap geldi ama okunabilir bir sertifika değil ya da içinde DNS adı yok.</summary>
    Unreadable = 3,

    /// <summary>Gelen sertifikanın seri numarası istediğimizinki değil.</summary>
    SerialMismatch = 4,
}
