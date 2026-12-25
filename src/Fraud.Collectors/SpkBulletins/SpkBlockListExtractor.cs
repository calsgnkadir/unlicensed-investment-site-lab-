using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;
using Fraud.Collectors.OfficialActions;
using Fraud.Domain.DomainNames;
using Fraud.Domain.OfficialActions;
using Fraud.Infrastructure.DomainNames;

namespace Fraud.Collectors.SpkBulletins;

/// <summary>Aday satırının türü. Yalnızca <see cref="Block"/> içe aktarılabilir; ötekiler insan incelemesi için kaydedilir.</summary>
public enum CandidateKind
{
    /// <summary>Erişim engeli listesindeki adres.</summary>
    Block = 1,

    /// <summary>Listede ama kayıtlı alan adı bir platform (sosyal medya, mağaza, kısaltma). Platformun tamamı engelli değildir.</summary>
    Platform = 2,

    /// <summary>Listede ama ortak barındırma kiracısı. Aşama 0 kuralı: veriye alınmaz.</summary>
    SharedHosting = 3,

    /// <summary>Erişim kararının kaldırılması ya da düzeltilmesi olabilecek bir bölümde geçiyor. Silinmez, elle incelenir.</summary>
    CorrectionSuspect = 4,

    /// <summary>Engel listesinin dışında geçen adres (ör. suç ihbarı tablosu). Pozitif değildir.</summary>
    OutsideList = 5,
}

/// <summary>Bültenden çıkan tek aday. Ham satır saklanmaz: yalnızca normalleştirilmiş ad, sayfa ve madde.</summary>
/// <param name="RegistrableDomain">Kayıtlı alan adı (içe aktarıcının <c>alan_adi</c> sütunu; Aşama 0 kuralı).</param>
/// <param name="ListedHost">Listede geçen ana bilgisayar adı, normalleştirilmiş. Yol ve sorgu bilerek atılır (kullanıcı adı taşıyabilir).</param>
public sealed record BulletinCandidate(
    CandidateKind Kind,
    string RegistrableDomain,
    string ListedHost,
    int Page,
    OfficialActionCategory? Category,
    string Articles);

/// <summary>Bir bültenin okuma sonucu. Bu nesnede alan adı yalnızca <see cref="Candidates"/> içinde bulunur; log ve tabloya gitmez.</summary>
public sealed record BulletinExtraction(
    BulletinHeader? Header,
    IReadOnlyList<BulletinCandidate> Candidates,
    SpkReviewReasons Reasons,
    int BlockLists,
    int UnparsedListLines)
{
    public int BlockCount => Candidates.Count(c => c.Kind == CandidateKind.Block);
}

/// <summary>
/// Bülten metninden erişim engeli listelerini çıkarır. Ağ yok, dosya yok: Girdi sayfa metinleri, çıktı adaylar ve inceleme nedenleri.
/// </summary>
/// <remarks>
/// <para>Adımlar:</para>
/// <list type="number">
/// <item>Sayfa altlığı ve üstlüğü atılır: Her sayfanın ilk ve son birkaç satırında tekrar eden satırlar (SPK adresi, telefon).</item>
/// <item>Satır sonunda bölünmüş adresler birleştirilir (Aşama 0 betiğindeki iki kural).</item>
/// <item>Engel cümlesi aranır: "internet sitelerine erişimin engellenmesi" ve ardından gelen ilk "verilmiştir".
/// Bölüm harfine ya da sayfa numarasına bakılmaz; bunlar bültenden bültene değişiyor.</item>
/// <item>Cümleden sonraki satırlar liste olarak okunur. Yeni bir madde başlığında ya da uzun bir cümlede liste biter.</item>
/// <item>Kategori aynı paragraftan: yalnızca "kripto" geçiyorsa kripto, yalnızca "kaldıraçlı" geçiyorsa kaldıraçlı,
/// ikisi birden ya da hiçbiri geçiyorsa diğer (Aşama 0 kuralı).</item>
/// </list>
/// Her belirsizlik bir <see cref="SpkReviewReasons"/> bayrağı olur. Bu sınıf etiket yazmaz; sonucu insan onaylar.
/// </remarks>
public sealed partial class SpkBlockListExtractor(
    PublicSuffixDomainNormalizer normalizer,
    SharedHostingDetector sharedHosting,
    OfficialActionImportOptions importOptions)
{
    /// <summary>Altlık sayılacak satırların aranacağı bölge: sayfanın ilk ve son bu kadar dolu satırı.</summary>
    private const int FurnitureZone = 5;

    /// <summary>
    /// İş miktarı sınırları (THREAT_MODEL B1). Gerçek bir bültenin çok üstündedir; ölçülmüş değil, seçilmiş sayılardır. Aşılırsa
    /// bülten <see cref="SpkReviewReasons.ExtractionLimit"/> ile incelemeye gider ve HİÇ aday yazılmaz: Kesilmiş bir liste tam sanılabilirdi.
    /// </summary>
    public const int MaxTotalChars = 2_000_000;

    public const int MaxLines = 50_000;

    /// <summary>Tek satırın (birleştirilmiş satır dahil) en fazla uzunluğu.</summary>
    public const int MaxLineChars = 10_000;

    public const int MaxCandidates = 5_000;

    /// <summary>Bir listenin en fazla satırı. Bir bültende bundan uzun liste görülmedi; sonsuz okumaya karşı sınır.</summary>
    private const int MaxListLines = 3000;

    /// <summary>Art arda bu kadar adres olmayan kısa satır gelirse liste bitmiş sayılır.</summary>
    private const int MaxConsecutiveFragments = 3;

    /// <summary>Madde imi karakterleri (Wingdings özel alanı dahil: U+F0A7, U+F0B7, U+F0D8).</summary>
    private const string BulletChars = "•·▪●◦○■□\u2022\uF0A7\uF0B7\uF0D8*>-";

    private static readonly string[] CorrectionWords = ["kaldirilmasina", "kaldirilmasi", "iptal", "duzeltil", "sehven", "geri alin"];

    public BulletinExtraction Extract(IReadOnlyList<string> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        try
        {
            return ExtractCore(pages);
        }
        catch (Exception ex) when (ex is LimitExceededException or RegexMatchTimeoutException)
        {
            return new BulletinExtraction(null, [], SpkReviewReasons.ExtractionLimit, 0, 0);
        }
    }

    private BulletinExtraction ExtractCore(IReadOnlyList<string> pages)
    {
        Limit(pages.Sum(p => (long)p.Length), MaxTotalChars);
        var reasons = SpkReviewReasons.None;

        var header = pages.Count > 0 ? SpkText.ReadHeader(pages[0]) : null;
        if (header is null)
        {
            reasons |= SpkReviewReasons.HeaderUnreadable;
        }

        if (pages.Count == 0 || pages.All(p => string.IsNullOrWhiteSpace(p)))
        {
            return new BulletinExtraction(header, [], reasons | SpkReviewReasons.NoText, 0, 0);
        }

        if (pages.Any(p => string.IsNullOrWhiteSpace(p)))
        {
            // Bir sayfada metin yok: Taranmış görüntü olabilir. OCR yapılmaz, elle bakılır.
            reasons |= SpkReviewReasons.NoText;
        }

        var lines = JoinSplitAddresses(RemovePageFurniture(pages));
        var folded = lines.Select(l => SpkText.Fold(l.Text)).ToList();
        var flat = string.Join('\n', folded);
        var lineStarts = LineStarts(folded);

        var candidates = new List<BulletinCandidate>();
        var insideList = new bool[lines.Count];
        var blockLists = 0;
        var unparsed = 0;

        var lastEnd = -1;
        var nextUnread = 0; // bir liste satırı yalnızca bir kez okunur
        foreach (Match trigger in BlockSentence().Matches(flat))
        {
            // Cümle: engel ifadesinden önceki son noktadan (ya da daha yakınsa madde başlığından, ör. "c)") sonraki ilk
            // "verilmiştir" sözcüğünün sonuna kadar. Önceki karara taşmaz: "kripto" ya da "iptal" gibi bir sözcük başka bir
            // karardan gelmesin diye kategori ve düzeltme bu cümleden okunur. Tablo hücreleri noktasız bittiği için başlık da sınırdır.
            var triggerLineIndex = LineOf(lineStarts, trigger.Index);
            var sentenceStart = Math.Max(
                Math.Max(flat.LastIndexOf('.', trigger.Index, Math.Min(trigger.Index + 1, 1000)) + 1, Math.Max(0, trigger.Index - 1000)),
                lineStarts[HeadingAtOrBefore(lines, triggerLineIndex)]);
            // En çok 800 karakter ileriye bakılır: Bütün metni her engel ifadesi için yeniden taramak karesel olurdu.
            var end = flat.IndexOf("verilmistir", trigger.Index, Math.Min(flat.Length - trigger.Index, 800 + "verilmistir".Length), StringComparison.Ordinal);
            var complete = end >= 0;
            var sentence = complete ? flat[sentenceStart..(end + "verilmistir".Length)] : flat[sentenceStart..Math.Min(flat.Length, trigger.Index + 200)];

            // Yalnızca internet sitesi kararları. "Sosyal medya hesaplarına erişimin engellenmesi" (101/3) liste getirmez, aday değildir.
            if (!InternetSite().IsMatch(sentence))
            {
                continue;
            }

            if (!complete)
            {
                reasons |= SpkReviewReasons.TriggerWithoutList;
                continue;
            }

            if (end == lastEnd)
            {
                continue; // aynı cümlede ikinci "erişimin engellenmesi": liste bir kez okunur
            }

            lastEnd = end;
            var triggerLine = triggerLineIndex;
            var endLine = LineOf(lineStarts, end);

            // Cümlede kaldırma ya da düzeltme sözcüğü varsa bu liste engel değil "düzeltme şüphesi" olarak yazılır.
            var kind = ContainsAny(sentence, CorrectionWords) ? CandidateKind.CorrectionSuspect : CandidateKind.Block;
            if (kind == CandidateKind.CorrectionSuspect)
            {
                reasons |= SpkReviewReasons.CorrectionWording;
            }

            var category = CategoryOf(sentence);
            var articles = ArticlesOf(sentence);
            var before = candidates.Count;
            if (endLine + 1 < nextUnread)
            {
                // Bu cümle önceki listenin okunan satırları içinde kaldı: Satırların hangi karara ait olduğu belirsiz, elle bakılsın.
                reasons |= SpkReviewReasons.TriggerWithoutList;
            }

            var (lastLine, fragments) = ReadList(lines, Math.Max(endLine + 1, nextUnread), kind, category, articles, candidates);
            nextUnread = Math.Max(nextUnread, lastLine + 1);
            for (var i = triggerLine; i <= lastLine && i < insideList.Length; i++)
            {
                insideList[i] = true;
            }

            unparsed += fragments;
            if (candidates.Count == before)
            {
                reasons |= SpkReviewReasons.TriggerWithoutList;
            }
            else
            {
                blockLists++;
            }
        }

        // Engel cümlesi olmadan geçen düzeltme ifadesi de işaretlenir (adres çıkarılmaz, yalnızca bayrak).
        if (CorrectionSentence().IsMatch(flat))
        {
            reasons |= SpkReviewReasons.CorrectionWording;
        }

        if (unparsed > 0)
        {
            reasons |= SpkReviewReasons.UnparsedListLines;
        }

        // Liste dışındaki resmi olmayan adresler: pozitif değil, ama sessizce de atılmaz.
        for (var i = 0; i < lines.Count; i++)
        {
            if (insideList[i])
            {
                continue;
            }

            foreach (var domain in Addresses(lines[i].Text))
            {
                Limit(candidates.Count + 1, MaxCandidates);
                candidates.Add(new BulletinCandidate(CandidateKind.OutsideList, domain.RegistrableDomain, domain.Host, lines[i].Page, null, string.Empty));
                reasons |= SpkReviewReasons.OutsideAddresses;
            }
        }

        return new BulletinExtraction(header, Deduplicate(candidates), reasons, blockLists, unparsed);
    }

    /// <summary>
    /// Engel cümlesinden sonraki satırları liste olarak okur. Dönüş: listenin son satırı ve adres olmayan kısa satır sayısı.
    /// </summary>
    private (int LastLine, int Fragments) ReadList(
        List<PageLine> lines, int start, CandidateKind kind, OfficialActionCategory category, string articles, List<BulletinCandidate> output)
    {
        var fragments = 0;
        var consecutive = 0;
        var last = start - 1;
        for (var i = start; i < lines.Count; i++)
        {
            Limit(i - start + 1, MaxListLines);
            var raw = lines[i].Text.TrimStart();
            var bulleted = raw.Length > 0 && BulletChars.Contains(raw[0]);
            var text = StripBullet(raw);
            if (text.Length == 0)
            {
                continue;
            }

            var found = AddressMatches(text).ToList();
            if (found.Count > 0)
            {
                consecutive = 0;
                last = i;
                foreach (var domain in found.Where(f => f.Domain is not null).Select(f => f.Domain!))
                {
                    Limit(output.Count + 1, MaxCandidates);
                    output.Add(new BulletinCandidate(KindFor(domain, kind), domain.RegistrableDomain, domain.Host, lines[i].Page, category, articles));
                }

                // Adresin yanında başka sözcükler de varsa (tablo satırı gibi) elle bakılsın.
                if (Remainder(text, found).Length > 3)
                {
                    fragments++;
                }

                continue;
            }

            // Madde imli ama adres olmayan satır (ör. "... adlı sosyal medya hesabı") listenin parçasıdır: liste sürer, elle bakılır.
            // İmsiz uzun cümle ya da yeni madde başlığı listeyi bitirir.
            if (IsHeading(text) || (!bulleted && WordCount(text) >= 5) || ++consecutive > MaxConsecutiveFragments)
            {
                break;
            }

            fragments++;
        }

        return (last, fragments);
    }

    private CandidateKind KindFor(NormalizedDomain domain, CandidateKind listKind)
    {
        if (listKind != CandidateKind.Block)
        {
            return listKind;
        }

        if (importOptions.PlatformDomains.Contains(domain.RegistrableDomain, StringComparer.Ordinal))
        {
            return CandidateKind.Platform;
        }

        return sharedHosting.IsSharedHostingTenant(domain) ? CandidateKind.SharedHosting : CandidateKind.Block;
    }

    /// <summary>Satırdaki resmi olmayan adresler (normalleştirilmiş). Resmi adresler (gov.tr, KAP) atılır.</summary>
    private IEnumerable<NormalizedDomain> Addresses(string line) =>
        AddressMatches(line).Where(f => f.Domain is not null).Select(f => f.Domain!);

    /// <summary>
    /// Satırdaki adres benzeri parçalar. <c>Domain</c> boşsa parça resmi bir adrestir (sayılır ama aday olmaz).
    /// Ad, e-posta adresinin parçasıysa ya da son etiketi Public Suffix List'te yoksa (ör. "Ltd.Şti", tarih) parça hiç dönmez.
    /// </summary>
    private IEnumerable<(Match Match, NormalizedDomain? Domain)> AddressMatches(string line)
    {
        foreach (Match m in Address().Matches(line))
        {
            var after = m.Index + m.Length;
            if (after < line.Length && line[after] == '@')
            {
                continue; // e-posta adresinin kullanıcı kısmı
            }

            var host = DotVariant().Replace(m.Groups["host"].Value, ".");
            var result = normalizer.Normalize(host);
            if (!result.IsSuccess || !normalizer.IsKnownTopLevelLabel(result.Value!.Host))
            {
                continue;
            }

            // "Eskişehir Yolu 8.Km" gibi adres metni: Şeması, "www." öneki ve yolu olmayan, sol etiketi yalnızca rakam olan
            // iki etiketli yazı alan adı sayılmaz. Şemalı ya da "www." ile yazılmış rakamlı adlar yine alınır.
            if (!m.Groups["scheme"].Success && !m.Groups["path"].Success && !host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                && result.Value!.Subdomain is null && result.Value.RegistrableDomain.Split('.')[0].All(char.IsAsciiDigit))
            {
                continue;
            }

            var domain = result.Value!;
            yield return (m, IsOfficial(domain) ? null : domain);
        }
    }

    private static bool IsOfficial(NormalizedDomain d) =>
        d.PublicSuffix == "gov.tr" || d.RegistrableDomain.EndsWith(".gov.tr", StringComparison.Ordinal)
        || d.RegistrableDomain == "kap.org.tr";

    private static string Remainder(string text, List<(Match Match, NormalizedDomain? Domain)> found)
    {
        var rest = text;
        foreach (var (m, _) in found.OrderByDescending(f => f.Match.Index))
        {
            rest = rest.Remove(m.Index, m.Length);
        }

        return rest.Trim(' ', ',', ';', '.', ':', '-', '(', ')', '[', ']');
    }

    /// <summary>
    /// Sayfa altlığı ve üstlüğü: Sayfanın ilk ya da son <see cref="FurnitureZone"/> dolu satırında olan ve sayfaların en az
    /// yarısında tekrar eden satırlar. Yalnızca bu bölgeye bakılır, çünkü "karar verilmiştir." gibi metin satırları da
    /// sayfalarda tekrar eder ve onlar atılmamalı. Yalnızca rakamdan (sayfa numarası) ya da alt çizgiden oluşan satırlar da atılır.
    /// </summary>
    private static List<PageLine> RemovePageFurniture(IReadOnlyList<string> pages)
    {
        var split = pages.Select(p => SpkText.Clean(p).Split('\n').Select(l => l.Trim()).ToList()).ToList();
        var zoneCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var page in split)
        {
            var nonEmpty = page.Where(l => l.Length > 0).ToList();
            var zone = nonEmpty.Take(FurnitureZone).Concat(nonEmpty.TakeLast(FurnitureZone)).ToHashSet(StringComparer.Ordinal);
            foreach (var line in zone)
            {
                zoneCounts[line] = zoneCounts.GetValueOrDefault(line) + 1;
            }
        }

        var threshold = Math.Max(2, (pages.Count + 1) / 2);
        var furniture = pages.Count >= 2
            ? zoneCounts.Where(kv => kv.Value >= threshold).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal)
            : [];

        var result = new List<PageLine>();
        for (var p = 0; p < split.Count; p++)
        {
            foreach (var line in split[p])
            {
                if (furniture.Contains(line) || PageNumberOrRule().IsMatch(line))
                {
                    continue;
                }

                Limit(line.Length, MaxLineChars);
                Limit(result.Count + 1, MaxLines);
                result.Add(new PageLine(p + 1, line));
            }
        }

        return result;
    }

    /// <summary>
    /// Satır sonunda bölünmüş adresi birleştirir (Aşama 0 betiğindeki kurallar):
    /// "ornek-" + "yatirim.example" (satır tireyle bitiyor, sonraki ilk parçada nokta var) ve
    /// "ornek." + "example" (satır noktayla bitiyor, sonraki parça küçük harfli bir genel sonek).
    /// Başka satır sonlarına dokunulmaz.
    /// </summary>
    private List<PageLine> JoinSplitAddresses(List<PageLine> lines)
    {
        var result = new List<PageLine>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            // Parçalar tek bir StringBuilder'da toplanır: Her adımda bütün satırı kopyalamak karesel olurdu. Karar için yalnızca
            // satırın son sözcüğü (tail) gerekir; birleşen satırın uzunluğu ayrıca sınırlıdır.
            var first = lines[i];
            var tail = LastWord(first.Text);
            StringBuilder? joined = null;
            while (i + 1 < lines.Count && ShouldJoin(tail, lines[i + 1].Text))
            {
                var next = lines[++i].Text;
                joined ??= new StringBuilder(first.Text);
                joined.Append(next);
                Limit(joined.Length, MaxLineChars);
                tail = next.Contains(' ', StringComparison.Ordinal) ? LastWord(next) : tail + next;
            }

            result.Add(joined is null ? first : first with { Text = joined.ToString() });
        }

        return result;
    }

    private static string LastWord(string line) => line[(line.LastIndexOf(' ') + 1)..];

    private static void Limit(long value, long max)
    {
        if (value > max)
        {
            throw new LimitExceededException();
        }
    }

    private bool ShouldJoin(string tail, string next)
    {
        var head = next.Split(' ', 2)[0];
        if (tail.Length < 2 || head.Length == 0)
        {
            return false;
        }

        if (tail[^1] == '-' && char.IsLetterOrDigit(tail[^2]) && DotInside().IsMatch(head))
        {
            return true;
        }

        var core = head.TrimEnd('.', ',', ';', ':', ')', ']', '}');
        return tail[^1] == '.' && char.IsLetterOrDigit(tail[^2]) && tail.Any(char.IsLetter)
               && core.Length > 0 && core.All(c => c is >= 'a' and <= 'z' || c == '.')
               && IsPublicSuffix(core);
    }

    private bool IsPublicSuffix(string candidate)
    {
        var probe = normalizer.Normalize("x." + candidate);
        return probe.IsSuccess && probe.Value!.PublicSuffix == candidate && normalizer.IsKnownTopLevelLabel(candidate);
    }

    /// <summary>Tetik satırından geriye en çok 15 satır içinde son madde başlığı; yoksa 0 (sınır koymaz).</summary>
    private static int HeadingAtOrBefore(List<PageLine> lines, int line)
    {
        for (var i = line; i >= Math.Max(0, line - 15); i--)
        {
            if (IsHeading(lines[i].Text))
            {
                return i;
            }
        }

        return 0;
    }

    private static OfficialActionCategory CategoryOf(string foldedSentence)
    {
        var crypto = foldedSentence.Contains("kripto", StringComparison.Ordinal);
        var leveraged = foldedSentence.Contains("kaldiracli", StringComparison.Ordinal);
        return (crypto, leveraged) switch
        {
            (true, false) => OfficialActionCategory.Crypto,
            (false, true) => OfficialActionCategory.Leveraged,
            _ => OfficialActionCategory.Other,
        };
    }

    private static string ArticlesOf(string foldedSentence) =>
        string.Join(';', Article().Matches(foldedSentence).Select(m => m.Groups["a"].Value.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant()).Distinct());

    private static bool ContainsAny(string text, string[] words) => words.Any(w => text.Contains(w, StringComparison.Ordinal));

    private static string StripBullet(string line) => BulletPrefix().Replace(line, string.Empty).Trim();

    private static bool IsHeading(string line) => Heading().IsMatch(line.TrimStart());

    private static int WordCount(string line) => line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    private static int[] LineStarts(List<string> lines)
    {
        var starts = new int[lines.Count + 1];
        for (var i = 0; i < lines.Count; i++)
        {
            starts[i + 1] = starts[i] + lines[i].Length + 1;
        }

        return starts;
    }

    private static int LineOf(int[] starts, int offset)
    {
        var i = Array.BinarySearch(starts, offset);
        return i >= 0 ? i : ~i - 1;
    }

    /// <summary>Aynı tür ve aynı kayıtlı alan adı bir kez yazılır (ilk geçtiği sayfa). Bülten başına anahtar budur.</summary>
    private static List<BulletinCandidate> Deduplicate(List<BulletinCandidate> candidates) =>
        candidates.GroupBy(c => (c.Kind, c.RegistrableDomain)).Select(g => g.First()).ToList();

    private sealed record PageLine(int Page, string Text);

    /// <summary>Yalnızca bu sınıfın içinde: Sınır aşımında okumayı bırakıp <see cref="Extract"/>'a döner.</summary>
    [SuppressMessage("Design", "CA1064:Exceptions should be public", Justification = "Sınıfın dışına çıkmaz; Extract yakalar.")]
    [SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Mesaj ve iç istisna kullanılmaz.")]
    private sealed class LimitExceededException : Exception;

    // Folded metinde "erişimin engellenmesi". Cümlede ayrıca "internet site" geçmeli (bkz. Extract). Satır sonu boşluk sayılır.
    [GeneratedRegex(@"erisimin\s+engellenmesi", RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex BlockSentence();

    [GeneratedRegex(@"internet\s+site", RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex InternetSite();

    // Engel cümlesi dışında "erişim" ile kaldırma/düzeltme sözcüğü aynı cümlede (nokta görmeden en çok 300 karakter).
    [GeneratedRegex(@"erisim[^.]{0,300}(?:kaldirilmasina|iptal|duzeltil|sehven|geri alin)|(?:kaldirilmasina|iptal|duzeltil|sehven|geri alin)[^.]{0,300}erisim(?:in|e)?\s+engel", RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex CorrectionSentence();

    // Kanun maddesi: "99/3 maddesi", "99/a maddesinin" (folded).
    [GeneratedRegex(@"(?<![0-9/])(?<a>[0-9]{2,3}\s*/\s*(?:[0-9]{1,2}|a))\s+madde", RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex Article();

    // Yeni madde başlığı: "a) ...", "3. ...", "C. ...", "IV. ...". Liste burada biter.
    [GeneratedRegex(@"\A(?:[a-zçğıöşü]\)|\(?[0-9]{1,2}[.)]\s+\p{L}|[A-ZÇĞİÖŞÜ]\.\s+\p{L}|[IVX]{1,5}\.\s+\p{L})", RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex Heading();

    // Madde imleri: •, ▪, ●, ◦, ○, ■, -, *, Wingdings özel alanı (U+F0A7, U+F0B7, U+F0D8) ve "1." gibi sıra numarası.
    [GeneratedRegex(@"\A(?:[\s•·▪●◦○■□\u2022\uF0A7\uF0B7\uF0D8*>-]+|\(?[0-9]{1,3}[.)-]\s+)+", RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex BulletPrefix();

    [GeneratedRegex(@"\A(?:[0-9]{1,4}|_{3,}|-{5,})\z", RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex PageNumberOrRule();

    [GeneratedRegex(@"[\p{L}\p{N}](?:\.|\[\.\])[\p{L}\p{N}]", RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex DotInside();

    [GeneratedRegex(@"\[\.\]|\(\.\)|\[dot\]|\(dot\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex DotVariant();

    // Adres: isteğe bağlı şema (hxxp dahil), en az iki etiketli ad, isteğe bağlı port ve yol. "@" öncesi ya da sonrası olamaz.
    [GeneratedRegex("""(?<![\p{L}\p{N}@._/-])(?<scheme>h(?:tt|xx)ps?(?::|\[:\])//)?(?<host>[\p{L}\p{N}](?:[\p{L}\p{N}-]{0,61}[\p{L}\p{N}])?(?:(?:\.|\[\.\]|\(\.\))[\p{L}\p{N}](?:[\p{L}\p{N}-]{0,61}[\p{L}\p{N}])?)+)(?::[0-9]{1,5})?(?<path>[/?#][^\s<>"']*)?""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex Address();
}
