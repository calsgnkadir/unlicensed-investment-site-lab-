using System.Text.Json;
using System.Text.Json.Serialization;
using Fraud.Evaluation.Model;

namespace Fraud.Evaluation;

/// <summary>Test kipleri (ROADMAP Hafta 6, "Üç ayrı sınav").</summary>
public enum EvaluationMode
{
    /// <summary>Geriye dönük test: 2026/20–2026/77 bültenleri. Siteler bültenlerden elle incelendi; raporda "kör test" denmez.</summary>
    Historical = 1,

    /// <summary>Kilitli test: F ile F+120 gün arası. Yalnızca BİR kez çalışır (<see cref="Running.LockedRunGuard"/>).</summary>
    Locked = 2,

    /// <summary>İleriye dönük test: Alarm, karardan önce tarihli taahhütten önce verilmiş olmalı.</summary>
    Prospective = 3,
}

/// <summary>Kontrolün puanlanacağı anın nasıl seçileceği.</summary>
public enum ControlReferencePolicy
{
    /// <summary>
    /// Varsayılan. Referans = ilk sertifika + ayar pozitiflerinin (ilk sertifika → karar) gecikmelerinden tohumlu
    /// çekilmiş bir gecikme. Pozitif ve kontrol ilk sertifikadan aynı dağılımda uzaklıkta puanlanır.
    /// </summary>
    MatchedLag = 1,

    /// <summary>
    /// Referans = ilk sertifika anı. YALNIZCA sızıntıyı göstermek için: "sertifika yaşı" gibi sinyaller bu düzende
    /// etiketi tanım gereği bulur (pozitif karar gününde, kontrol ilk gününde puanlanır).
    /// </summary>
    FirstCertificate = 2,
}

/// <summary>[From, To] bülten aralığı (iki uç dahil).</summary>
public sealed class BulletinRange
{
    public string From { get; set; } = string.Empty;

    public string To { get; set; } = string.Empty;

    public bool Contains(BulletinNumber bulletin) => bulletin.IsBetween(BulletinNumber.Parse(From), BulletinNumber.Parse(To));
}

/// <summary>Sinyal seçimi (Hafta 7). Sinyal nesneleri Fraud.Signals.SignalCatalog'da kurulur; burada yalnızca ad ve parametre.</summary>
public sealed class SignalConfig
{
    /// <summary>Bilinen sinyal adları (Hafta 7). "sum" parçaların ağırlıksız toplamıdır (Fraud.Evaluation.Running.SumSignal).</summary>
    public static readonly IReadOnlySet<string> KnownNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "random", "baseline", "brand", "new-cert-lexicon", "cert-burst", "numbered", "sum",
    };

    /// <summary>Çalıştırılacak sinyal.</summary>
    public string Name { get; set; } = "random";

    public string Seed { get; set; } = "random-2026-11-15";

    /// <summary>"sum" sinyalinin parçaları ve ablasyonun sinyal kümesi.</summary>
    /// <remarks><c>baseline</c> parça olamaz (DECISIONS 2027-01-01): Sekiz kelimesi finans sözlüğünde de var, aynı kelime iki kez
    /// sayılırdı. Tek başına çalışır ve ablasyon tablosunda kıyas satırıdır.</remarks>
    public IReadOnlyList<string> Parts { get; set; } = ["brand", "new-cert-lexicon", "cert-burst"];

    /// <summary>Doğruysa ablasyon: her parça tek başına, hepsinin toplamı ve her biri çıkarılmış toplam ayrı ayrı ölçülür.</summary>
    public bool Ablation { get; set; }

    /// <summary>Yeni sertifika sinyali: ilk sertifika görünüm anından en çok bu kadar gün önce. Sabit varsayılan, ayarlanmadı.</summary>
    public int NewCertificateDays { get; set; } = 28;

    /// <summary>Sertifika patlaması: son kaç günde.</summary>
    public int BurstWindowDays { get; set; } = 30;

    /// <summary>Sertifika patlaması: o pencerede en az kaç farklı sertifika.</summary>
    public int BurstMinCertificates { get; set; } = 5;

    /// <summary>
    /// S1: Yerli marka listesinin (kurallı biçim) SHA-256'sı, dondurma commit'inde sabitlenir. Kilitli ve ileriye dönük kipte liste
    /// dosyadan okunmaz, G1 taahhüdünden yeniden üretilir; özeti bununla aynı değilse çalışma kilitten ÖNCE durur.
    /// <c>signals-brands</c> bu değeri basar. Geçmiş veri testinde zorunlu değil.
    /// </summary>
    public string? DomesticBrandsSha256 { get; set; }

    /// <summary>Seçilen sinyal ya da toplamın parçaları marka sinyalini içeriyor mu.</summary>
    public bool UsesBrand => Name == "brand" || (Name == "sum" && (Parts ?? []).Contains("brand"));

    public void Validate()
    {
        var parts = Parts ?? [];
        var badName = !KnownNames.Contains(Name);
        // "sum", "random" ve "baseline" parça olamaz: toplam iç içe girmesin, sahte sinyal gerçeklerle karışmasın, temel kelime
        // iki kez sayılmasın.
        var badParts = parts.Any(p => !KnownNames.Contains(p) || p is "sum" or "random" or "baseline")
            || parts.Distinct(StringComparer.Ordinal).Count() != parts.Count;
        var needsParts = Name == "sum" || Ablation;
        var badNumbers = NewCertificateDays is < 1 or > 365 || BurstWindowDays is < 1 or > 365 || BurstMinCertificates is < 2 or > 1000;
        var badSha = DomesticBrandsSha256 is not null && !EvaluationConfig.IsSha256(DomesticBrandsSha256);
        if (badName || badParts || (needsParts && parts.Count == 0) || badNumbers || badSha || string.IsNullOrWhiteSpace(Seed))
        {
            throw new InvalidOperationException("Sinyal yapılandırması geçersiz.");
        }
    }
}

/// <summary>Dondurulan değerler. Hepsini <c>eval-threshold</c> basar; elle hesaplanmaz.</summary>
public sealed class FrozenValues
{
    /// <summary>Alarm eşiği. Yuvarlanmaz: Tam double değeri karşılaştırılır.</summary>
    public double? Threshold { get; set; }

    /// <summary>Kuralların özeti (<see cref="Running.FrozenInputs.RulesSha256"/>): sinyal ve bütün parametreler.</summary>
    public string? RulesSha256 { get; set; }

    /// <summary>Ayar birimlerinin veri özeti (veri kesimine kadar gözlenmiş).</summary>
    public string? TuningInputsSha256 { get; set; }

    /// <summary>Kesimdeki öteki birimlerin (geçmiş test pozitifleri, ayara düşmeyen kontroller) veri özeti.</summary>
    public string? OtherInputsSha256 { get; set; }

    public bool IsComplete =>
        Threshold is { } t && double.IsFinite(t) && EvaluationConfig.IsSha256(RulesSha256)
        && EvaluationConfig.IsSha256(TuningInputsSha256) && EvaluationConfig.IsSha256(OtherInputsSha256);
}

/// <summary>
/// Ölçüm yapılandırması. Dosyanın SHA-256'sı kilit kaydına yazılır; kilitli testten sonra değişirse raporda görünür.
/// </summary>
/// <remarks>
/// Varsayılanlar onaylıdır: bölme aralıkları KONTROL_GRUBU_YONTEMI.md 10.1 (karar 1 ve 2); hedef yanlış alarm, bootstrap,
/// taban oran, kontrol referansı ve arşiv payı DECISIONS 2026-11-16. Taban oran ölçülmedi, varsayımdır.
/// </remarks>
public sealed class EvaluationConfig
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        // Sayı olarak yazılmış enum ("7") kabul edilmez; yalnızca tanımlı adlar.
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) },
        // Bilinmeyen alan reddedilir (E7): Yanlış yazılmış bir ayar sessizce varsayılana düşmesin.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>Yapılandırma dosyasının en büyük boyutu (E7). Gerçek dosya 2 KB'tan küçük.</summary>
    public const int MaxFileBytes = 64 * 1024;

    /// <summary>Üst sınırlar (E7): Kilitli testi "kullanan" ama hiç bitmeyen bir çalıştırma olmasın.</summary>
    public const int MaxBootstrapIterations = 20_000;

    public const int MaxLockedWindowDays = 365;

    /// <summary>
    /// Geriye dönük testin son bülteni (DECISIONS 2027-01-01). KODDA sabit: Yapılandırma daha ileri bir bülten yazabilseydi
    /// kilitli testin siteleri geriye dönük kipte, hak harcamadan görülebilirdi.
    /// </summary>
    public static readonly BulletinNumber LastHistoricalBulletin = BulletinNumber.Parse("2026/77");

    /// <summary>10'dan az birimde oran verilmez (ROADMAP Hafta 6). Yapılandırma bu sınırı düşüremez, yalnızca yükseltebilir.</summary>
    public const int LowestMinCountForRates = 10;

    /// <summary>Bölme ve gecikme çekimi için tohum. Seçimden ÖNCE yazılır.</summary>
    public string Seed { get; set; } = "eval-2026-11-15";

    /// <summary>Karar 1: 2026/1–2026/18 ayar verisi.</summary>
    public BulletinRange TuningBulletins { get; set; } = new() { From = "2026/1", To = "2026/18" };

    /// <summary>Karar 1: 2026/20–2026/77 geçmiş veri testi.</summary>
    public BulletinRange HistoricalBulletins { get; set; } = new() { From = "2026/20", To = "2026/77" };

    /// <summary>Dondurma tarihi F (Hafta 8 commit'i). Kilitli test için zorunlu.</summary>
    public DateTimeOffset? FreezeDate { get; set; }

    /// <summary>
    /// Veri kesimi: Eşik ve geçmiş veri testi yalnızca bu ana kadar bu sisteme girmiş (<c>observed_at</c>, kontrol üyesinde
    /// <c>assigned_at</c>) kayıtlarla çalışır. F'den ÖNCE olmalı: Eşik, F'yi belirleyen commit'in içinde yazılıdır, yani veri
    /// ondan önce kesilir. Toplayıcılar sonradan satır eklese de aynı kesim aynı veriyi verir.
    /// </summary>
    public DateTimeOffset? DataCutoff { get; set; }

    /// <summary>Dondurulmuş eşik ve özetler. Kilitli testte zorunlu; varsa geçmiş veri testi de bunlarla çalışır.</summary>
    public FrozenValues? Frozen { get; set; }

    /// <summary>Karar 2: Kilitli test penceresi F'den F + 120 güne kadar (DECISIONS 2027-01-01; önceden 28). Süre sonuca göre uzatılmaz.</summary>
    public int LockedWindowDays { get; set; } = 120;

    /// <summary>Zamanla eşleşmeyen kontrollerde (G1, G2, G4a) ayar payı (7.3 madde 5: %70 / %30).</summary>
    public double ControlTuningShare { get; set; } = 0.70;

    public ControlReferencePolicy ControlReference { get; set; } = ControlReferencePolicy.MatchedLag;

    /// <summary>Eşik, ayar kontrollerinde bu yanlış alarm oranına göre seçilir. %1 (DECISIONS 2026-11-16).</summary>
    public double TargetFalseAlarmRate { get; set; } = 0.01;

    /// <summary>
    /// Eşiğin seçildiği kontrol grupları. YALNIZCA G4 (G4a + G4b, <see cref="SubjectGroup.ControlRandom"/>): DECISIONS.md,
    /// "2026-11-21: Eşik seçimi yalnızca tarafsız kontrollerden". G3 ve Çerçeve K bazı sinyallerde tanım gereği 1 alır; eşiğe
    /// girselerdi sinyali ölçmeden susturabilirlerdi. Alan geriye uyum için duruyor; başka bir değer <see cref="Validate"/>'de reddedilir.
    /// </summary>
    public IReadOnlyList<SubjectGroup> CalibrationGroups { get; set; } = [SubjectGroup.ControlRandom];

    /// <summary>Bootstrap tekrar sayısı. 2000 (DECISIONS 2026-11-16).</summary>
    public int BootstrapIterations { get; set; } = 2000;

    /// <summary>
    /// Taban oran π (yaygınlık). Varsayılan 0,001. ÖLÇÜLMEDİ, VARSAYIMDIR (KONTROL_GRUBU_YONTEMI.md 8.3 örneği).
    /// Gerçek değer ct_candidates ve tarafsız örneklemden ölçülünce değişir.
    /// </summary>
    public double BaseRate { get; set; } = 0.001;

    /// <summary>Günde ilk kez görülen yeni kayıtlı alan adı sayısı (N_tüm). Ölçülmediyse boş; günlük alarm yazılmaz.</summary>
    public double? DailyNewDomains { get; set; }

    /// <summary>Bundan az birimde oran ve aralık verilmez, yalnızca ham sayı (ROADMAP Hafta 6).</summary>
    public int MinCountForRates { get; set; } = 10;

    /// <summary>Wayback kaydı için dizine girme payı (gün). 7 (DECISIONS 2026-11-16).</summary>
    public double ArchiveKnownDelayDays { get; set; } = 7;

    public SignalConfig Signal { get; set; } = new();

    /// <summary>
    /// Bir grubun "veri var mı" oranı pozitiflerinkinden bu kadar farklıysa rapor uyarı verir. "Veri var mı" bilgisi tek
    /// başına etiketi ele verebilir (kontroller için toplayıcılar henüz çalışmıyor).
    /// </summary>
    public double CoverageWarningGap { get; set; } = 0.20;

    /// <summary>
    /// İleriye dönük test: Zaman damgası kuruluşunun (TSA) kök sertifikası, depo köküne göre ya da tam yol (DER veya PEM).
    /// .tsr cevabının imzalayanı bu köke zincirlenmeli (E10). İşletim sisteminin güven deposu kullanılmaz.
    /// </summary>
    public string? TimestampAuthorityRootFile { get; set; }

    /// <summary>
    /// Kilitli test kaydının depo köküne göre yolu. SABİTTİR, yapılandırmadan okunmaz (E1): Başka bir yol yazan
    /// yapılandırma kilitli testi yeni bir dosyada "ilk kez" çalıştıramaz. JSON'da bu alan yazılsa da yok sayılır.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static",
        Justification = "Örnek üyesi bilerek: JSON'daki 'lockFile' alanı bu salt okunur özelliğe eşlenir ve yok sayılır (E1).")]
    public string LockFile => "data/private/evaluation/locked-run.json";

    public TimeSpan LockedWindow => TimeSpan.FromDays(LockedWindowDays);

    public TimeSpan ArchiveKnownDelay => TimeSpan.FromDays(ArchiveKnownDelayDays);

    public static EvaluationConfig Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxFileBytes)
        {
            throw new InvalidOperationException("Yapılandırma dosyası " + MaxFileBytes + " bayttan büyük olamaz.");
        }

        var config = JsonSerializer.Deserialize<EvaluationConfig>(json, JsonOptions)
            ?? throw new InvalidOperationException("Yapılandırma boş.");
        config.Validate();
        return config;
    }

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Signal);
        Signal.Validate();
        _ = BulletinNumber.Parse(TuningBulletins.From);
        if (BulletinNumber.Parse(HistoricalBulletins.To) > LastHistoricalBulletin
            || BulletinNumber.Parse(HistoricalBulletins.From) > BulletinNumber.Parse(HistoricalBulletins.To))
        {
            throw new InvalidOperationException("Geriye dönük testin aralığı " + LastHistoricalBulletin + " bülteninde biter; daha ileri bir bülten yazılamaz.");
        }

        if (BulletinNumber.Parse(TuningBulletins.To) >= BulletinNumber.Parse(HistoricalBulletins.From))
        {
            throw new InvalidOperationException("Ayar bültenleri test bültenlerinden önce bitmeli (zamana göre bölme).");
        }

        if (!(TargetFalseAlarmRate > 0 && TargetFalseAlarmRate < 1) || !(BaseRate > 0 && BaseRate < 1)
            || !(ControlTuningShare > 0 && ControlTuningShare < 1))
        {
            throw new InvalidOperationException("Oranlar 0 ile 1 arasında olmalı.");
        }

        if (BootstrapIterations is < 100 or > MaxBootstrapIterations
            || LockedWindowDays is < 1 or > MaxLockedWindowDays
            || MinCountForRates is < LowestMinCountForRates or > 1000
            || ArchiveKnownDelayDays is < 0 or > 365
            || !(CoverageWarningGap > 0 && CoverageWarningGap < 1)
            || DailyNewDomains is < 0
            || string.IsNullOrWhiteSpace(Seed) || Seed.Length > 200
            || CalibrationGroups is not [SubjectGroup.ControlRandom]
            || !Enum.IsDefined(ControlReference))
        {
            throw new InvalidOperationException("Yapılandırma değerleri geçersiz ya da sınır dışında.");
        }

        if (DataCutoff >= FreezeDate)
        {
            throw new InvalidOperationException("dataCutoff, freezeDate'ten (F) önce olmalı.");
        }

        if (Frozen is null)
        {
            return;
        }

        if (!Frozen.IsComplete || DataCutoff is null || FreezeDate is null)
        {
            throw new InvalidOperationException("frozen bloğu eksik ya da geçersiz: dört değer, dataCutoff ve freezeDate birlikte gerekir.");
        }

        if (!string.Equals(Frozen.RulesSha256, Running.FrozenInputs.RulesSha256(this), StringComparison.Ordinal))
        {
            // Dosyadan okunur okunmaz durur: Sinyal, parametre, F ya da kesim değişmişse eşik artık bu kurallara ait değildir.
            throw new InvalidOperationException("Sinyal ya da parametreler dondurulan kurallarla aynı değil (frozen.rulesSha256).");
        }
    }

    internal static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

    /// <summary>
    /// Kipe özel denetim. Kilitli testte kilit ALINMADAN önce çağrılır (mentör maddesi 5): Yapılandırma hatası tek
    /// çalıştırma hakkını harcamasın.
    /// </summary>
    public void ValidateFor(EvaluationMode mode)
    {
        Validate();
        if (mode == EvaluationMode.Locked && FreezeDate is null)
        {
            throw new InvalidOperationException("Kilitli test için freezeDate (F) gerekli.");
        }

        if (mode == EvaluationMode.Locked && Frozen is null)
        {
            // İleriye dönük testte istenmez: O test eşik hesaplamaz, alarmları taahhüt edilmiş listeden okur.
            throw new InvalidOperationException("Kilitli test için frozen bloğu (eşik ve özetler) gerekli; eval-threshold basar.");
        }

        if (mode == EvaluationMode.Prospective && string.IsNullOrWhiteSpace(TimestampAuthorityRootFile))
        {
            throw new InvalidOperationException("İleriye dönük test için timestampAuthorityRootFile (TSA kök sertifikası) gerekli.");
        }

        // Bilinmeyen sinyal adı ya da geçersiz parametre kilidi harcamadan reddedilir.
        Signal.Validate();
        if (Signal.Ablation && mode != EvaluationMode.Historical)
        {
            // Ablasyon bir keşif aracıdır: Kilitli ya da ileriye dönük testte tek, dondurulmuş sinyal çalışır.
            throw new InvalidOperationException("Ablasyon yalnızca geçmiş veri testinde çalışır.");
        }

        if (mode != EvaluationMode.Historical && Signal.UsesBrand && Signal.DomesticBrandsSha256 is null)
        {
            // S1: Liste sinyal kuralının parçasıdır; dondurulmuş özeti olmadan kilitli test başlamaz.
            throw new InvalidOperationException("Marka sinyali kilitli/ileriye dönük testte signal.domesticBrandsSha256 ister (signals-brands basar).");
        }
    }
}
