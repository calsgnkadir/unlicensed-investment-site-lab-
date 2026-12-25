using System.Diagnostics.CodeAnalysis;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Fraud.Collectors.SpkBulletins;

public enum PdfReadError
{
    None = 0,

    /// <summary>Dosya PDF değil (ilk baytlar <c>%PDF-</c> değil) ya da boyut sınırını aşıyor.</summary>
    NotPdf = 1,

    /// <summary>Şifreli ya da ayrıştırılamayan PDF.</summary>
    Unreadable = 2,

    /// <summary>Sayfa sınırı aşıldı. Kısmen okunmuş metinle karar verilmez.</summary>
    TooManyPages = 3,

    /// <summary>Okuma süresi doldu.</summary>
    Timeout = 4,

    /// <summary>Bir sayfanın metni karakter sınırını aştı. Metin kesilip "engel yok" sanılmasın diye hiç kullanılmaz.</summary>
    PageTooLong = 5,
}

/// <summary>PDF metni: sayfa başına bir metin. Hata varsa <see cref="Pages"/> boştur.</summary>
public sealed record PdfTextResult(IReadOnlyList<string> Pages, int PageCount, PdfReadError Error)
{
    public static PdfTextResult Failed(PdfReadError error, int pageCount = 0) => new([], pageCount, error);
}

/// <summary>PDF'den yalnızca metin katmanını okur. Testlerde sahte okuyucu verilir.</summary>
public interface IPdfTextReader
{
    Task<PdfTextResult> ReadAsync(byte[] pdf, CancellationToken cancellationToken);
}

/// <summary>Güvenilmez PDF için sınırlar. Varsayılanlar bir bültenin birkaç katıdır (bültenler 1-20 sayfa, 1 MB altı).</summary>
public sealed class PdfReadLimits
{
    public long MaxBytes { get; set; } = 20L * 1024 * 1024;

    public int MaxPages { get; set; } = 300;

    public int MaxCharsPerPage { get; set; } = 1_000_000;

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);
}

/// <summary>
/// PdfPig (Apache-2.0) ile metin okur. Kitaplık yalnızca PDF'yi ayrıştırır: betik çalıştırmaz, form doldurmaz, gömülü
/// dosya açmaz, ağa çıkmaz. Yine de PDF güvenilmez girdidir; bu yüzden boyut, sayfa, karakter ve süre sınırı vardır.
/// </summary>
/// <remarks>
/// Süre sınırı: PdfPig eşzamanlı çalışır ve iptali dinlemez. Okuma ayrı bir görevde başlatılır ve süre dolunca sonucu
/// beklenmez (komut "süre doldu" yazar ve biter; süreç kapanınca görev de biter). Sayfalar arasında iptal denetlenir.
/// Satır sırası <c>ContentOrderTextExtractor</c> ile kurulur: Bülten PDF'lerinde başlıktaki numara ve tarih tek satırda çıkar.
/// </remarks>
public sealed class PdfPigTextReader(PdfReadLimits limits) : IPdfTextReader
{
    private static ReadOnlySpan<byte> Magic => "%PDF-"u8;

    public async Task<PdfTextResult> ReadAsync(byte[] pdf, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (pdf.LongLength > limits.MaxBytes || !pdf.AsSpan().StartsWith(Magic))
        {
            return PdfTextResult.Failed(PdfReadError.NotPdf);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limits.Timeout);
        var work = Task.Run(() => Read(pdf, timeout.Token), CancellationToken.None);
        try
        {
            return await work.WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return PdfTextResult.Failed(PdfReadError.Timeout);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "Bozuk PDF kitaplıkta pek çok farklı istisna türü üretir; hepsi 'okunamadı' demektir. Mesaj yazılmaz (metin parçası taşıyabilir).")]
    private PdfTextResult Read(byte[] pdf, CancellationToken cancellationToken)
    {
        try
        {
            using var document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
            if (document.IsEncrypted)
            {
                return PdfTextResult.Failed(PdfReadError.Unreadable);
            }

            var count = document.NumberOfPages;
            if (count > limits.MaxPages)
            {
                return PdfTextResult.Failed(PdfReadError.TooManyPages, count);
            }

            var pages = new List<string>(count);
            for (var i = 1; i <= count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var text = ContentOrderTextExtractor.GetText(document.GetPage(i));
                if (text.Length > limits.MaxCharsPerPage)
                {
                    // Kısmen okunmuş metinle karar verilmez: Kesilen kısımda bir engel listesi olabilirdi.
                    return PdfTextResult.Failed(PdfReadError.PageTooLong, count);
                }

                pages.Add(text);
            }

            return new PdfTextResult(pages, count, PdfReadError.None);
        }
        catch (OperationCanceledException)
        {
            return PdfTextResult.Failed(PdfReadError.Timeout);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return PdfTextResult.Failed(PdfReadError.Unreadable);
        }
    }
}
