using System.Text.Json;

namespace Fraud.Evaluation.Running;

/// <summary>Kilitli testin bir DENEME kaydı. Alan adı yok; yalnızca yapılandırma özeti, commit ve zaman.</summary>
/// <param name="BrandListSha256">S1: Kilitli çalıştırmada kullanılan yerli marka listesinin SHA-256'sı (G1 taahhüdünden yeniden
/// üretilmiş, kurallı biçim). Marka sinyali kullanılmadıysa <c>null</c>.</param>
public sealed record LockedRunRecord(
    DateTimeOffset StartedAt, string ConfigSha256, string Commit, bool IsRerun, string? RerunReason, string? BrandListSha256 = null);

/// <summary>
/// Kilitli teste giriş bileti. Yalnızca <see cref="LockedRunGuard.Acquire"/> üretir; <see cref="EvaluationRunner"/>
/// kilitli kipi bu bilet olmadan çalıştırmaz.
/// </summary>
public sealed class LockedRunTicket
{
    internal LockedRunTicket(LockedRunRecord current, LockedRunRecord first, int attempts)
    {
        Current = current;
        First = first;
        Attempts = attempts;
    }

    public LockedRunRecord Current { get; }

    /// <summary>İlk (asıl) çalıştırma. Yeniden çalıştırmada rapor ikisini birden yazar.</summary>
    public LockedRunRecord First { get; }

    public bool IsRerun => Current.IsRerun;

    /// <summary>Bu kaçıncı deneme (yarıda kesilenler dahil). Raporda yazar.</summary>
    public int Attempts { get; }
}

/// <summary>Kilitli test daha önce çalışmış ve yeniden çalıştırma açıkça istenmemiş.</summary>
public sealed class LockedRunAlreadyUsedException(string message) : InvalidOperationException(message);

/// <summary>
/// "Kilitli test bir kez çalışır" kuralı (Kural 7). Kilit dosyası çalıştırmadan ÖNCE yazılır.
/// </summary>
/// <remarks>
/// <para>
/// Neden önce: Önce çalıştırıp sonra yazsaydık, sonucu görüp beğenmeyen biri programı yazmadan durdurabilir ve
/// "ilk kez" yeniden çalıştırabilirdi. Dosya önceden yazılınca yarıda kalan deneme de kayda geçer.
/// </para>
/// <para>
/// Dosya önce geçici adla yazılır, sonra "hedef varsa reddet" diye taşınır. İki süreç aynı anda başlasa bile yalnızca biri "ilk"
/// olur ve yarım yazılmış bir kilit dosyası hiç oluşmaz.
/// </para>
/// <para>
/// <b>Sürdürme</b> (DECISIONS 2027-01-01): Yarıda kesilen deneme, commit ve yapılandırma özeti aynıysa sürdürülebilir. Çağıran
/// bunu ancak hiçbir rapor saklanmadıysa ister (<c>resumable</c>): Rapor saklanmadan ekrana basılmaz, yani kimse sonuç
/// görmemiştir. Deneme yine sayılır.
/// </para>
/// <para>
/// <b>Yeniden çalıştırma:</b> Commit ya da yapılandırma değiştiyse yalnızca <c>allowRerun</c> ve bir gerekçeyle olur; rapor
/// başlığına "YENİDEN ÇALIŞTIRMA" yazılır.
/// </para>
/// </remarks>
public static class LockedRunGuard
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>
    /// Eski konumdaki kilidi dikkate alarak bilet alır (mentör bulgusu): Eski konumda bir kayıt varsa ve yeni konumda yoksa,
    /// kayıt önce yeni konuma KOPYALANIR, sonra normal <see cref="Acquire"/> çalışır. Böylece eski kayıt varken
    /// <c>--allow-rerun</c> ile alınan bilet "ilk" değil "yeniden çalıştırma" olur; ilk çalıştırma eski kayıttaki kalır.
    /// </summary>
    public static LockedRunTicket AcquireWithLegacy(
        string lockFile, string legacyLockFile, string configSha256, string commit, DateTimeOffset now, bool allowRerun = false, string? rerunReason = null,
        string? brandListSha256 = null, bool resumable = false, IReadOnlyList<LockedRunRecord>? databaseRuns = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lockFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(legacyLockFile);
        if (File.Exists(legacyLockFile) && !File.Exists(lockFile))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(lockFile))!);
            File.Copy(legacyLockFile, lockFile, overwrite: false);
        }

        return Acquire(lockFile, configSha256, commit, now, allowRerun, rerunReason, brandListSha256, resumable, databaseRuns);
    }

    /// <summary>Tam git commit kimliği: 40 küçük harf onaltılık karakter (SHA-1).</summary>
    public static bool IsFullCommitId(string value) =>
        value is { Length: 40 } && value.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

    /// <param name="resumable">Hiçbir rapor saklanmadı (çağıran denetledi): aynı commit ve aynı özetle sürdürmeye izin var.</param>
    /// <param name="databaseRuns">Veritabanındaki denemeler, eskiden yeniye. Başka bir kopyadaki deneme yalnızca buradan görünür.</param>
    public static LockedRunTicket Acquire(
        string lockFile, string configSha256, string commit, DateTimeOffset now, bool allowRerun = false, string? rerunReason = null,
        string? brandListSha256 = null, bool resumable = false, IReadOnlyList<LockedRunRecord>? databaseRuns = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lockFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(configSha256);
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);
        if (!IsFullCommitId(commit))
        {
            // E1 (b): "son", "HEAD" ya da kısa bir SHA hangi kodla çalışıldığını kanıtlamaz. Komut ayrıca bunun
            // git rev-parse HEAD ile aynı ve çalışma ağacının temiz olduğunu denetler (EvaluationCommands).
            throw new ArgumentException("Commit 40 karakterlik küçük harf onaltılık git kimliği olmalı.", nameof(commit));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(lockFile))!);

        var fileRuns = Read(lockFile);
        var known = new[] { fileRuns, databaseRuns ?? [] }.Where(r => r.Count > 0).ToList();
        if (known.Count == 0)
        {
            var only = new LockedRunRecord(now, configSha256, commit, IsRerun: false, RerunReason: null, brandListSha256);
            Write(lockFile, [only], isNew: true);
            return new LockedRunTicket(only, only, attempts: 1);
        }

        var original = known.Select(r => r[0]).MinBy(r => r.StartedAt)!;
        var attempts = known.Max(r => r.Count) + 1;
        // Dosya ve veritabanı ikisi de varsa İKİSİNİN de son denemesi aynı commit ve aynı özetle yapılmış olmalı.
        var latest = known.Select(r => r[^1]).ToList();
        LockedRunRecord current;
        if (resumable && latest.All(r => r.Commit == commit && r.ConfigSha256 == configSha256))
        {
            var rerun = latest.FirstOrDefault(r => r.IsRerun); // kesilen deneme "yeniden çalıştırma" idiyse öyle kalır
            current = new LockedRunRecord(now, configSha256, commit, rerun is not null, rerun?.RerunReason, brandListSha256);
        }
        else if (allowRerun && !string.IsNullOrWhiteSpace(rerunReason))
        {
            current = new LockedRunRecord(now, configSha256, commit, IsRerun: true, RerunReason: rerunReason, brandListSha256);
        }
        else
        {
            throw new LockedRunAlreadyUsedException(
                "Kilitli test " + original.StartedAt.ToString("u", System.Globalization.CultureInfo.InvariantCulture)
                + " tarihinde (commit " + original.Commit + ") başladı. Aynı commit ve aynı yapılandırma olmadan sürdürülemez."
                + " Yeniden çalıştırma için --allow-rerun ve --reason gerekir; rapora 'YENİDEN ÇALIŞTIRMA' yazılır.");
        }

        Write(lockFile, [.. fileRuns, current], isNew: fileRuns.Count == 0);
        return new LockedRunTicket(current, original, attempts);
    }

    private static List<LockedRunRecord> Read(string lockFile)
    {
        if (!File.Exists(lockFile))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<LockedRunRecord>>(File.ReadAllText(lockFile)) is { Count: > 0 } runs
            ? runs
            : throw new InvalidOperationException("Kilit dosyası okunamadı.");
    }

    /// <summary>Geçici dosyaya yazıp taşır: Yazma ortasında kesilirse eski dosya (ya da dosyanın hiç olmaması) aynen kalır.</summary>
    private static void Write(string lockFile, IReadOnlyList<LockedRunRecord> runs, bool isNew)
    {
        var temp = lockFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(runs, Json));
        try
        {
            File.Move(temp, lockFile, overwrite: !isNew);
        }
        catch (IOException) when (isNew && File.Exists(lockFile))
        {
            throw new LockedRunAlreadyUsedException("Kilitli test aynı anda başka bir süreçte başladı.");
        }
        finally
        {
            File.Delete(temp); // taşındıysa zaten yoktur
        }
    }
}
