using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using Fraud.Collectors.Evaluation;
using Fraud.Domain.OfficialActions;

namespace Fraud.Collectors.SpkBulletins;

/// <summary>Toplayıcının dosya yolları. Hepsi <c>data/private/spk/</c> altındadır (<see cref="RepoContext.PrivatePath"/> denetler).</summary>
/// <remarks>Dosya adı yalnızca yıl ve sıra numarasından (tamsayı) kurulur; uzak sunucudaki ad hiçbir zaman yol olarak kullanılmaz.</remarks>
public sealed class SpkPaths(RepoContext repo)
{
    public string Pdf(SpkBulletin b) => Private($"pdf/{Key(b)}.pdf");

    /// <summary>İçeriği değişen PDF'nin eski sürümü: <c>2026-80.&lt;eski özetin ilk 12 hanesi&gt;.pdf</c>.</summary>
    public string PreviousPdf(SpkBulletin b, string oldSha256) => Private($"pdf/{Key(b)}.{oldSha256[..12]}.pdf");

    public string Candidates(SpkBulletin b) => Private($"adaylar/{Key(b)}.csv");

    /// <summary>Elle düzenlenmiş dosyanın yanına yazılan yeni sonuç.</summary>
    public string NewCandidates(SpkBulletin b) => Private($"adaylar/{Key(b)}.yeni.csv");

    private static string Key(SpkBulletin b) => string.Create(CultureInfo.InvariantCulture, $"{b.Year}-{b.Sequence}");

    private string Private(string relative) => repo.PrivatePath("data/private/spk/" + relative);
}

/// <summary>
/// İnsan incelemesi için aday CSV dosyası. İçe aktarıcı bu dosyayı okuyabilir, ama yalnızca <c>onay</c> sütunu
/// "evet" olan <c>engel</c> satırlarını yükler (bkz. <c>OfficialActionCsvParser</c>). Toplayıcı "evet" yazmaz.
/// </summary>
/// <remarks>
/// Üç zaman ayrı sütundadır: <c>karar_tarihi</c> PDF başlığındaki tarih, <c>liste_tarihi</c> liste sayfasındaki tarih,
/// <c>ilk_gorulme</c> toplayıcının bülteni ilk gördüğü an (UTC). <c>observed_at</c> içe aktarma anında yazılır.
/// <c>pdf_sha256</c> satırların okunduğu PDF'nin özetidir: SPK dosyayı sonra değiştirirse eski onaylı dosya yüklenemez (B4).
/// </remarks>
public static class SpkCandidateFile
{
    public static readonly IReadOnlyList<string> Columns =
    [
        "onay", "tur", "alan_adi", "listede_gecen", "bulten_no", "karar_tarihi", "kategori", "kaynak_url",
        "sayfa", "engel_maddesi", "liste_tarihi", "ilk_gorulme", "geriye_donuk", "inceleme", "pdf_sha256",
    ];

    public static string KindName(CandidateKind kind) => kind switch
    {
        CandidateKind.Block => "engel",
        CandidateKind.Platform => "platform",
        CandidateKind.SharedHosting => "ortak_barindirma",
        CandidateKind.CorrectionSuspect => "duzeltme_suphesi",
        CandidateKind.OutsideList => "bolum_disi",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static string CategoryName(OfficialActionCategory? category) => category switch
    {
        OfficialActionCategory.Crypto => "kripto",
        OfficialActionCategory.Leveraged => "kaldıraçlı",
        OfficialActionCategory.Other => "diğer",
        _ => string.Empty,
    };

    /// <summary>
    /// Dosya içeriği (UTF-8, BOM'lu, CRLF; tablo programı Türkçe harfleri doğru açsın). Hiç aday yoksa ama inceleme gerekiyorsa
    /// tek bir <c>inceleme</c> satırı yazılır: Sorun sessizce kaybolmasın.
    /// </summary>
    public static byte[] Build(SpkBulletin bulletin, BulletinExtraction extraction)
    {
        ArgumentNullException.ThrowIfNull(bulletin);
        ArgumentNullException.ThrowIfNull(extraction);
        var c = CultureInfo.InvariantCulture;
        var number = extraction.Header?.Number ?? bulletin.Number;
        var date = extraction.Header?.Date.ToString("yyyy-MM-dd", c) ?? string.Empty;
        var common = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["bulten_no"] = number,
            ["karar_tarihi"] = date,
            ["kaynak_url"] = bulletin.Url,
            ["liste_tarihi"] = bulletin.ListingDate?.ToString("yyyy-MM-dd", c) ?? string.Empty,
            ["ilk_gorulme"] = bulletin.FirstSeenAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", c),
            ["geriye_donuk"] = bulletin.Backfill ? "evet" : "hayır",
            ["inceleme"] = extraction.Reasons == SpkReviewReasons.None ? string.Empty : extraction.Reasons.ToString(),
            ["pdf_sha256"] = bulletin.Sha256 ?? string.Empty,
        };

        var rows = new List<Dictionary<string, string>>();
        foreach (var candidate in extraction.Candidates.OrderBy(x => x.Kind).ThenBy(x => x.Page).ThenBy(x => x.RegistrableDomain, StringComparer.Ordinal))
        {
            rows.Add(new Dictionary<string, string>(common, StringComparer.Ordinal)
            {
                ["onay"] = string.Empty,
                ["tur"] = KindName(candidate.Kind),
                ["alan_adi"] = candidate.RegistrableDomain,
                ["listede_gecen"] = candidate.ListedHost,
                ["kategori"] = CategoryName(candidate.Category),
                ["sayfa"] = candidate.Page.ToString(c),
                ["engel_maddesi"] = candidate.Articles,
            });
        }

        if (rows.Count == 0)
        {
            rows.Add(new Dictionary<string, string>(common, StringComparer.Ordinal) { ["tur"] = "inceleme" });
        }

        using var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true) { NewLine = "\r\n" })
        using (var csv = new CsvWriter(writer, new CsvConfiguration(c) { NewLine = "\r\n" }))
        {
            foreach (var column in Columns)
            {
                csv.WriteField(column);
            }

            csv.NextRecord();
            foreach (var row in rows)
            {
                foreach (var column in Columns)
                {
                    csv.WriteField(SafeCell(row.GetValueOrDefault(column, string.Empty)));
                }

                csv.NextRecord();
            }
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Tablo formülü enjeksiyonunu önler: <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c> ile başlayan hücrenin önüne <c>'</c> konur.
    /// Satır sonu ve kontrol karakteri boşluk olur. (Hücreler zaten normalleştirilmiş ad ve sabit metinlerdir; bu ikinci kilittir.)
    /// </summary>
    public static string SafeCell(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var clean = new string(value.Select(ch => char.IsControl(ch) ? ' ' : ch).ToArray());
        return clean.TrimStart().Length > 0 && clean.TrimStart()[0] is '=' or '+' or '-' or '@' ? "'" + clean : clean;
    }

    public static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
