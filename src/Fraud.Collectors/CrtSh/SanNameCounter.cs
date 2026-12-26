using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography.X509Certificates;
using Fraud.Collectors.Evaluation;
using Fraud.Domain.Certificates;
using Fraud.Domain.DomainNames;

namespace Fraud.Collectors.CrtSh;

/// <summary>Sayım sonucu. <paramref name="RegistrableDomains"/>: bir ad bile normalleştirilemediyse <c>null</c>.</summary>
public readonly record struct SanCount(CertificateSanStatus Status, int Names = 0, int? RegistrableDomains = null);

/// <summary>
/// Sertifikanın içindeki farklı DNS adlarını sayar. Dışarıya yalnızca durum ve sayı çıkar; adlar bu metodun içinde kalır.
/// </summary>
public static class SanNameCounter
{
    /// <param name="body">Güvenilmez cevap: PEM ya da DER olması beklenir.</param>
    /// <param name="expectedSerial">certificates.serial_number.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "Girdi güvenilmez. İstisna mesajı sertifika içeriği taşıyabilir; dışarı çıkmaz, sonuç 'okunamadı' olur.")]
    public static SanCount Count(ReadOnlySpan<byte> body, string expectedSerial, IDomainNameNormalizer normalizer)
    {
        ArgumentNullException.ThrowIfNull(normalizer);
        try
        {
            // Yalnızca X.509 okur (PFX gibi özel anahtarlı biçimleri açmaz). İmza ve zincir doğrulanmaz: bize gereken yalnızca sayı.
            using var certificate = X509CertificateLoader.LoadCertificate(body);

            // Yanlış sertifikanın sayısı yanlış kenar kurar; bu yüzden seri, sayıdan önce denetlenir.
            if (EvaluationDataLoader.NormalizeSerial(certificate.SerialNumber) != EvaluationDataLoader.NormalizeSerial(expectedSerial))
            {
                return new(CertificateSanStatus.SerialMismatch);
            }

            var names = certificate.Extensions
                .OfType<X509SubjectAlternativeNameExtension>()
                .SelectMany(e => e.EnumerateDnsNames())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // Hiç DNS adı yoksa 0 "az adlı" gibi görünüp kenar kurardı; bilinmiyor sayılır.
            return names.Count > 0
                ? new(CertificateSanStatus.Known, names.Count, CountRegistrable(names, normalizer))
                : new(CertificateSanStatus.Unreadable);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new(CertificateSanStatus.Unreadable);
        }
    }

    /// <summary>Farklı kayıtlı alan adı sayısı. Bir ad çözülemezse eksik bir sayı yerine <c>null</c>.</summary>
    private static int? CountRegistrable(List<string> names, IDomainNameNormalizer normalizer)
    {
        var domains = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (RegistrableDomainOf(name, normalizer) is not { } domain)
            {
                return null; // DNS adı sayısı yine geçerlidir, kaybedilmez
            }

            domains.Add(domain);
        }

        return domains.Count;
    }

    /// <summary>Bir DNS adının kayıtlı alan adı; çözülemezse <c>null</c>. Tam sayı ve yükleyicideki alt sınır aynı kuralı kullanır.</summary>
    public static string? RegistrableDomainOf(string name, IDomainNameNormalizer normalizer)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(normalizer);
        try
        {
            // Normalleştirici "*" etiketini kabul etmez; joker adın kayıtlı alan adı, yıldızsız adınkiyle aynıdır.
            return normalizer.Normalize(name.StartsWith("*.", StringComparison.Ordinal) ? name[2..] : name).Value?.RegistrableDomain;
        }
        catch (ArgumentException)
        {
            return null; // bozuk punycode
        }
    }
}
