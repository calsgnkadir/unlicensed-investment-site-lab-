using System.Globalization;
using System.Text;
using Fraud.Domain.Control;
using Fraud.Domain.OfficialActions;
using Fraud.Evaluation;
using Fraud.Evaluation.Running;
using Fraud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fraud.Collectors.Evaluation;

/// <summary>Yeterlilik denetiminin sayıları. Alan adı yok.</summary>
/// <param name="StreamStart">Tarafsız örneklemde ilk görülen kaydın anı. Tablo boşsa <c>null</c>.</param>
/// <param name="SampleDomains">Kesime kadar görülen örnek adı (yaklaşık %1'lik örnek, çarpılmamış).</param>
/// <param name="MatureDomains">Bunlardan kesimden en az 380 gün önce görülenler.</param>
/// <param name="KnownFirstCertificate">İlk sertifikası crt.sh'ten okunmuş örnek adı (G3 ve G4b üyeleri).</param>
/// <param name="PositivesInStream">İlk sertifikası akış başladıktan sonra olan SPK pozitifi.</param>
/// <param name="PositivesInMatureWindow">Bunlardan ilk sertifikası kesimden en az 380 gün önce olanlar (yöntemdeki A_poz).</param>
public sealed record BaseRateCounts(
    DateTimeOffset? StreamStart, int SampleDomains, int MatureDomains, int KnownFirstCertificate, int PositivesInStream, int PositivesInMatureWindow);

/// <summary>
/// <c>base-rate-check --config &lt;dosya&gt;</c>: Taban oran π, eldeki veriyle yöntemde yazıldığı gibi ölçülebilir mi?
/// (KONTROL_GRUBU_YONTEMI.md 8.2, DECISIONS 2026-12-31 karar 4.) Oran HESAPLAMAZ, yalnızca sayıları ve kararı basar.
/// </summary>
/// <remarks>
/// <para>Yöntemdeki tanım: <c>π = A_poz × p_kw / N_kw</c>.</para>
/// <list type="bullet">
/// <item>Pay (A_poz): ilk sertifikası o gün alınmış ve SONRADAN SPK'ya girmiş ad. Liste geç dolar; yöntem yalnızca en az 380 gün
/// önceki ayları güvenilir sayar.</item>
/// <item>Payda (N_kw, N_tüm): akışta o gün ilk kez görülen ve ilk sertifikası en fazla 28 günlük olan ad.</item>
/// </list>
/// <para>
/// Tuzak: <c>first_not_before</c>, adın ilk sertifikası DEĞİLDİR; bizim akışta gördüğümüz ilk sertifikanın başlangıcıdır. Yıllardır
/// var olan bir site sertifikasını yenileyince bu tarih yeni görünür. 28 gün süzgeci bu sütunla yapılsaydı eski siteler "yeni"
/// sayılır, payda büyür, π olduğundan küçük çıkardı. Bu yüzden komut o sütunu bilerek okumaz.
/// </para>
/// <para>
/// Örnekte rastlanan pozitif sayısı ve ona güven aralığı da basılmaz: Yöntemin payı örnekten değil listenin tamamından gelir.
/// Henüz listeye girmemiş siteler yüzünden böyle bir üst sınır gerçek π'yi sınırlamazdı, ama sınırlıyormuş gibi okunurdu.
/// </para>
/// </remarks>
public static class BaseRateCheckCommand
{
    /// <summary>Yöntem 8.2: "Güvenilir tahmin yalnızca en az 380+ gün önceki aylar için yapılabilir."</summary>
    public const int MaturityDays = 380;

    /// <summary>ÖNERİ, onay bekliyor: Yöntem ay ay hesap ister, o yüzden olgun pencere en az bir ay (30 gün) olmalı.</summary>
    public const int MinMatureDays = 30;

    /// <summary>ÖNERİ, onay bekliyor: 10'dan az birimde oran verilmez (DECISIONS 2026-11-16); payda da aynı sınır.</summary>
    public const int MinPositives = 10;

    /// <summary>crt.sh'te iki istek arası (saniye). Yalnızca "eksik tarihleri sormak kaç gün sürer" satırı için.</summary>
    private const int CrtShSeconds = 15;

    public static async Task<int> RunAsync(
        FraudDbContext db, IReadOnlyDictionary<string, string?> args, TextWriter output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        if (EvaluationCommands.Arg(args, "config") is not { } configPath)
        {
            await output.WriteLineAsync("Kullanım: base-rate-check --config <dosya>").ConfigureAwait(false);
            return 64;
        }

        var bytes = await EvaluationCommands.ReadLimitedAsync(configPath, EvaluationConfig.MaxFileBytes, cancellationToken).ConfigureAwait(false);
        var config = EvaluationConfig.Parse(Encoding.UTF8.GetString(bytes));
        if (config.DataCutoff is not { } cutoff || ThresholdCommand.CutoffProblem(config, args) is not null)
        {
            await output.WriteLineAsync("Denetim yapılmadı: dataCutoff gerekli ve geçmişte olmalı.").ConfigureAwait(false);
            return 64;
        }

        var counts = await CountAsync(db, cutoff.ToUniversalTime(), cancellationToken).ConfigureAwait(false);
        await output.WriteAsync(Report(counts, cutoff, config.BaseRate)).ConfigureAwait(false);
        return 0;
    }

    /// <summary>
    /// Yalnızca okur. PostgreSQL'de okuma yazmayı bekletmez, yani çalışan toplayıcılar durmaz. Süre sınırı, beklenmedik bir planda
    /// sorgunun veritabanını uzun süre meşgul etmesini önler.
    /// </summary>
    public static async Task<BaseRateCounts> CountAsync(FraudDbContext db, DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var mature = cutoff.AddDays(-MaturityDays);
        var start = await db.CtNeutralSamples.MinAsync(s => (DateTimeOffset?)s.FirstSeenAt, cancellationToken).ConfigureAwait(false);
        var sample = await db.CtNeutralSamples.CountAsync(s => s.FirstSeenAt <= cutoff, cancellationToken).ConfigureAwait(false);
        var matureSample = await db.CtNeutralSamples.CountAsync(s => s.FirstSeenAt <= mature, cancellationToken).ConfigureAwait(false);
        var known = await db.ControlMembers
            .CountAsync(m => m.Frame == SamplingFrame.N && m.FirstCertificateAt != null && m.AssignedAt <= cutoff, cancellationToken)
            .ConfigureAwait(false);

        var positives = db.OfficialActions
            .Where(a => a.Source == OfficialActionSource.SpkBulletin && a.ObservedAt <= cutoff)
            .Select(a => a.Domain.RegistrableDomain);
        var firstCertificates = await db.CertificateDomains
            .Where(cd => cd.ObservedAt <= cutoff && cd.Certificate.ObservedAt <= cutoff && positives.Contains(cd.Domain.RegistrableDomain))
            .GroupBy(cd => cd.Domain.RegistrableDomain)
            .Select(g => g.Min(cd => cd.Certificate.NotBefore))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new BaseRateCounts(
            start, sample, matureSample, known,
            firstCertificates.Count(f => f >= start && f <= cutoff),
            firstCertificates.Count(f => f >= start && f <= mature));
    }

    /// <summary>Çıktının tamamı. Üç koşulun ÜÇÜ de sağlanmazsa π ölçülmüş sayılmaz.</summary>
    public static string Report(BaseRateCounts counts, DateTimeOffset cutoff, double currentBaseRate)
    {
        ArgumentNullException.ThrowIfNull(counts);
        var culture = CultureInfo.InvariantCulture;
        var matureDays = counts.StreamStart is { } start ? Math.Max(0, (int)(cutoff.AddDays(-MaturityDays) - start).TotalDays) : 0;
        var missing = Math.Max(0, counts.SampleDomains - counts.KnownFirstCertificate);

        var windowOk = matureDays >= MinMatureDays;
        var newnessOk = counts.SampleDomains > 0 && missing == 0;
        var positivesOk = counts.PositivesInMatureWindow >= MinPositives;

        var text = new StringBuilder()
            .AppendLine("Taban oran yeterlilik denetimi (yöntem 8.2). Oran hesaplanmadı; yalnızca sayılar.")
            .AppendLine("Veri kesimi: " + cutoff.ToUniversalTime().ToString("u", culture))
            .AppendLine("Akışın ilk kaydı: " + (counts.StreamStart?.ToUniversalTime().ToString("u", culture) ?? "yok"))
            .AppendLine("Tarafsız örnek adı: " + EvaluationReport.Cell(counts.SampleDomains))
            .AppendLine(culture, $"  en az {MaturityDays} gün önce görülen: {EvaluationReport.Cell(counts.MatureDomains)}")
            .AppendLine("  ilk sertifikası crt.sh'ten bilinen: " + EvaluationReport.Cell(counts.KnownFirstCertificate))
            .AppendLine(culture, $"  bilinmeyenleri sormak: yaklaşık {Math.Ceiling(missing * (double)CrtShSeconds / 86_400):0} gün ({CrtShSeconds} sn'de bir istek)")
            .AppendLine("İlk sertifikası akış başladıktan sonra olan SPK pozitifi: " + EvaluationReport.Cell(counts.PositivesInStream))
            .AppendLine("Koşullar (komut gerçek veride çalışmadan yazıldı):")
            .AppendLine(culture, $"  1. Olgun pencere en az {MinMatureDays} gün: {Answer(windowOk)} ({matureDays} gün)")
            .AppendLine("  2. Her örnek adının ilk sertifika tarihi biliniyor: " + Answer(newnessOk))
            .AppendLine(culture, $"  3. Olgun pencerede en az {MinPositives} pozitif: {Answer(positivesOk)} ({EvaluationReport.Cell(counts.PositivesInMatureWindow)})");
        return text.AppendLine(windowOk && newnessOk && positivesOk
                ? "Sonuç: YETERLİ. Bu komut oran hesaplamaz; hesap ayrı bir kararla yazılır."
                : string.Create(culture, $"Sonuç: YETERSİZ. baseRate {currentBaseRate} kalır, raporda \"varsayım, ölçülmedi\" yazılır. dailyNewDomains boş kalır."))
            .ToString();
    }

    private static string Answer(bool ok) => ok ? "evet" : "hayır";
}
