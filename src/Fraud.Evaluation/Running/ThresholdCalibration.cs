using Fraud.Evaluation.Model;
using Fraud.Evaluation.Splitting;

namespace Fraud.Evaluation.Running;

/// <summary>
/// Eşik hesabı. TEK yerdedir: <c>eval-run</c>, <c>eval-threshold</c> ve kilitli test aynı <see cref="Compute"/>'u çağırır.
/// Kurucu gizlidir; bu nesne elle yazılmış bir eşikle üretilemez.
/// </summary>
public sealed class ThresholdCalibration
{
    private ThresholdCalibration(double threshold, IReadOnlyList<Subject> controls, IReadOnlySet<string> tuningIds, int tuningPositives)
    {
        Threshold = threshold;
        ControlCount = controls.Count;
        Composition =
        [
            ("G4a", controls.Count(s => s.Subgroup == Subgroup.None)),
            ("G4b", controls.Count(s => s.Subgroup == Subgroup.FrameNeutral)),
        ];
        TuningIds = tuningIds;
        TuningPositives = tuningPositives;
    }

    public double Threshold { get; }

    /// <summary>Eşiğin seçildiği kontrol sayısı.</summary>
    public int ControlCount { get; }

    /// <summary>
    /// Eşik kümesinin kaynağı (DECISIONS 2026-11-24). Ölçüm modelinde G4a ile G4b aynı gruptur; onları çerçeve ayırır:
    /// G4a çerçevesizdir (Tranco), G4b Çerçeve N'dir.
    /// </summary>
    public IReadOnlyList<(string Source, int Count)> Composition { get; }

    /// <summary>Ayar bölmesindeki birimlerin opak kimlikleri. Veri özeti ayar ve öteki diye bununla ikiye ayrılır.</summary>
    public IReadOnlySet<string> TuningIds { get; }

    public int TuningPositives { get; }

    /// <param name="now">Kontrol referansının üst sınırı. Dondurulmuş veride veri kesimidir; saat kullanılsaydı aynı veri
    /// ileride başka bir eşik verebilirdi (referansı gelen kontrol kümeye girerdi).</param>
    public static ThresholdCalibration Compute(
        EvaluationConfig config, IReadOnlyList<Subject> subjects, IReadOnlyList<Observation> observations, ISignal signal, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(observations);
        ArgumentNullException.ThrowIfNull(signal);

        // Bölme puan hesaplamaz: yalnızca bülten, tarih ve küme kimliğine bakar.
        var all = ReferenceTimeAssigner.Assign(subjects, config, now).Subjects;
        var split = Splitter.Split(all, config);

        // Bu satırdan sonra yalnızca ayar birimleri var. Geçmiş ve kilitli test birimleri puanlanmadan ÖNCE atılır.
        var tuning = all.Where(s => split.PartOf(s.Id) == SplitPart.Tuning).ToList();

        // Yalnızca pozitife bağlı olmayan G4 kontrolleri (DECISIONS 2026-11-21). G4 alan adındaki kelimeye bakılmadan seçilir;
        // G1, G2, G3 ve Çerçeve K eşiğe girmez, ayrı raporlanır. Çerçeve K koşulu ayrıca yazılır (DECISIONS 2026-11-24): K kelime
        // süzgecinden geçtiği için eşiği yukarı iter; ileride K taşıyan bir G4 birimi gelirse sessizce eşiğe girmesin.
        var controls = tuning
            .Where(s => !s.IsPositive && !s.LinkedToPositive
                        && s.Group == SubjectGroup.ControlRandom && s.Subgroup != Subgroup.FrameTermConditioned)
            .ToList();
        var byId = observations.ToLookup(o => o.SubjectId, StringComparer.Ordinal);
        var scores = controls.Select(s => Predictor.Predict(signal, s, [.. byId[s.Id]], threshold: null).Score).ToList();

        return new ThresholdCalibration(
            ThresholdSelector.Select(scores, config.TargetFalseAlarmRate), controls,
            tuning.Select(s => s.Id).ToHashSet(StringComparer.Ordinal), tuning.Count(s => s.IsPositive));
    }
}
