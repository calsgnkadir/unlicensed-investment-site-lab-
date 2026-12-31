using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fraud.Evaluation.Clustering;
using Fraud.Evaluation.Model;

namespace Fraud.Evaluation.Running;

/// <summary>
/// Dondurulmuş girdilerin özetleri ve kilitli testin birim listesi.
/// </summary>
/// <remarks>
/// <para>
/// Toplayıcılar dondurmadan sonra da satır ekler. Bu yüzden özet bugünkü veritabanından değil, "veri kesimi anına kadar
/// gözlenmiş" veriden alınır (<c>EvaluationDataLoader.LoadAsync</c>, <c>asOf</c>). Sonradan gelen satır özeti değiştirmez.
/// </para>
/// <para>Özete giren: birimin grubu, bülteni, karar tarihi, ilk sertifikası, taahhüdü; sertifika ve arşiv gözlemlerinin
/// bilinme anı, veriliş kimliği ve kenar kurabilen site sayısı.</para>
/// <para>Özete bilerek girmeyen:</para>
/// <list type="bullet">
/// <item>Alan adı: Kimlik zaten adın anahtarlı özetidir (HMAC). Bu yüzden kimlik anahtarı kaybolursa özet de tutmaz.</item>
/// <item>DNS: Hiçbir sinyal ve eşik kullanmaz.</item>
/// <item><c>observed_at</c>'in kendisi: Yalnızca "kesimden önce mi" sorusunda kullanılır.</item>
/// <item>10'u aşan site sayısı: crt.sh'ten gelen ad listesi yerinde büyüyebilir ve 10'u aşan bir alt sınır üretebilir. "Çok
/// siteli" de "bilinmiyor" da kenar kurmaz, sonuç aynıdır; ikisi özette aynı yazılır.</item>
/// </list>
/// </remarks>
public static class FrozenInputs
{
    /// <summary>
    /// Seçilen birimlerin ve gözlemlerinin SHA-256'sı. Her kayıt bir satırdır, satırlar sıralanır: Veritabanının satır sırası
    /// özeti değiştirmez. Zamanlar UTC tik sayısıdır: Dil ayarı ve saat dilimi yazımı özeti değiştirmez.
    /// </summary>
    public static string Sha256(IEnumerable<Subject> subjects, IEnumerable<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(observations);
        var units = subjects.ToList();
        var ids = units.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var lines = units.Select(UnitLine)
            .Concat(observations
                .Where(o => ids.Contains(o.SubjectId) && o.Kind is (ObservationKinds.Certificate or ObservationKinds.Archive))
                .Select(ObservationLine))
            .Order(StringComparer.Ordinal);
        return Hash(string.Concat(lines.Select(l => l + "\n")));
    }

    /// <summary>
    /// Kural özeti: yapılandırmanın tamamı. Alanlar tek tek sayılmaz; ileride eklenen bir alan da kendiliğinden özete girer.
    /// Yalnızca üç şey dışarıda kalır: dondurma bloğunun kendisi (özet kendini içeremez), TSA kök dosyasının yolu (ileriye dönük
    /// test) ve ablasyon işareti (geçmiş testte aynı kuralların ek tablosu; sinyalin kendisini değiştirmez).
    /// </summary>
    /// <remarks>Sınır: Sinyal KODU değişirse bu özet değişmez. Kodu commit sabitler.</remarks>
    public static string RulesSha256(EvaluationConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var node = JsonSerializer.SerializeToNode(config)!.AsObject();
        node.Remove(nameof(EvaluationConfig.Frozen));
        node.Remove(nameof(EvaluationConfig.TimestampAuthorityRootFile));
        node[nameof(EvaluationConfig.Signal)]!.AsObject().Remove(nameof(SignalConfig.Ablation));
        return Hash(node.ToJsonString());
    }

    /// <summary>
    /// Kilitli testin birimleri: kesim anındaki birimler ve kesimden sonra listeye giren pozitifler.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>Sonradan eklenen KONTROL girmez (KONTROL_GRUBU_YONTEMI.md, değişiklik kaydı 2026-11-20 madde 3).</item>
    /// <item>Kesimdeki birimin ilk sertifikası kesimdeki hâliyle kalır. Yoksa sonradan çekilen eski tarihli bir sertifika gecikme
    /// havuzunu, dolayısıyla bütün kontrol referanslarını kaydırırdı.</item>
    /// <item>Sonradan listeye giren kontrol artık kontrol değildir, pozitif sayılır (yöntem 1.2, E03).</item>
    /// <item>Ayar ya da geçmiş test aralığındaki bir bültenin sonradan yüklenen satırı girmez: O bölümler donmuştur.</item>
    /// </list>
    /// </remarks>
    public static IReadOnlyList<Subject> LockedSubjects(EvaluationConfig config, IReadOnlyList<Subject> atCutoff, IReadOnlyList<Subject> current)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(atCutoff);
        ArgumentNullException.ThrowIfNull(current);
        var frozenPositives = atCutoff.Where(s => s.IsPositive).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var listedNow = current.Where(s => s.IsPositive).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var added = current.Where(s => s.IsPositive && !frozenPositives.Contains(s.Id)
            && !config.TuningBulletins.Contains(s.Bulletin!.Value) && !config.HistoricalBulletins.Contains(s.Bulletin!.Value));
        return [.. atCutoff.Where(s => s.IsPositive || !listedNow.Contains(s.Id)), .. added];
    }

    private static string UnitLine(Subject s) => string.Join('|',
        "u", s.Id, s.Group, s.Subgroup, s.Bulletin?.ToString() ?? "-", Ticks(s.ReferenceTime), Ticks(s.FirstCertificateAt), s.ClusterId,
        s.LinkedToPositive, s.Week ?? "-", s.CommitmentId ?? "-", s.TurkeyLinked?.ToString() ?? "-", s.BuildBelowMinimum);

    private static string ObservationLine(Observation o) => string.Join('|',
        "o", o.SubjectId, o.Kind, Ticks(o.KnownAt), o.Value ?? "-",
        o.SiteCount is { } n && n <= PositiveClusters.MaxCertificateSites ? n.ToString(CultureInfo.InvariantCulture) : "-");

    private static string Ticks(DateTimeOffset? time) => time?.UtcTicks.ToString(CultureInfo.InvariantCulture) ?? "-";

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
