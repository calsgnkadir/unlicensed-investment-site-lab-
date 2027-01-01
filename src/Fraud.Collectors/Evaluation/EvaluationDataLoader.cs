using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Fraud.Collectors.CrtSh;
using Fraud.Domain.DomainNames;
using Fraud.Domain.OfficialActions;
using Fraud.Evaluation.Model;
using Fraud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fraud.Collectors.Evaluation;

/// <summary>Yüklenen verinin sayıları. Alan adı yok.</summary>
public sealed record EvaluationLoadCounts(
    int Positives, int Controls, int ControlsRejected, int ControlsOverlappingPositives, int Certificates, int Archives, int DnsRows);

/// <summary>Yüklenen birimler ve gözlemler. Alan adları bu nesneye girmez; yalnızca opak kimlikler.</summary>
public sealed record EvaluationData(IReadOnlyList<Subject> Subjects, IReadOnlyList<Observation> Observations, EvaluationLoadCounts Counts);

/// <summary>
/// Ölçüm verisini veritabanından ve gizli CSV dosyalarından yükler. Alan adları yalnızca burada, bellekte görünür;
/// dışarıya opak kimliklerle çıkar.
/// </summary>
/// <remarks>
/// <para>Pozitifler: official_actions (SPK bülteni). Kayıtlı alan adı başına EN ERKEN karar tarihli bülten
/// kullanılır (KONTROL_GRUBU_YONTEMI.md Bölüm 7).</para>
/// <para>Kontroller: data/private/control altındaki CSV. Başlık:
/// <c>registrable_domain,group,subgroup,cluster,linked_to_positive,first_certificate_at,reference_time</c>.
/// Son üç sütun boş olabilir. Bir pozitifle aynı kayıtlı alan adı elenir (E01).</para>
/// <para>Kümeler: İsteğe bağlı CSV, başlık <c>registrable_domain,cluster</c>. Kümesi olmayan birim kendi kümesidir.</para>
/// <para>Opak kimlik: <c>HMAC-SHA256(anahtar, kayıtlı alan adı)</c>. Anahtar data/private altındadır. Anahtarsız bir özet
/// kullanılsaydı, kimliği gören biri tahmin ettiği adı özetleyip listede olup olmadığını deneyebilirdi.</para>
/// </remarks>
public sealed class EvaluationDataLoader(FraudDbContext db, IDomainNameNormalizer normalizer, byte[] idKey)
{
    /// <summary>
    /// Karar tarihi Türkiye saatiyle (UTC+3) gün başı. Neden: Bülten Türkiye'de yayımlanır; gün başını UTC'de almak
    /// referansı 3 saat geç yapar ve o gece bilinen bir kaydı "karardan önce" sayabilirdi. Erken almak tutucudur.
    /// </summary>
    public static DateTimeOffset DecisionTime(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(3));

    /// <param name="asOf">
    /// Veri kesimi. Verilirse yalnızca o ana kadar bu sisteme girmiş kayıtlar yüklenir: karar, sertifika ve arşivde
    /// <c>observed_at</c>, kontrol üyesinde <c>assigned_at</c>, tam site sayısında <c>san_checked_at</c>, DNS'te <c>queried_at</c>.
    /// Kontrolde hafta (<c>week</c>) kullanılmaz: Bir hafta aylar sonra kurulabilir (2026-W48, 25 Aralık'ta kuruldu).
    /// <c>assigned_at</c>, taahhüt oluştuktan sonra üyeyle aynı veritabanı işleminde yazılır; dışarıdan kanıtı commit'teki taahhüt dosyasıdır.
    /// </param>
    /// <remarks>Sınır: Kesim, silinen ya da eski tarihli <c>observed_at</c> ile elle eklenen satırı fark edemez; veri özeti eder.</remarks>
    public async Task<EvaluationData> LoadAsync(
        string? clustersCsv, TimeSpan archiveDelay, bool prospective, CancellationToken cancellationToken, DateTimeOffset? asOf = null)
    {
        // Kesim yoksa bütün satırlar. Npgsql yalnızca UTC ofsetli zaman kabul eder.
        var cutoff = asOf?.ToUniversalTime() ?? DateTimeOffset.MaxValue.ToUniversalTime();
        var clusters = clustersCsv is null ? new Dictionary<string, string>(StringComparer.Ordinal) : ReadClusters(clustersCsv);

        // 1) Pozitifler.
        var actions = await db.OfficialActions
            .Where(a => a.Source == OfficialActionSource.SpkBulletin && a.ObservedAt <= cutoff)
            .Select(a => new { a.Domain.RegistrableDomain, a.BulletinNumber, a.DecisionDate })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var earliest = actions
            .GroupBy(a => a.RegistrableDomain, StringComparer.Ordinal)
            .Select(g => g.OrderBy(a => a.DecisionDate).ThenBy(a => BulletinNumber.Parse(a.BulletinNumber)).First())
            .ToList();
        var positiveNames = earliest.Select(a => a.RegistrableDomain).ToHashSet(StringComparer.Ordinal);

        // 2) Kontroller: control_members tablosundan (taahhüt edilmiş, kurma komutlarıyla seçilmiş üyeler). CSV yolu kaldırıldı:
        // Tek kaynak, seçimi kayda geçiren tablo ve taahhüttür; elle yazılmış bir liste değerlendirmeye giremez.
        var rejected = 0;
        var overlapping = 0;
        var memberRows = await db.ControlMembers
            .Where(m => m.AssignedAt <= cutoff)
            .Select(m => new { m.Domain.RegistrableDomain, m.Group, m.Frame, m.Week, m.CommitmentId, m.FirstCertificateAt, m.FirstLoggedAt, m.TurkeyLinked })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var g2BelowMinimum = await G2BelowMinimumAsync(cancellationToken).ConfigureAwait(false);
        var controlRows = new List<ControlRow>();
        foreach (var m in memberRows)
        {
            if (positiveNames.Contains(m.RegistrableDomain))
            {
                overlapping++; // E01: sonradan SPK listesine girdi; pozitif olarak sayılır, kontrol olmaz.
                continue;
            }

            // "Pozitife bağlı" (E05) işareti bugün HEP false. Yöntem 7.5 "aynı kümedeyse" der, ama şunlar yazılı değil: kontrol için
            // hangi ana kadarki veri, ağ kenarı var mı, geçmiş test pozitifi de eşik kümesinden kontrol çıkarır mı. Karar gelmeden
            // kural uydurulmaz; raporda "uygulanmadı" diye yazılır.
            controlRows.Add(new ControlRow(
                m.RegistrableDomain, GroupOf(m.Group), FrameOf(m.Frame), false, m.FirstCertificateAt, null, m.Week, m.CommitmentId, m.TurkeyLinked,
                BuildBelowMinimum: m.Group == Fraud.Domain.Control.ControlGroup.G2 && g2BelowMinimum,
                // Yaş sınıfı kontrol kurulumundaki kuralla aynı (AgeClasses). Tarihlerden biri yoksa "yeni" sayılmaz.
                NewAtSelection: m is { Group: Fraud.Domain.Control.ControlGroup.G4b, FirstLoggedAt: { } seen, FirstCertificateAt: { } first }
                    && Fraud.Collectors.Control.AgeClasses.Of(seen, first) == Fraud.Collectors.Control.AgeClass.New));
        }

        // 3) Gözlemler: kayıtlı alan adı → domains satırları.
        var allNames = positiveNames.Concat(controlRows.Select(c => c.Domain)).ToHashSet(StringComparer.Ordinal);
        var domainRows = await db.Domains
            .Where(d => allNames.Contains(d.RegistrableDomain))
            .Select(d => new { d.Id, d.RegistrableDomain })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var nameOfDomainId = domainRows.ToDictionary(d => d.Id, d => d.RegistrableDomain);
        var domainIds = nameOfDomainId.Keys.ToList();

        var certificates = await db.CertificateDomains
            .Where(cd => domainIds.Contains(cd.DomainId) && cd.ObservedAt <= cutoff && cd.Certificate.ObservedAt <= cutoff)
            .Select(cd => new { cd.DomainId, cd.Certificate.IssuerName, cd.Certificate.SerialNumber, cd.Certificate.NotBefore, cd.Certificate.ObservedAt, cd.Certificate.Names, cd.Certificate.SanRegistrableDomainCount, cd.Certificate.SanCheckedAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var archives = await db.ArchiveSnapshots
            .Where(a => domainIds.Contains(a.DomainId) && a.ObservedAt <= cutoff)
            .Select(a => new { a.DomainId, a.CapturedAt, a.ObservedAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var dns = await db.DnsSnapshots
            .Where(s => domainIds.Contains(s.DomainId) && s.QueriedAt <= cutoff)
            .Select(s => new { s.DomainId, s.QueriedAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var observations = new List<Observation>();
        // Value = verilişin kimliği (DECISIONS 2026-11-21): (yayıncı, seri numarası) çifti. Ön sertifika ile son sertifika crt.sh'te
        // iki ayrı kayıttır ama aynı verilişi anlatır; aynı seri ve yayıncıyı taşırlar, patlama sinyali onları bir kez sayar. Aynı
        // sertifika birden çok domains satırına bağlıysa da tek sayılır. Değer özettir: yayıncı metni gözleme girmez.
        // Ayrı site sayısı (DECISIONS 2026-12-25 karar 2 ve 2026-12-26): KnownSiteCount'a bakın. Adların kendisi gözleme girmez.
        // Gelecek sızıntısı yok: Tam sayıyı bugün okuyoruz ama SAN listesi imzalı sertifikanın değişmez parçasıdır; sertifika
        // verildiği gün de aynıydı. Bu yüzden KnownAt sertifikanınki olarak kalır, san_checked_at burada kullanılmaz.
        var siteCountOf = certificates
            .GroupBy(c => IssuanceId(c.IssuerName, c.SerialNumber), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => KnownSiteCount(
                g.Max(c => asOf is null || c.SanCheckedAt <= cutoff ? c.SanRegistrableDomainCount : null),
                // Çözülemeyen ad atlanır: sayı yine alt sınırdır.
                g.SelectMany(c => c.Names).Select(n => SanNameCounter.RegistrableDomainOf(n, normalizer)).OfType<string>()
                    .Distinct(StringComparer.Ordinal).Count()), StringComparer.Ordinal);
        observations.AddRange(certificates.Select(c =>
        {
            var issuance = IssuanceId(c.IssuerName, c.SerialNumber);
            return new Observation(
                IdOf(nameOfDomainId[c.DomainId]), ObservationKinds.Certificate, KnownAtPolicy.Certificate(c.NotBefore, c.ObservedAt, prospective),
                c.ObservedAt, issuance, siteCountOf[issuance]);
        }));
        observations.AddRange(archives.Select(a => new Observation(
            IdOf(nameOfDomainId[a.DomainId]), ObservationKinds.Archive,
            KnownAtPolicy.Archive(a.CapturedAt, a.ObservedAt, archiveDelay, prospective), a.ObservedAt)));
        observations.AddRange(dns.Select(s => new Observation(
            IdOf(nameOfDomainId[s.DomainId]), ObservationKinds.Dns, KnownAtPolicy.Network(s.QueriedAt), s.QueriedAt)));
        // RIPEstat ve InternetDB IP'ye bağlıdır; bir ağ sinyali onları istediğinde DNS cevabı üzerinden eklenir.
        // KnownAt kuralı hazırdır (KnownAtPolicy.Network): geçmiş veri testinde zaten görünmezler.

        var firstCertificate = certificates
            .GroupBy(c => nameOfDomainId[c.DomainId], StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Min(c => c.NotBefore), StringComparer.Ordinal);

        // 4) Birimler.
        var subjects = new List<Subject>();
        foreach (var a in earliest)
        {
            var decided = DecisionTime(a.DecisionDate);
            DateTimeOffset? first = firstCertificate.TryGetValue(a.RegistrableDomain, out var f) ? f : null;
            // Yaş sınıfı: yeni (≤ 365 gün), eski (> 365 gün), bilinmiyor (ilk sertifika karardan sonra ya da hiç yok).
            // İlk sertifikası hiç bilinmeyen pozitif bölmede dışarıda kalır (mentör maddesi 8; kontrolle aynı kural).
            var subgroup = first is { } fc ? Subject.PositiveAge(decided, fc) : Subgroup.PositiveUnknownAge;
            subjects.Add(new Subject(
                IdOf(a.RegistrableDomain), SubjectGroup.Positive, subgroup, decided, BulletinNumber.Parse(a.BulletinNumber),
                ClusterOf(a.RegistrableDomain, clusters), firstCertificateAt: first));
            observations.Add(NameObservation(a.RegistrableDomain));
        }

        // Aynı ad iki kez yazıldıysa ilk satır geçerli (aynı birim iki kez sayılmasın).
        foreach (var c in controlRows.DistinctBy(c => c.Domain, StringComparer.Ordinal))
        {
            DateTimeOffset? first = c.FirstCertificateAt ?? (firstCertificate.TryGetValue(c.Domain, out var f) ? f : null);
            subjects.Add(new Subject(
                IdOf(c.Domain), c.Group, c.Subgroup, c.ReferenceTime, bulletin: null, ClusterOf(c.Domain, clusters), c.Linked, first)
            {
                Week = c.Week,
                CommitmentId = c.CommitmentId,
                TurkeyLinked = c.TurkeyLinked,
                BuildBelowMinimum = c.BuildBelowMinimum,
                NewAtSelection = c.NewAtSelection,
            });
            observations.Add(NameObservation(c.Domain));
        }

        var counts = new EvaluationLoadCounts(earliest.Count, controlRows.Count, rejected, overlapping, certificates.Count, archives.Count, dns.Count);
        return new EvaluationData(subjects, observations, counts);
    }

    /// <summary>
    /// Bir verilişin kimliği: <c>"c-" + SHA-256(yayıncı + "|" + seri)</c> ilk 16 onaltılık karakter. Seri büyük/küçük harf, iki nokta
    /// ve baştaki sıfırlardan bağımsızdır (aynı seri farklı yazılmış olabilir).
    /// </summary>
    public static string IssuanceId(string issuerName, string serialNumber)
    {
        ArgumentNullException.ThrowIfNull(issuerName);
        ArgumentNullException.ThrowIfNull(serialNumber);
        return "c-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(issuerName.Trim() + "|" + NormalizeSerial(serialNumber))))[..16];
    }

    /// <summary>Serinin karşılaştırma biçimi: iki noktasız, küçük harf, baştaki sıfırlar atılmış.</summary>
    public static string NormalizeSerial(string serialNumber)
    {
        ArgumentNullException.ThrowIfNull(serialNumber);
        return serialNumber.Replace(":", string.Empty, StringComparison.Ordinal).Trim().ToLowerInvariant().TrimStart('0');
    }

    /// <summary>
    /// Küme kuralına verilecek ayrı site (kayıtlı alan adı) sayısı. Üç durum:
    /// <list type="number">
    /// <item>Tam sayı var (collect-shared-san): o kullanılır.</item>
    /// <item>Yok ama alt sınır 10'u aşıyor: alt sınır verilir. Gerçek sayı daha da büyüktür, yani "çok siteli" kesindir.</item>
    /// <item>Yok ve alt sınır 10 ya da altı: <c>null</c>, bilinmiyor. "Az siteli" diye varsaymayız.</item>
    /// </list>
    /// </summary>
    /// <param name="exact">Sertifikanın kendisinden okunan sayı.</param>
    /// <param name="lowerBound">crt.sh aramasının döndürdüğü adlardaki ayrı siteler, verilişin bütün satırlarının (ön ve son sertifika)
    /// birleşiminde. Arama yalnızca sorgulanan alan adına uyan adları verir; bu yüzden alt sınırdır.</param>
    public static int? KnownSiteCount(int? exact, int lowerBound) =>
        exact ?? (lowerBound > Fraud.Evaluation.Clustering.PositiveClusters.MaxCertificateSites ? lowerBound : null);

    /// <summary>
    /// Ad gözlemi (Hafta 7): Ad sinyalleri (baseline, marka, numaralı ad) adı yalnızca buradan görür. Zaman taşımaz:
    /// <c>KnownAt = MinValue</c>, yani her görünümde vardır ve gelecek bilgisi değildir. Değer yalnızca bellekte durur;
    /// rapor ve metin çıktıları gözlem değerini basmaz (Kural 4).
    /// </summary>
    private Observation NameObservation(string registrableDomain) =>
        new(IdOf(registrableDomain), ObservationKinds.Name, DateTimeOffset.MinValue, DateTimeOffset.MinValue, registrableDomain);

    /// <summary>
    /// G2 "yeterli örnek yok" kuralı (DECISIONS 2026-11-24): G2 kurulumunda 100'den az üye seçildiyse raporda G2 için oran
    /// verilmez. Kaynak, veritabanındaki kurulum kaydıdır (control_builds.selected), data/private/control altındaki manifest değil.
    /// </summary>
    /// <remarks>
    /// <para>Neden veritabanı: Kurulum kaydı üyelerle AYNI veritabanı işleminde yazılır (ControlStore.SaveAsync). Değerlendirme
    /// üyeleri de buradan okuduğu için, üye varsa kayıt da vardır ve ikisi birbirini tutar. Manifest bu işlemden SONRA ayrı bir
    /// dosyaya yazılır; arada süreç durursa manifest hiç olmayabilir, elle de değiştirilebilir. Manifestteki <c>enough_for_rates</c>
    /// alanı da aynı sayıdan (seçilen üye sayısı) aynı eşikle üretilir; yani iki kaynak aynı şeyi söyler.</para>
    /// <para>Kurulum kaydı yoksa ama G2 üyesi varsa (elle eklenmiş üye) kural "yetersiz" der: Kuralın geçtiği
    /// kanıtlanamıyorsa oran basılmaz (tutucu taraf).</para>
    /// </remarks>
    private async Task<bool> G2BelowMinimumAsync(CancellationToken cancellationToken)
    {
        var sizes = await db.ControlBuilds
            .Where(b => b.Group == Fraud.Domain.Control.ControlGroup.G2)
            .Select(b => b.Selected)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return sizes.Count == 0 || sizes.Any(n => n < Fraud.Collectors.Control.G2WikidataCommands.MinimumForRates);
    }

    /// <summary>Kimlik anahtarı: yoksa 32 rastgele bayt üretilir. Yalnızca data/private altında tutulur.</summary>
    public static byte[] LoadOrCreateKey(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (File.Exists(path))
        {
            return File.ReadAllBytes(path);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(path, key);
        return key;
    }

    /// <summary>Kayıtlı alan adının opak kimliği (ileriye dönük testte taahhüt kayıtlarını birimlere bağlamak için).</summary>
    public string SubjectIdOf(string registrableDomain) => IdOf(registrableDomain);

    private string IdOf(string registrableDomain) =>
        "s-" + Convert.ToHexStringLower(HMACSHA256.HashData(idKey, Encoding.UTF8.GetBytes(registrableDomain)))[..16];

    private string ClusterOf(string registrableDomain, Dictionary<string, string> clusters) =>
        clusters.TryGetValue(registrableDomain, out var label)
            ? "k-" + Convert.ToHexStringLower(HMACSHA256.HashData(idKey, Encoding.UTF8.GetBytes("cluster|" + label)))[..16]
            : IdOf(registrableDomain);

    private string? Normalize(string value) => normalizer.Normalize(value).Value?.RegistrableDomain;

    private Dictionary<string, string> ReadClusters(string path)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var cells in ReadRows(path, "registrable_domain,cluster"))
        {
            if (cells.Length >= 2 && Normalize(cells[0]) is { } name && cells[1].Trim().Length > 0)
            {
                map[name] = cells[1].Trim();
            }
        }

        return map;
    }

    /// <summary>Kontrol grubu → ölçüm grubu. G4a ve G4b ikisi de "rastgele"; G4b'yi çerçevesi (N) ayırır.</summary>
    /// <remarks>
    /// Her grup açıkça yazılır; tanınmayan grup hata verir (DECISIONS 2026-11-24). Eskiden "geri kalan her şey G4" deniyordu:
    /// İleride eklenen yeni bir kontrol grubu sessizce G4'e düşer ve eşik kümesine girerdi. Hata mesajında yalnızca grubun
    /// sayısal değeri var, alan adı yok.
    /// </remarks>
    public static SubjectGroup GroupOf(Fraud.Domain.Control.ControlGroup group) => group switch
    {
        Fraud.Domain.Control.ControlGroup.G1 => SubjectGroup.ControlLicensed,
        Fraud.Domain.Control.ControlGroup.G2 => SubjectGroup.ControlFinanceNews,
        Fraud.Domain.Control.ControlGroup.G3 => SubjectGroup.ControlHardNegative,
        Fraud.Domain.Control.ControlGroup.G4a => SubjectGroup.ControlRandom,
        Fraud.Domain.Control.ControlGroup.G4b => SubjectGroup.ControlRandom,
        Fraud.Domain.Control.ControlGroup.CryptoActive => SubjectGroup.ControlCryptoActive,
        _ => throw new InvalidOperationException(
            "Tanınmayan kontrol grubu (değer " + ((int)group).ToString(CultureInfo.InvariantCulture)
            + "). Ölçüm grubuna eşlemesi EvaluationDataLoader.GroupOf'a açıkça eklenmeden değerlendirmeye giremez."),
    };

    public static Subgroup FrameOf(Fraud.Domain.Control.SamplingFrame? frame) => frame switch
    {
        Fraud.Domain.Control.SamplingFrame.K => Subgroup.FrameTermConditioned,
        Fraud.Domain.Control.SamplingFrame.N => Subgroup.FrameNeutral,
        _ => Subgroup.None,
    };

    /// <summary>Basit CSV: virgülle ayrılmış, tırnaksız. Alan adlarında virgül olmaz. İlk satır beklenen başlık olmalı.</summary>
    private static IEnumerable<string[]> ReadRows(string path, string header)
    {
        using var reader = new StreamReader(path, Encoding.UTF8);
        if (!string.Equals(reader.ReadLine()?.Trim(), header, StringComparison.Ordinal))
        {
            throw new InvalidDataException("CSV başlığı beklenen biçimde değil: " + header);
        }

        while (reader.ReadLine() is { } line)
        {
            if (line.Trim().Length > 0)
            {
                yield return line.Split(',').Select(c => c.Trim()).ToArray();
            }
        }
    }

    private sealed record ControlRow(
        string Domain, SubjectGroup Group, Subgroup Subgroup, bool Linked, DateTimeOffset? FirstCertificateAt, DateTimeOffset? ReferenceTime,
        string? Week, string? CommitmentId, bool? TurkeyLinked, bool BuildBelowMinimum, bool NewAtSelection);
}
