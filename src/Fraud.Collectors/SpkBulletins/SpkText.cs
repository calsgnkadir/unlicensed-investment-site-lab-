using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Fraud.Collectors.SpkBulletins;

/// <summary>Bülten metni için küçük metin yardımcıları: temizleme, Türkçe katlama, başlık okuma.</summary>
public static partial class SpkText
{
    /// <summary>
    /// Güvenilmez metinde çalışan her düzenli ifadenin süre sınırı (2 sn). Bazı kalıplar düşmanca girdide karesel çalışır
    /// (THREAT_MODEL B1). Süre dolunca <see cref="RegexMatchTimeoutException"/> atılır; çağıran bunu "okunamadı" sayar.
    /// </summary>
    internal const int RegexTimeoutMs = 2000;

    /// <summary>
    /// PDF'den gelen metni sadeleştirir: NFKC, görünmez karakterler atılır, tire türleri düz tireye çevrilir,
    /// satır sonları <c>\n</c> olur, kontrol karakterleri boşluğa döner.
    /// </summary>
    /// <remarks>
    /// U+00AD (yumuşak tire) de tireye çevrilir: Bazı yazı tipleri adresin içindeki düz tireyi bu kodla verir
    /// (Aşama 0 betiğindeki kural). Atılsaydı "ornek-yatirim" "ornekyatirim" olurdu.
    /// </remarks>
    public static string Clean(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var normalized = text.Normalize(NormalizationForm.FormKC).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            switch (c)
            {
                case '\u200B' or '\u200C' or '\u200D' or '\u2060' or '\uFEFF':
                    break;
                case '\u00AD' or (>= '\u2010' and <= '\u2015') or '\u2212':
                    sb.Append('-');
                    break;
                case '\n':
                    sb.Append('\n');
                    break;
                default:
                    sb.Append(char.IsControl(c) || char.IsWhiteSpace(c) ? ' ' : c);
                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Türkçe büyük/küçük harfe doğru küçültür ve ASCII'ye indirir. Her karakter tek karaktere döner; bu yüzden katlanmış
    /// metindeki bir konum, özgün metinde de aynı konumdur (cümle konumundan satır bulmak için gerekli).
    /// </summary>
    public static string Fold(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                span[i] = source[i] switch
                {
                    'İ' or 'I' or 'ı' or 'î' or 'Î' => 'i',
                    'Ş' or 'ş' => 's',
                    'Ğ' or 'ğ' => 'g',
                    'Ü' or 'ü' or 'û' or 'Û' => 'u',
                    'Ö' or 'ö' => 'o',
                    'Ç' or 'ç' => 'c',
                    'Â' or 'â' => 'a',
                    var c => char.ToLowerInvariant(c),
                };
            }
        });
    }

    /// <summary>
    /// İlk sayfadaki "BÜLTENİ" sözcüğünden hemen sonra gelen <c>YYYY/NN GG/AA/YYYY</c> satırını okur.
    /// Bulamazsa <c>null</c> döner; numara ya da tarih tahmin edilmez.
    /// </summary>
    /// <remarks>
    /// Bültenlerin hepsinde başlık "SERMAYE PİYASASI KURULU BÜLTENİ" ve altında numara ile tarihtir. Numara ve tarih aynı
    /// satırda ya da alt alta olabilir (PDF okuyucuya göre değişir); ikisinin arasında yalnızca boşluk olmalı.
    /// Metnin başka yerindeki tarihler (karar tarihleri, toplantı tarihleri) bilerek kullanılmaz.
    /// </remarks>
    public static BulletinHeader? ReadHeader(string firstPageText)
    {
        ArgumentNullException.ThrowIfNull(firstPageText);
        var folded = Fold(Clean(firstPageText));
        var at = folded.IndexOf("bulteni", StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }

        var after = folded[(at + "bulteni".Length)..];
        var m = HeaderPattern().Match(after);
        if (!m.Success)
        {
            return null;
        }

        var c = CultureInfo.InvariantCulture;
        var year = int.Parse(m.Groups["y"].Value, c);
        var seq = int.Parse(m.Groups["n"].Value, c);
        if (seq < 1 || !DateOnly.TryParseExact(m.Groups["date"].Value, "dd/MM/yyyy", c, DateTimeStyles.None, out var date))
        {
            return null;
        }

        return new BulletinHeader(year, seq, date);
    }

    // "\A\s*": başlığın hemen ardında olmalı. "[0-9]": .NET'te "\d" başka dillerin rakamlarını da kabul eder.
    [GeneratedRegex(@"\A\s{0,40}(?<y>20[0-9]{2})\s*/\s*(?<n>[0-9]{1,3})\s+(?<date>[0-9]{2}/[0-9]{2}/20[0-9]{2})(?![0-9])",
        RegexOptions.CultureInvariant, SpkText.RegexTimeoutMs)]
    private static partial Regex HeaderPattern();
}

/// <summary>PDF ilk sayfasındaki bülten numarası ve tarihi.</summary>
public sealed record BulletinHeader(int Year, int Sequence, DateOnly Date)
{
    public string Number => Fraud.Domain.OfficialActions.SpkBulletin.FormatNumber(Year, Sequence);
}
