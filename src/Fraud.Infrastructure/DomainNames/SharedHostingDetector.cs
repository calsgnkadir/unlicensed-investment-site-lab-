using Fraud.Domain.DomainNames;

namespace Fraud.Infrastructure.DomainNames;

/// <summary>
/// Ortak barındırma alt alanını tanır: Ad, Public Suffix List'in özel (PRIVATE) bölümündeki bir soneğin altındaysa
/// (ör. bir blog ya da site kurucu servisinin kiracısı) <c>true</c>.
/// </summary>
/// <remarks>
/// Neden: Normalleştirici özel bölümü de kullanır, yani böyle bir kiracının "kayıtlı alan adı" kiracının kendisidir.
/// Platform listesi kayıtlı alan adına baktığı için kiracıyı yakalayamaz. Aşama 0 kuralı (DECISIONS 2026-11-12):
/// "Ortak barındırma alanındaki tek bir alt alan adı veriye alınmadı." Ad bir kez tam listeyle, bir kez yalnızca ICANN
/// bölümüyle indirgenir; kayıtlı alan adları farklıysa ad bir kiracıdır. Kontrol grubu E06 elemesiyle aynı yöntem.
/// </remarks>
public sealed class SharedHostingDetector
{
    private static readonly Lazy<SharedHostingDetector> LazyDefault = new(() => new SharedHostingDetector());

    private readonly PublicSuffixDomainNormalizer _icannOnly;

    /// <summary>Gömülü listenin ICANN bölümüyle kurar.</summary>
    public SharedHostingDetector()
        : this(PublicSuffixDomainNormalizer.IcannOnly())
    {
    }

    /// <param name="icannOnly">Yalnızca ICANN bölümüyle kurulmuş normalleştirici (testlerde uydurma bir listeyle).</param>
    public SharedHostingDetector(PublicSuffixDomainNormalizer icannOnly)
    {
        _icannOnly = icannOnly ?? throw new ArgumentNullException(nameof(icannOnly));
    }

    /// <summary>Gömülü listeyle kurulan tek örnek (liste bir kez okunur).</summary>
    public static SharedHostingDetector Default => LazyDefault.Value;

    public bool IsSharedHostingTenant(NormalizedDomain domain)
    {
        ArgumentNullException.ThrowIfNull(domain);
        var icann = _icannOnly.Normalize(domain.Host);
        return icann.IsSuccess && !string.Equals(icann.Value!.RegistrableDomain, domain.RegistrableDomain, StringComparison.Ordinal);
    }
}
