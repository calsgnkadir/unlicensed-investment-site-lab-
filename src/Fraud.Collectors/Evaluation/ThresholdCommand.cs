using System.Globalization;
using System.Text;
using Fraud.Domain.DomainNames;
using Fraud.Evaluation;
using Fraud.Evaluation.Model;
using Fraud.Evaluation.Running;
using Fraud.Infrastructure.Persistence;
using Fraud.Signals;

namespace Fraud.Collectors.Evaluation;

/// <summary>
/// <c>eval-threshold --config &lt;dosya&gt;</c>: Alarm eşiğini yalnızca ayar verisinden hesaplar ve dondurulacak değerleri basar
/// (DECISIONS 2026-12-31, karar 2).
/// </summary>
/// <remarks>
/// Test birimleri puanlanmaz: <see cref="ThresholdCalibration.Compute"/> onları puandan önce atar, bu komut da test hattını
/// (<see cref="EvaluationRunner"/>) hiç çağırmaz. Test birimleri çıktıya tek yerden girer: son satırdaki veri özeti. O bir parmak
/// izidir, sayı ya da sonuç taşımaz. Kilit dosyasına dokunulmaz.
/// </remarks>
public static class ThresholdCommand
{
    public static async Task<int> RunAsync(
        FraudDbContext db, IDomainNameNormalizer normalizer, IReadOnlyDictionary<string, string?> args, TextWriter output,
        RepoContext repo, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(repo);
        if (EvaluationCommands.Arg(args, "config") is not { } configPath)
        {
            await output.WriteLineAsync("Kullanım: eval-threshold --config <dosya>").ConfigureAwait(false);
            return 64;
        }

        var bytes = await EvaluationCommands.ReadLimitedAsync(configPath, EvaluationConfig.MaxFileBytes, cancellationToken).ConfigureAwait(false);
        var config = EvaluationConfig.Parse(Encoding.UTF8.GetString(bytes));
        if (Problem(config, args) is { } problem)
        {
            await output.WriteLineAsync("Eşik hesaplanmadı: " + problem).ConfigureAwait(false);
            return 64;
        }

        // Kilitli kipin kaynak yolu: Marka listesi G1 taahhüdünden üretilir ve yapılandırmadaki özetle karşılaştırılır. Böylece eşik,
        // kilitli testin kullanacağı listeyle aynı listeden çıkar.
        if (await SignalCommands.LoadResourcesAsync(config.Signal, EvaluationMode.Locked, db, repo, output, cancellationToken)
                .ConfigureAwait(false) is not { } loaded)
        {
            return 2;
        }

        var signal = SignalCatalog.Create(config.Signal, loaded.Resources);
        var loader = new EvaluationDataLoader(
            db, normalizer, EvaluationDataLoader.LoadOrCreateKey(repo.PrivatePath(EvaluationCommands.SubjectKeyFile)));
        var data = await loader.LoadAsync(null, config.ArchiveKnownDelay, prospective: false, cancellationToken, config.DataCutoff).ConfigureAwait(false);
        await output.WriteAsync(Report(config, data.Subjects, data.Observations, signal)).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Çıktının tamamı. Saf fonksiyon: test verisi bozulunca son satır dışında hiçbir şeyin değişmediği böyle sınanır.</summary>
    public static string Report(EvaluationConfig config, IReadOnlyList<Subject> subjects, IReadOnlyList<Observation> observations, ISignal signal)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(signal);
        var cutoff = config.DataCutoff ?? throw new InvalidOperationException("dataCutoff gerekli.");
        var c = ThresholdCalibration.Compute(config, subjects, observations, signal, cutoff);
        var (tuning, other) = DataDigests(c, subjects, observations);
        var culture = CultureInfo.InvariantCulture;
        return new StringBuilder()
            .AppendLine("Eşik hesabı: yalnızca ayar verisi. Test sonucu hesaplanmadı, kilitli test hakkı kullanılmadı.")
            .AppendLine("Sinyal: " + signal.Name)
            .AppendLine("Veri kesimi: " + cutoff.ToUniversalTime().ToString("u", culture))
            .AppendLine("Hedef yanlış alarm oranı: " + config.TargetFalseAlarmRate.ToString("0.####", culture))
            .AppendLine("Ayar pozitifi: " + EvaluationReport.Cell(c.TuningPositives))
            .AppendLine("Eşik kümesi (ayar): " + EvaluationReport.CompositionText(c.Composition) + ", toplam=" + EvaluationReport.Cell(c.ControlCount))
            .AppendLine("Yapılandırmaya yazılacak \"frozen\" değerleri:")
            .AppendLine("  \"threshold\": " + c.Threshold.ToString("R", culture) + ",")
            .AppendLine("  \"rulesSha256\": \"" + FrozenInputs.RulesSha256(config) + "\",")
            .AppendLine("  \"tuningInputsSha256\": \"" + tuning + "\",")
            .AppendLine("  \"otherInputsSha256\": \"" + other + "\"")
            .ToString();
    }

    /// <summary>
    /// Dondurulmuş değerleri kesimdeki veriden yeniden hesaplayıp karşılaştırır. Tutuyorsa <c>null</c>, tutmuyorsa neden. Kilitli
    /// testte kilitten ÖNCE çağrılır: uyuşmazlık tek hakkı harcamasın. Kesimdeki veride kilitli test pozitifi yoktur.
    /// </summary>
    public static string? Mismatch(
        EvaluationConfig config, ThresholdCalibration calibration, IReadOnlyList<Subject> subjects, IReadOnlyList<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(calibration);
        var frozen = config.Frozen ?? throw new InvalidOperationException("frozen bloğu gerekli.");
        var (tuning, other) = DataDigests(calibration, subjects, observations);
        if (tuning != frozen.TuningInputsSha256)
        {
            return "ayar verisinin özeti dondurulan değerle aynı değil (frozen.tuningInputsSha256).";
        }

        if (other != frozen.OtherInputsSha256)
        {
            return "kesimdeki öteki verinin özeti dondurulan değerle aynı değil (frozen.otherInputsSha256).";
        }

        return calibration.Threshold == frozen.Threshold ? null : "yeniden hesaplanan eşik dondurulan eşikle aynı değil (frozen.threshold).";
    }

    /// <summary>Veri kesimiyle çalışan her kipin ortak ön koşulu. Sorun yoksa <c>null</c>.</summary>
    public static string? CutoffProblem(EvaluationConfig config, IReadOnlyDictionary<string, string?> args)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (config.DataCutoff > DateTimeOffset.UtcNow)
        {
            return "dataCutoff gelecekte; o ana kadar yeni satır girebilir.";
        }

        // DECISIONS 2026-11-25 madde 2: Kümeler bölmeye verilmez. Verilseydi bir test pozitifi, küme üzerinden bir kontrolü ayara
        // taşıyıp eşiği değiştirebilirdi.
        return EvaluationCommands.Arg(args, "clusters") is null ? null : "dataCutoff varken --clusters verilmez.";
    }

    private static string? Problem(EvaluationConfig config, IReadOnlyDictionary<string, string?> args)
    {
        if (config.DataCutoff is null || config.FreezeDate is null)
        {
            return "dataCutoff ve freezeDate gerekli.";
        }

        if (config.Signal.Ablation)
        {
            return "ablation kapalı olmalı.";
        }

        if (config.Signal.UsesBrand && config.Signal.DomesticBrandsSha256 is null)
        {
            return "signal.domesticBrandsSha256 gerekli (signals-brands basar).";
        }

        return CutoffProblem(config, args);
    }

    private static (string Tuning, string Other) DataDigests(
        ThresholdCalibration c, IReadOnlyList<Subject> subjects, IReadOnlyList<Observation> observations) =>
        (FrozenInputs.Sha256(subjects.Where(s => c.TuningIds.Contains(s.Id)), observations),
         FrozenInputs.Sha256(subjects.Where(s => !c.TuningIds.Contains(s.Id)), observations));
}
