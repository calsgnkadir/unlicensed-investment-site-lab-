using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Fraud.Domain.OfficialActions;

namespace Fraud.Collectors.SpkBulletins;

/// <summary>Liste sayfasındaki tek bülten bağlantısı. Numara dosya adından gelir ve PDF'deki başlıkla ayrıca karşılaştırılır.</summary>
public sealed record ListedBulletin(int Year, int Sequence, Uri Url, DateOnly? ListingDate);

/// <summary>Liste sayfası okuma sonucu: bağlantılar ve sayılar. Hiçbir sayı alan adı içermez.</summary>
public sealed record ListingPage(
    IReadOnlyList<ListedBulletin> Bulletins,
    int PdfLinks,
    int ForeignHostLinks,
    int UnparsedNames,
    int OtherYear,
    int DuplicateNumbers,
    int OverlongLinks = 0)
{
    /// <summary>Süre ya da bağlantı sınırı aşıldı: Sayfa okunmamış sayılır, "bülten yok" denmez.</summary>
    public bool LimitExceeded { get; init; }
}

/// <summary>
/// SPK bülten liste sayfasını (HTML) okur. Yalnızca <c>.pdf</c> ile biten ve SPK'nın kendi ana bilgisayarına giden bağlantılar alınır.
/// </summary>
/// <remarks>
/// <para>
/// Dosya adı gevşek okunur: <c>2026-80.pdf</c>, <c>2026-5.docx.pdf</c> ve <c>2026-87-.pdf</c> aynı kalıba uyar
/// (yıl, tire, numara; numaradan sonra rakam gelmemeli). Aşama 0 betiği yalnızca <c>2026-N.pdf</c> biçimini aldığı için
/// 2026/5'i atlamıştı. Numara yalnızca bir ipucudur: Doğru numara PDF'nin ilk sayfasından okunur ve karşılaştırılır.
/// </para>
/// <para>
/// Sayfanın HTML yapısı doğrulanmadı (araştırma belgesi sayfayı yalnızca düz metin olarak gördü). Bu yüzden satır yapısına
/// güvenilmez. Tarih bir satırda bağlantıdan ya hep önce ya hep sonra gelir: Her bağlantı için "sonraki bağlantıya kadar"
/// ve "önceki bağlantıdan beri" olmak üzere iki metin parçasına bakılır. Sayfada hangi tarafta daha çok bağlantının tam olarak
/// bir tarihi varsa yalnızca o taraf kullanılır (eşitlikte "sonra"). Tarihi olmayan ya da birden çok tarihi olan bağlantının
/// liste tarihi boş kalır; tahmin edilmez.
/// </para>
/// </remarks>
public static partial class SpkListingParser
{
    private static readonly Dictionary<string, int> Months = new(StringComparer.Ordinal)
    {
        ["ocak"] = 1, ["subat"] = 2, ["mart"] = 3, ["nisan"] = 4, ["mayis"] = 5, ["haziran"] = 6,
        ["temmuz"] = 7, ["agustos"] = 8, ["eylul"] = 9, ["ekim"] = 10, ["kasim"] = 11, ["aralik"] = 12,
    };

    /// <summary>Bir sayfadaki en çok PDF bağlantısı. Gerçek sayfada yaklaşık 30 bağlantı var.</summary>
    public const int MaxPdfLinks = 2000;

    public static ListingPage Parse(string html, Uri pageUrl, int year, IReadOnlyCollection<string> allowedHosts)
    {
        ArgumentNullException.ThrowIfNull(html);
        ArgumentNullException.ThrowIfNull(pageUrl);
        ArgumentNullException.ThrowIfNull(allowedHosts);

        try
        {
            return ParseCore(html, pageUrl, year, allowedHosts);
        }
        catch (RegexMatchTimeoutException)
        {
            return new ListingPage([], 0, 0, 0, 0, 0) { LimitExceeded = true };
        }
    }

    private static ListingPage ParseCore(string html, Uri pageUrl, int year, IReadOnlyCollection<string> allowedHosts)
    {
        // Take(sınır + 1): Sınır aşılınca gerisi hiç aranmaz.
        var links = PdfHref().Matches(html).Take(MaxPdfLinks + 1).ToList();
        if (links.Count > MaxPdfLinks)
        {
            return new ListingPage([], links.Count, 0, 0, 0, 0) { LimitExceeded = true };
        }

        var after = new DateOnly?[links.Count];
        var before = new DateOnly?[links.Count];
        for (var i = 0; i < links.Count; i++)
        {
            var end = links[i].Index + links[i].Length;
            after[i] = SingleDate(html[end..(i + 1 < links.Count ? links[i + 1].Index : html.Length)]);
            before[i] = SingleDate(html[(i == 0 ? 0 : links[i - 1].Index + links[i - 1].Length)..links[i].Index]);
        }

        var dates = before.Count(d => d is not null) > after.Count(d => d is not null) ? before : after;
        var result = new List<ListedBulletin>();
        var seen = new HashSet<int>();
        int foreign = 0, unparsed = 0, otherYear = 0, duplicates = 0, overlong = 0;

        for (var i = 0; i < links.Count; i++)
        {
            var href = WebUtility.HtmlDecode(links[i].Groups["href"].Value).Trim();
            if (!Uri.TryCreate(pageUrl, href, out var url)
                || url.Scheme != Uri.UriSchemeHttps
                || !url.IsDefaultPort
                || !string.IsNullOrEmpty(url.UserInfo)
                || !allowedHosts.Contains(url.IdnHost.ToLowerInvariant(), StringComparer.Ordinal))
            {
                foreign++;
                continue;
            }

            if (url.AbsoluteUri.Length > SpkBulletin.MaxUrlLength)
            {
                // Sütuna sığmayan tek bağlantı, toplu kayıtta öteki bültenleri de düşürürdü (THREAT_MODEL B2). Sayılır ve atlanır.
                overlong++;
                continue;
            }

            var number = ParseFileNumber(url);
            if (number is not { } n)
            {
                unparsed++;
                continue;
            }

            if (n.Year != year)
            {
                otherYear++;
                continue;
            }

            if (!seen.Add(n.Sequence))
            {
                // Aynı numaraya ikinci bağlantı: İlki tutulur, sayı yazılır. Elle bakılmalı.
                duplicates++;
                continue;
            }

            result.Add(new ListedBulletin(n.Year, n.Sequence, url, dates[i]));
        }

        return new ListingPage(result, links.Count, foreign, unparsed, otherYear, duplicates, overlong);
    }

    /// <summary>Adresin son parçasından (yüzde kodları açılmış) yıl ve numara. Uymazsa <c>null</c>.</summary>
    public static (int Year, int Sequence)? ParseFileNumber(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var name = Uri.UnescapeDataString(url.AbsolutePath[(url.AbsolutePath.LastIndexOf('/') + 1)..]);
        var m = FileName().Match(name);
        if (!m.Success)
        {
            return null;
        }

        var c = CultureInfo.InvariantCulture;
        var seq = int.Parse(m.Groups["n"].Value, c);
        return seq < 1 ? null : (int.Parse(m.Groups["y"].Value, c), seq);
    }

    /// <summary>Metinde tam olarak bir farklı tarih varsa onu döner; hiç yoksa ya da birden fazlaysa <c>null</c>.</summary>
    private static DateOnly? SingleDate(string htmlFragment)
    {
        var text = SpkText.Fold(WebUtility.HtmlDecode(Tag().Replace(htmlFragment, " ")));
        var dates = new HashSet<DateOnly>();
        var c = CultureInfo.InvariantCulture;
        foreach (Match m in NumericDate().Matches(text))
        {
            if (TryDate(m.Groups["y"].Value, m.Groups["m"].Value, m.Groups["d"].Value) is { } d)
            {
                dates.Add(d);
            }
        }

        foreach (Match m in TextDate().Matches(text))
        {
            if (Months.TryGetValue(m.Groups["m"].Value, out var month)
                && TryDate(m.Groups["y"].Value, month.ToString(c), m.Groups["d"].Value) is { } d)
            {
                dates.Add(d);
            }
        }

        return dates.Count == 1 ? dates.Single() : null;
    }

    private static DateOnly? TryDate(string y, string m, string d)
    {
        var c = CultureInfo.InvariantCulture;
        try
        {
            return new DateOnly(int.Parse(y, c), int.Parse(m, c), int.Parse(d, c));
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    // Yalnızca yolu ".pdf" ile biten bağlantılar (sorgu ya da parça olabilir). Tırnak türü serbest.
    [GeneratedRegex("""href\s*=\s*["'](?<href>[^"'<>]+?\.pdf(?:[?#][^"'<>]*)?)["']""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex PdfHref();

    // yıl-numara, sonra rakam olmayan herhangi bir şey, sonunda ".pdf". Örnek: 2026-5.docx.pdf, 2026-87-.pdf
    [GeneratedRegex(@"\A(?<y>20[0-9]{2})-(?<n>[0-9]{1,3})(?![0-9])[^/]*\.pdf\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex FileName();

    [GeneratedRegex("<[^>]*>", RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex Tag();

    [GeneratedRegex(@"(?<![0-9])(?<d>[0-9]{1,2})[./](?<m>[0-9]{1,2})[./](?<y>20[0-9]{2})(?![0-9])", RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex NumericDate();

    [GeneratedRegex(@"(?<![0-9])(?<d>[0-9]{1,2})\s+(?<m>[a-z]+)\s+(?<y>20[0-9]{2})(?![0-9])", RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex TextDate();
}
