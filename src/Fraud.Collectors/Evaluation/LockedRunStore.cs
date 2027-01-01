using System.Data;
using System.Globalization;
using System.Text;
using Fraud.Domain.Runs;
using Fraud.Evaluation.Running;
using Fraud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fraud.Collectors.Evaluation;

/// <summary>
/// Kilitli testin kalıcı kaydı: denemeler (<c>evaluation_runs</c>) ve tek rapor (<c>locked_run_report</c> ile
/// <c>.git/fraud-lab/locked-run-report.txt</c>). DECISIONS 2027-01-01, "Kilit" ve "Yarıda kesilme".
/// </summary>
/// <remarks>
/// <para>Kural: Rapor önce saklanır, sonra ekrana basılır. Yani saklanmış rapor yoksa kimse sonuç görmemiştir. Süreç nerede ölürse ölsün:</para>
/// <list type="table">
/// <item><term>Kilit dosyasından sonra, veritabanı satırından önce</term><description>Rapor yok. Aynı commit ve özetle sürdürülür.</description></item>
/// <item><term>Hesap sırasında</term><description>Rapor yok. Aynı commit ve özetle sürdürülür, deneme sayılır.</description></item>
/// <item><term>Rapor veritabanında, dosya yok</term><description>Test bitmiştir. Sonraki çağrı dosyayı veritabanından yazar ve yerini söyler; hesap yapmaz.</description></item>
/// <item><term>İkisi de var, ekrana basılmadı</term><description>Test bitmiştir. Sonraki çağrı yalnızca yerini söyler.</description></item>
/// </list>
/// </remarks>
internal static class LockedRunStore
{
    /// <summary>"LOCK" baytları: bu testin PostgreSQL danışma kilidi.</summary>
    private const int AdvisoryNamespace = 0x4C4F434B;

    /// <summary>
    /// Kilitli test bitmişse nedeni ve raporun yeri, bitmemişse <c>null</c>. Üç yere bakılır: veritabanı, rapor dosyası, HEAD'deki
    /// <c>docs/LOCKED_RUNS.txt</c>. Biri bile "bitti" derse test bir daha çalışmaz; <c>--allow-rerun</c> da bunu aşamaz.
    /// </summary>
    public static async Task<string?> FinishedProblemAsync(FraudDbContext db, RepoContext repo, CancellationToken cancellationToken)
    {
        var file = repo.LockedReportPath();
        if (await db.LockedRunReports.AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) is { } stored)
        {
            if (!File.Exists(file))
            {
                WriteReportFile(file, stored.Report);
            }

            return string.Create(CultureInfo.InvariantCulture,
                $"kilitli test {stored.StoredAt:u} anında bitti (commit {stored.Commit}). Saklanan rapor: {file} ve veritabanında locked_run_report tablosu.");
        }

        if (File.Exists(file))
        {
            return "kilitli test bitti. Saklanan rapor: " + file + ". (Veritabanında kaydı yok: eski bir yedekten dönülmüş olabilir.)";
        }

        return repo.HasCommittedLockedRun()
            ? "HEAD'deki " + RepoContext.LockedRunsFile + " dosyasında bir kilitli test kaydı var: test başka bir kopyada bitti. Rapor o kopyanın .git/fraud-lab klasöründedir."
            : null;
    }

    /// <summary>
    /// "Şu anda ben çalışıyorum" kilidi. Alınamazsa başka bir süreç aynı veritabanında kilitli testi çalıştırıyordur. Olmasaydı ikinci
    /// bir başlangıç, süren denemeyi "yarıda kalmış" sanıp sürdürürdü. Kilit bağlantıya bağlıdır: süreç ölürse kendiliğinden kalkar.
    /// </summary>
    public static async Task<bool> TryHoldAsync(FraudDbContext db, CancellationToken cancellationToken)
    {
        await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await AdvisoryAsync(db, "SELECT pg_try_advisory_lock(@ns, 1)", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Kilidi bırakır. Bağlantı havuza döneceği için açıkça bırakılır.</summary>
    public static async Task ReleaseAsync(FraudDbContext db)
    {
        if (db.Database.GetDbConnection().State == ConnectionState.Open)
        {
            await AdvisoryAsync(db, "SELECT pg_advisory_unlock(@ns, 1)", CancellationToken.None).ConfigureAwait(false);
        }

        await db.Database.CloseConnectionAsync().ConfigureAwait(false);
    }

    /// <summary>Veritabanındaki denemeler, eskiden yeniye.</summary>
    public static async Task<IReadOnlyList<LockedRunRecord>> AttemptsAsync(FraudDbContext db, CancellationToken cancellationToken) =>
        await db.EvaluationRuns.AsNoTracking()
            .Where(r => r.Mode == EvaluationRun.Locked)
            .OrderBy(r => r.Attempt)
            .Select(r => new LockedRunRecord(r.StartedAt, r.ConfigSha256, r.Commit, r.IsRerun, r.RerunReason, r.BrandListSha256))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>Denemeyi yazar. Aynı numarayı başka bir süreç yazdıysa <c>false</c>: tekil indeks yalnızca birini kabul eder.</summary>
    public static Task<bool> TryAddAttemptAsync(FraudDbContext db, LockedRunTicket ticket, CancellationToken cancellationToken)
    {
        var c = ticket.Current;
        db.EvaluationRuns.Add(EvaluationRun.ForLocked(
            c.StartedAt.ToUniversalTime(), c.Commit, c.ConfigSha256, ticket.Attempts, c.IsRerun, c.RerunReason, c.BrandListSha256));
        return TrySaveAsync(db, cancellationToken);
    }

    /// <summary>
    /// Raporu saklar: önce veritabanı, sonra dosya. <c>false</c>: başka bir süreç raporunu daha önce sakladı, bu rapor basılmamalı.
    /// Dosya yazılamazsa istisna çıkar ve rapor basılmaz; sonraki çağrı dosyayı veritabanından yazar.
    /// </summary>
    public static async Task<bool> TryStoreReportAsync(
        FraudDbContext db, RepoContext repo, LockedRunTicket ticket, string report, DateTimeOffset now, CancellationToken cancellationToken)
    {
        db.LockedRunReports.Add(new LockedRunReport(now.ToUniversalTime(), ticket.Current.Commit, ticket.Current.ConfigSha256, ticket.Attempts, report));
        if (!await TrySaveAsync(db, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        WriteReportFile(repo.LockedReportPath(), report);
        return true;
    }

    private static async Task<bool> TrySaveAsync(FraudDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    /// <summary>Geçici dosyaya yazıp taşır: yarım yazılmış bir rapor dosyası "test bitti" gibi görünmesin.</summary>
    private static void WriteReportFile(string path, string report)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Encoding.UTF8.GetBytes(report));
            stream.Flush(flushToDisk: true);
        }

        File.Move(temp, path, overwrite: true);
    }

    private static async Task<bool> AdvisoryAsync(FraudDbContext db, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, (NpgsqlConnection)db.Database.GetDbConnection());
        command.Parameters.AddWithValue("ns", AdvisoryNamespace);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }
}
