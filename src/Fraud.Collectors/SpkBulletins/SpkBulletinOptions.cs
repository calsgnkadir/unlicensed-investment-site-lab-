using System.Globalization;

namespace Fraud.Collectors.SpkBulletins;

/// <summary>
/// SPK bülten toplayıcısının ayarları (<c>SpkBulletins</c> bölümü). Kurallar <see cref="Validate"/> içinde zorlanır:
/// Ayar dosyasıyla bile hız sınırı 5 saniyenin altına, izinli ana bilgisayar SPK dışına çıkamaz.
/// </summary>
public sealed class SpkBulletinOptions
{
    public const string SectionName = "SpkBulletins";

    /// <summary>İki isteğin başlangıcı arasındaki en kısa süre için alt sınır. Bu değer ayarla düşürülemez.</summary>
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(5);

    /// <summary>Yalnızca SPK'nın kendi ana bilgisayarları. Ayar dosyasından genişletilemez (bkz. <see cref="Validate"/>).</summary>
    public static readonly IReadOnlyList<string> AllowedHosts = ["spk.gov.tr", "www.spk.gov.tr"];

    /// <summary>Yıl sayfasının adresi. <c>{0}</c> yıl ile değiştirilir. 2027 sayfasının aynı kalıpta olacağı doğrulanmadı.</summary>
    public string ListUrlTemplate { get; set; } = "https://spk.gov.tr/spk-bultenleri/{0}-yili-spk-bultenleri";

    public TimeSpan RequestInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Geçici hatada (429, 5xx, zaman aşımı, bağlantı) tek tekrar denemeden önceki bekleme. Sonra o gün bırakılır.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Sunucunun <c>Retry-After</c> ile istediği beklemenin üst sınırı. Daha uzunsa o gün bırakılır.</summary>
    public TimeSpan MaxRetryAfter { get; set; } = TimeSpan.FromMinutes(5);

    public long MaxHtmlBytes { get; set; } = 2L * 1024 * 1024;

    public long MaxPdfBytes { get; set; } = 20L * 1024 * 1024;

    /// <summary>Bütün sayfalar okunurken en çok bu kadar liste sayfası (yılda ~100 bülten, sayfada 30).</summary>
    public int MaxListPages { get; set; } = 6;

    /// <summary>Haftalık tam taramada içeriği yeniden denetlenen son bülten sayısı (koşullu istekle).</summary>
    public int RecheckLatest { get; set; } = 5;

    /// <summary>PDF yanıtında kabul edilen içerik türleri. İlk baytlar ayrıca <c>%PDF-</c> olmalı.</summary>
    public IList<string> PdfContentTypes { get; } = ["application/pdf", "application/octet-stream"];

    public TimeSpan FetchTimeout { get; set; } = TimeSpan.FromSeconds(90);

    public Uri ListUrl(int year, int page)
    {
        var url = string.Format(CultureInfo.InvariantCulture, ListUrlTemplate, year);
        return new Uri(page <= 1 ? url : url + "?s=" + page.ToString(CultureInfo.InvariantCulture));
    }

    public void Validate()
    {
        if (RequestInterval < MinimumInterval)
        {
            throw new InvalidOperationException("SpkBulletins:RequestInterval 5 saniyeden kısa olamaz.");
        }

        if (!Uri.TryCreate(string.Format(CultureInfo.InvariantCulture, ListUrlTemplate, 2026), UriKind.Absolute, out var sample)
            || sample.Scheme != Uri.UriSchemeHttps
            || !AllowedHosts.Contains(sample.IdnHost.ToLowerInvariant(), StringComparer.Ordinal))
        {
            throw new InvalidOperationException("SpkBulletins:ListUrlTemplate yalnızca https://spk.gov.tr altında olabilir.");
        }

        if (MaxListPages is < 1 or > 20 || RecheckLatest is < 0 or > 20)
        {
            throw new InvalidOperationException("SpkBulletins:MaxListPages 1-20, RecheckLatest 0-20 arasında olmalı.");
        }

        if (MaxHtmlBytes is <= 0 or > 8L * 1024 * 1024 || MaxPdfBytes is <= 0 or > 50L * 1024 * 1024)
        {
            throw new InvalidOperationException("SpkBulletins boyut sınırları geçersiz (HTML en çok 8 MB, PDF en çok 50 MB).");
        }

        if (RetryDelay < TimeSpan.Zero || MaxRetryAfter < TimeSpan.Zero)
        {
            throw new InvalidOperationException("SpkBulletins bekleme süreleri negatif olamaz.");
        }
    }
}
