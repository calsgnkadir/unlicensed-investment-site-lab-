using Fraud.Domain.Collection;

namespace Fraud.Domain.OfficialActions;

/// <summary>Bir SPK bülteninin toplayıcıdaki durumu.</summary>
/// <remarks>"Engel yok" (<see cref="NoBlock"/>) ile "okunamadı" (<see cref="NeedsReview"/>, <see cref="Failed"/>) bilerek ayrıdır.</remarks>
public enum SpkBulletinStatus
{
    /// <summary>Liste sayfasında görüldü, PDF henüz indirilmedi.</summary>
    Listed = 1,

    /// <summary>PDF indirildi, metni henüz okunmadı.</summary>
    Downloaded = 2,

    /// <summary>Metin okundu, engel cümlesi yok ve inceleme gerektiren bir durum yok.</summary>
    NoBlock = 3,

    /// <summary>Engel listesi bulundu, aday dosyası yazıldı. İnsan onayı bekliyor.</summary>
    Candidates = 4,

    /// <summary>Bir şey belirsiz (bkz. <see cref="SpkReviewReasons"/>). Aday dosyası yine yazılır, elle bakılmalı.</summary>
    NeedsReview = 5,

    /// <summary>Onaylı satırlar içe aktarıldı (<c>import-official-actions</c>).</summary>
    Imported = 6,

    /// <summary>PDF indirilemedi. Ertesi gün yeniden denenir. Bu "engel yok" demek değildir.</summary>
    Failed = 7,
}

/// <summary>Bir bültenin neden elle incelenmesi gerektiği. Birden fazla neden olabilir.</summary>
[Flags]
public enum SpkReviewReasons
{
    None = 0,

    /// <summary>İlk sayfada <c>YYYY/NN GG/AA/YYYY</c> satırı bulunamadı. Tarih tahmin edilmez.</summary>
    HeaderUnreadable = 1,

    /// <summary>PDF'deki numara, liste sayfasındaki dosya adından çıkan numarayla aynı değil.</summary>
    NumberMismatch = 2,

    /// <summary>Sayfada metin katmanı yok (taranmış görüntü olabilir). OCR yapılmaz.</summary>
    NoText = 4,

    /// <summary>Engel cümlesi var ama ardından adres çıkmadı ya da cümle bitmedi.</summary>
    TriggerWithoutList = 8,

    /// <summary>Liste içinde adres olmayan kısa satırlar kaldı (bölünmüş adres ya da tablo olabilir).</summary>
    UnparsedListLines = 16,

    /// <summary>Engel listesi dışında, resmi olmayan adres geçiyor (ör. suç ihbarı tablosu). Bunlar pozitif değildir.</summary>
    OutsideAddresses = 32,

    /// <summary>Metinde erişim kararıyla birlikte "kaldırılması", "iptal", "düzeltilmesi" gibi bir ifade geçiyor.</summary>
    CorrectionWording = 64,

    /// <summary>Aynı numaralı PDF'nin içeriği değişti. Eski dosya da saklandı.</summary>
    ContentChanged = 128,

    /// <summary>PDF açılamadı, sınırı aştı ya da okuma süresi doldu.</summary>
    PdfUnreadable = 256,

    /// <summary>Elle düzenlenmiş aday dosyasının üstüne yazılmadı; yeni sonuç ayrı dosyada.</summary>
    EditedFileKept = 512,

    /// <summary>Metin, satır, aday ya da düzenli ifade süresi sınırı aşıldı. Aday üretilmez; kısmi sonuç yazılmaz.</summary>
    ExtractionLimit = 1024,

    /// <summary>Önceki okuma denemesi bitmeden süreç durdu (ör. bellek). Aynı dosya kendiliğinden yeniden okunmaz.</summary>
    ExtractionInterrupted = 2048,
}

/// <summary>
/// SPK bülteni (tablo: spk_bulletins). Alan adı tutmaz: Bu tabloda yalnızca bülten numarası, tarih, bağlantı,
/// dosya özeti ve sayılar vardır. Adaylar <c>data/private/spk/</c> altındaki CSV dosyasındadır.
/// </summary>
/// <remarks>
/// Üç zaman bilerek ayrıdır ("o tarihte ne biliniyordu" sorusu için):
/// <list type="bullet">
/// <item><see cref="HeaderDate"/>: PDF'nin ilk sayfasındaki tarih. <c>official_actions.decision_date</c> budur.</item>
/// <item><see cref="FirstSeenAt"/>: Toplayıcının bülteni listede ilk gördüğü an. Yayın bundan sonra olamaz.</item>
/// <item><c>official_actions.observed_at</c>: Onaylı satırın veritabanına girdiği an (içe aktarıcı yazar).</item>
/// </list>
/// SPK yayın saatini göstermediği için bunlardan tek bir "kesin yayın anı" üretilmez.
/// </remarks>
public sealed class SpkBulletin
{
    /// <summary>Sütun uzunlukları. Uzun bağlantı ayrıştırıcıda atlanır, uzun ETag <c>null</c> yazılır.</summary>
    public const int MaxUrlLength = 512;

    public const int MaxETagLength = 256;

    // EF Core için.
    private SpkBulletin()
    {
        Number = string.Empty;
        Url = string.Empty;
    }

    public SpkBulletin(int year, int sequence, Uri url, DateOnly? listingDate, DateTimeOffset firstSeenAt, bool backfill)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentOutOfRangeException.ThrowIfLessThan(year, 2000);
        ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1);
        Number = FormatNumber(year, sequence);
        Year = year;
        Sequence = sequence;
        Url = url.AbsoluteUri;
        ListingDate = listingDate;
        FirstSeenAt = firstSeenAt;
        LastListedAt = firstSeenAt;
        Backfill = backfill;
        Status = SpkBulletinStatus.Listed;
    }

    /// <summary>Bülten numarası, ör. <c>2026/80</c>. Liste sayfasındaki dosya adından gelir; PDF'deki numarayla karşılaştırılır.</summary>
    public string Number { get; private set; }

    public int Year { get; private set; }

    public int Sequence { get; private set; }

    /// <summary>PDF'nin şu anki adresi. SPK dosyayı yeniden yüklerse değişebilir.</summary>
    public string Url { get; private set; }

    /// <summary>Liste sayfasındaki tarih. PDF'deki tarihle aynı olmayabilir; karar tarihi olarak kullanılmaz.</summary>
    public DateOnly? ListingDate { get; private set; }

    public DateTimeOffset FirstSeenAt { get; private set; }

    /// <summary>Başarılı bir liste okumasında son görüldüğü an. En büyüğü, son başarılı çalışmayı gösterir (tazelik metriği).</summary>
    public DateTimeOffset LastListedAt { get; private set; }

    /// <summary>
    /// Geriye dönük kayıt: İlk toplu indirmede ya da liste tarihinden günler sonra görüldü. Bu kayıtlarda
    /// <see cref="FirstSeenAt"/> yayın zamanı hakkında bilgi vermez.
    /// </summary>
    public bool Backfill { get; private set; }

    public SpkBulletinStatus Status { get; private set; }

    /// <summary>Son indirme hatası. Başarılı indirmede <see cref="CollectionErrorKind.None"/>.</summary>
    public CollectionErrorKind LastErrorKind { get; private set; }

    public DateTimeOffset? FetchedAt { get; private set; }

    public string? Sha256 { get; private set; }

    public long? ByteCount { get; private set; }

    public string? ETag { get; private set; }

    public DateTimeOffset? LastModified { get; private set; }

    /// <summary>PDF'nin ilk sayfasındaki numara. Okunamadıysa boş.</summary>
    public string? HeaderNumber { get; private set; }

    /// <summary>PDF'nin ilk sayfasındaki tarih. Okunamadıysa boş; tahmin edilmez.</summary>
    public DateOnly? HeaderDate { get; private set; }

    public int? PageCount { get; private set; }

    /// <summary>Aday dosyasındaki "engel" satırı sayısı (platform, ortak barındırma ve liste dışı satırlar sayılmaz).</summary>
    public int CandidateCount { get; private set; }

    public SpkReviewReasons ReviewReasons { get; private set; }

    /// <summary>Metni okunan PDF'nin özeti. <see cref="Sha256"/>'dan farklıysa bülten yeniden okunmalı.</summary>
    public string? ExtractedSha256 { get; private set; }

    public DateTimeOffset? ExtractedAt { get; private set; }

    /// <summary>
    /// Okunmasına başlanan ama sonucu henüz yazılmayan PDF'nin özeti. Okumadan ÖNCE kaydedilir, sonuç yazılınca silinir. Yeni bir
    /// çalıştırmada hâlâ doluysa önceki süreç o dosyada durmuştur.
    /// </summary>
    public string? ExtractionAttemptSha256 { get; private set; }

    public bool HasInterruptedExtraction =>
        ExtractionAttemptSha256 is not null && string.Equals(ExtractionAttemptSha256, Sha256, StringComparison.Ordinal);

    /// <summary>Toplayıcının yazdığı aday dosyasının özeti. Dosya bundan farklıysa elle düzenlenmiştir; üstüne yazılmaz.</summary>
    public string? CandidateFileSha256 { get; private set; }

    /// <summary>Aynı numaralı PDF'nin içeriğinin ilk kez değiştiği an.</summary>
    public DateTimeOffset? ContentChangedAt { get; private set; }

    /// <summary>Son başarılı indirmenin adresi. <see cref="Url"/>'dan farklıysa SPK dosyayı yeniden yüklemiştir.</summary>
    public string? DownloadedUrl { get; private set; }

    public bool NeedsDownload => !string.Equals(DownloadedUrl, Url, StringComparison.Ordinal);

    public bool NeedsExtraction => Sha256 is not null && !string.Equals(Sha256, ExtractedSha256, StringComparison.Ordinal);

    public static string FormatNumber(int year, int sequence) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{year}/{sequence}");

    /// <summary>Liste sayfasında yeniden görüldü. Adres değiştiyse <c>true</c> döner ve PDF yeniden indirilmelidir.</summary>
    public bool SeenInListing(Uri url, DateOnly? listingDate, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(url);
        LastListedAt = now;
        ListingDate ??= listingDate;
        if (string.Equals(Url, url.AbsoluteUri, StringComparison.Ordinal))
        {
            return false;
        }

        // Durum değişmez: Yeni adresin dosyası indirilince özet karşılaştırılır. Dosya aynıysa yeniden okunmaz.
        Url = url.AbsoluteUri;
        return true;
    }

    /// <summary>PDF indirildi. İçerik öncekinden farklıysa <c>true</c> döner (ilk indirmede de <c>true</c>).</summary>
    public bool RecordDownload(string sha256, long bytes, string? etag, DateTimeOffset? lastModified, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256);
        var changed = !string.Equals(Sha256, sha256, StringComparison.Ordinal);
        if (changed && Sha256 is not null)
        {
            ContentChangedAt ??= now;
            ReviewReasons |= SpkReviewReasons.ContentChanged;
        }

        Sha256 = sha256;
        ByteCount = bytes;
        // Uzun ETag kesilmez, atılır: Kesilmiş değer koşullu istekte hiçbir zaman eşleşmezdi.
        ETag = etag is { Length: > MaxETagLength } ? null : etag;
        LastModified = lastModified;
        FetchedAt = now;
        DownloadedUrl = Url;
        LastErrorKind = CollectionErrorKind.None;
        if (NeedsExtraction)
        {
            Status = SpkBulletinStatus.Downloaded;
        }
        else if (Status is SpkBulletinStatus.Listed or SpkBulletinStatus.Failed)
        {
            // Aynı dosya: Önceki okuma sonucu geçerli kalır (Imported dahil, durum yukarıda zaten korunur).
            Status = ExtractedSha256 is null ? SpkBulletinStatus.Downloaded : StatusFromExtraction(CandidateCount > 0);
        }

        return changed;
    }

    /// <summary>Koşullu istek "değişmedi" (304) döndü: Dosya aynı, yalnızca kontrol zamanı güncellenir.</summary>
    public void RecordNotModified(DateTimeOffset now) => FetchedAt = now;

    public void RecordDownloadFailure(CollectionErrorKind kind)
    {
        if (kind == CollectionErrorKind.None)
        {
            throw new ArgumentException("Hata türü zorunlu.", nameof(kind));
        }

        LastErrorKind = kind;
        // Daha önce başarıyla indirilmiş bir dosya varsa durum bozulmaz; yalnızca hata türü yazılır.
        if (Sha256 is null)
        {
            Status = SpkBulletinStatus.Failed;
        }
    }

    /// <summary>Okuma başlıyor. Çağıran bunu okumadan önce veritabanına kaydetmelidir.</summary>
    public void BeginExtraction() => ExtractionAttemptSha256 = Sha256;

    /// <summary>Okuma kullanıcı tarafından iptal edildi (çökme değil): Sonraki çalıştırma yeniden dener.</summary>
    public void CancelExtraction() => ExtractionAttemptSha256 = null;

    /// <summary>Metin okuma sonucu. Hiçbir alan adı buraya gelmez; yalnızca numara, tarih ve sayılar.</summary>
    public void RecordExtraction(
        string? headerNumber, DateOnly? headerDate, int? pageCount, int candidateCount, SpkReviewReasons reasons,
        bool hasBlockList, string? candidateFileSha256, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(candidateCount);
        HeaderNumber = headerNumber;
        HeaderDate = headerDate;
        PageCount = pageCount;
        CandidateCount = candidateCount;
        // İçerik değişti işareti, yeniden okumada silinmez: İnsan bunu görmeli.
        ReviewReasons = reasons | (ReviewReasons & SpkReviewReasons.ContentChanged);
        ExtractedSha256 = Sha256;
        ExtractedAt = now;
        ExtractionAttemptSha256 = null;
        CandidateFileSha256 = candidateFileSha256 ?? CandidateFileSha256;
        Status = StatusFromExtraction(hasBlockList);
    }

    /// <summary>Onaylı satırlar içe aktarıldı.</summary>
    public void MarkImported() => Status = SpkBulletinStatus.Imported;

    private SpkBulletinStatus StatusFromExtraction(bool hasBlockList) =>
        ReviewReasons != SpkReviewReasons.None ? SpkBulletinStatus.NeedsReview
        : hasBlockList ? SpkBulletinStatus.Candidates
        : SpkBulletinStatus.NoBlock;
}
