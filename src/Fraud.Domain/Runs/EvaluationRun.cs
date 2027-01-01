namespace Fraud.Domain.Runs;

/// <summary>
/// Gerçek veriyle yapılan bir ölçüm çalıştırmasının kaydı: geriye dönük testin her çalıştırması ve kilitli testin her denemesi.
/// Satır sonuç hesaplanmadan ÖNCE yazılır, silinmez ve değişmez. Alan adı ya da sonuç içermez.
/// </summary>
/// <remarks>
/// Kilitli denemeler numaralıdır (<see cref="Attempt"/>) ve numara veritabanında tekildir. Aynı anda başlayan iki süreçten
/// ikisi de "1. deneme" satırını eklemeye çalışırsa veritabanı yalnızca birini kabul eder.
/// </remarks>
public sealed class EvaluationRun
{
    public const string Historical = "Historical";
    public const string Locked = "Locked";

    private EvaluationRun()
    {
        Mode = Commit = ConfigSha256 = string.Empty;
    }

    /// <summary>Geriye dönük testin bir çalıştırması.</summary>
    public static EvaluationRun ForHistorical(DateTimeOffset startedAt, string commit, string configSha256, bool ablation) => new()
    {
        Mode = Historical, StartedAt = startedAt, Commit = commit, ConfigSha256 = configSha256, Ablation = ablation,
    };

    /// <summary>Kilitli testin bir denemesi.</summary>
    /// <param name="isRerun">Farklı commit ya da yapılandırmayla, gerekçeyle başlatılmış (raporda "YENİDEN ÇALIŞTIRMA").</param>
    public static EvaluationRun ForLocked(
        DateTimeOffset startedAt, string commit, string configSha256, int attempt, bool isRerun, string? rerunReason, string? brandListSha256) => new()
    {
        Mode = Locked, StartedAt = startedAt, Commit = commit, ConfigSha256 = configSha256, Attempt = attempt,
        IsRerun = isRerun, RerunReason = rerunReason, BrandListSha256 = brandListSha256,
    };

    public long Id { get; private set; }

    public string Mode { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public string Commit { get; private set; }

    public string ConfigSha256 { get; private set; }

    /// <summary>Ablasyon tablosu mu basıldı (yalnızca geriye dönük test).</summary>
    public bool Ablation { get; private set; }

    /// <summary>Kilitli testin deneme numarası (1, 2, ...). Geriye dönük testte <c>null</c>.</summary>
    public int? Attempt { get; private set; }

    public bool IsRerun { get; private set; }

    public string? RerunReason { get; private set; }

    public string? BrandListSha256 { get; private set; }
}

/// <summary>
/// Kilitli testin saklanan raporu. Tabloda en çok BİR satır olabilir: Satır varsa test bitmiştir ve bir daha çalışmaz.
/// Yalnızca toplu sayılar içerir, alan adı içermez.
/// </summary>
public sealed class LockedRunReport
{
    /// <summary>Tek satırın kimliği. Veritabanı başka bir değeri kabul etmez.</summary>
    public const int OnlyId = 1;

    private LockedRunReport()
    {
        Commit = ConfigSha256 = Report = string.Empty;
    }

    public LockedRunReport(DateTimeOffset storedAt, string commit, string configSha256, int attempts, string report)
    {
        Id = OnlyId;
        StoredAt = storedAt;
        Commit = commit;
        ConfigSha256 = configSha256;
        Attempts = attempts;
        Report = report;
    }

    public int Id { get; private set; }

    public DateTimeOffset StoredAt { get; private set; }

    public string Commit { get; private set; }

    public string ConfigSha256 { get; private set; }

    /// <summary>Rapor kaçıncı denemede çıktı.</summary>
    public int Attempts { get; private set; }

    /// <summary>Raporun tamamı, ekrana basılacak hâliyle.</summary>
    public string Report { get; private set; }
}
