namespace Fraud.Collectors.OfficialActions;

public sealed class OfficialActionImportOptions
{
    public const string SectionName = "OfficialActionImport";

    /// <summary>
    /// CSV dosyasının yolu. Göreli yol, programın çalıştığı klasöre göre çözülür.
    /// Dosya gizli veridir; yalnızca <c>data/private/</c> altında durur.
    /// </summary>
    public string FilePath { get; set; } = "data/private/phase0/engellenenler.csv";

    public string Delimiter { get; set; } = ",";

    /// <summary>
    /// Kaynak bağlantısının izin verilen ana bilgisayarları. Bağlantı bu adlardan biri
    /// ya da onların alt alan adı olmalıdır.
    /// </summary>
    public IList<string> AllowedSourceHosts { get; } = ["spk.gov.tr"];

    /// <summary>
    /// Kayıtlı alan adı bu listede olan satırlar reddedilir. Bültenlerde sosyal medya hesapları, uygulama mağazası sayfaları,
    /// kısaltılmış bağlantılar ve ortak barındırma sayfaları da geçer; bunlar "engellenen alan adı" olarak kaydedilirse
    /// platformun tamamı yanlışlıkla etiketlenmiş olur (DECISIONS 2026-11-12, ayrıntı kuralları). Bu satırlar elle ayrılmalıdır.
    /// Yapılandırmadan gelen değerler bu listeye eklenir.
    /// </summary>
    /// <remarks>
    /// Liste kayıtlı alan adına bakar. Public Suffix List'in özel bölümündeki barındırma sonekleri (ör. bir blog servisinin
    /// kiracıları) burada değildir; onları <c>SharedHostingDetector</c> yakalar. Buradaki barındırma adları o listede olmayanlardır.
    /// </remarks>
    public IList<string> PlatformDomains { get; } =
    [
        // Sosyal medya ve mesajlaşma
        "t.me",
        "telegram.me",
        "telegram.org",
        "telegram.dog",
        "instagram.com",
        "facebook.com",
        "fb.com",
        "fb.me",
        "x.com",
        "twitter.com",
        "youtube.com",
        "youtu.be",
        "tiktok.com",
        "whatsapp.com",
        "wa.me",
        "linkedin.com",
        "lnkd.in",
        "discord.com",
        "discord.gg",
        "threads.net",
        "reddit.com",
        "snapchat.com",
        "pinterest.com",
        "vk.com",
        "medium.com",
        "linktr.ee",

        // Uygulama mağazaları (tek uygulama sayfası mağazanın engellendiği anlamına gelmez)
        "apple.com",
        "google.com",

        // Kısaltma servisleri
        "bit.ly",
        "bitly.com",
        "tinyurl.com",
        "cutt.ly",
        "goo.gl",
        "t.co",
        "is.gd",
        "v.gd",
        "rb.gy",
        "shorturl.at",
        "ow.ly",
        "buff.ly",
        "tiny.cc",
        "s.id",
        "t.ly",
        "rebrand.ly",

        // Ortak barındırma (Public Suffix List'te olmayanlar)
        "wordpress.com",
        "weebly.com",
        "glitch.me",
        "000webhostapp.com",
        "tilda.ws",
        "godaddysites.com",
        "jimdosite.com",
        "site123.me",
        "mystrikingly.com",
    ];
}
