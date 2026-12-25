using System.Globalization;
using Fraud.Collectors.Network;
using Fraud.Domain.Collection;

namespace Fraud.Collectors.Control;

/// <summary>
/// Kontrol kurulumunun crt.sh kilidini BEKLEYEREK alması (DECISIONS 2026-12-25 madde 1).
/// </summary>
/// <remarks>
/// <para>Neden beklemek: Kilit kaynak başınadır (<see cref="NetworkSourceLock"/>, PostgreSQL advisory lock, süreçler arası).
/// <c>network</c> servisi crt.sh kilidini yalnızca kendi crt.sh turu sürerken tutar; tur bitince bırakır ve DNS, RIPEstat,
/// InternetDB kendi kilitleriyle devam eder. Kurulum eskiden kilidi bir kez dener, alamazsa çıkardı. Bu yüzden işletmeci
/// <c>network</c>'ü bütün kurulum boyunca durduruyordu ve bir kez durdurulmuş servis haftalarca kapalı kaldı. Artık kurulum
/// <c>network</c>'ün crt.sh turunun bitmesini bekler; <c>network</c> durdurulmaz.</para>
/// <para>Neden sınırlı: Kilidi tutan süreç takılı kalmışsa kurulum sonsuza kadar beklemesin. Süre dolunca eskisi gibi
/// 75 koduyla, hiç sorgu atmadan çıkılır.</para>
/// <para>Ekrana yalnızca kaynak adı ve dakika yazılır; alan adı yazılmaz (Kural 4).</para>
/// </remarks>
public static class SourceLockWait
{
    /// <summary>Varsayılan en uzun bekleme. network'ün crt.sh turu (pozitifler + yeni kontrol üyeleri, 15 sn aralık,
    /// zaman aşımları) birkaç saat sürebilir; 6 saat bunu karşılar ve takılı bir kilidi yine de bir günden önce gösterir.</summary>
    public static readonly TimeSpan DefaultMaxWait = TimeSpan.FromHours(6);

    /// <summary>Komut satırında izin verilen en uzun bekleme (1 gün).</summary>
    public const int MaxWaitMinutesLimit = 1440;

    /// <summary>İki deneme arası. Kilit denemesi tek bir hafif SQL sorgusudur; dakikada bir yeterli.</summary>
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMinutes(1);

    /// <summary>Bekleme sürerken ilerleme satırı aralığı (log şişmesin).</summary>
    public static readonly TimeSpan ProgressInterval = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Kilidi alır; başka süreç tutuyorsa <paramref name="pollInterval"/> aralıkla yeniden dener. <paramref name="maxWait"/>
    /// dolarsa <c>null</c>. <paramref name="maxWait"/> sıfırsa yalnızca bir kez dener (eski davranış).
    /// </summary>
    public static async Task<INetworkSourceLockHandle?> AcquireAsync(
        NetworkSourceLock sourceLock, CollectionSource source, TimeSpan maxWait, TimeSpan pollInterval,
        TimeProvider time, TextWriter output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceLock);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxWait, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(pollInterval, TimeSpan.Zero);

        var started = time.GetTimestamp();
        var nextProgress = ProgressInterval;
        var first = true;
        while (true)
        {
            if (await sourceLock.TryAcquireAsync(source, cancellationToken).ConfigureAwait(false) is { } held)
            {
                if (!first)
                {
                    await output.WriteLineAsync(Text($"{source} kilidi alındı ({Minutes(time.GetElapsedTime(started))} dk beklendi).")).ConfigureAwait(false);
                }

                return held;
            }

            var elapsed = time.GetElapsedTime(started);
            if (elapsed >= maxWait)
            {
                return null;
            }

            if (first)
            {
                // Tek satır, ne olduğunu ve ne kadar bekleneceğini söyler. "network servisi" yalnızca olası sahiptir.
                await output.WriteLineAsync(Text(
                    $"{source} kilidi başka bir süreçte (büyük olasılıkla network servisinin {source} turu). En çok {Minutes(maxWait)} dk beklenecek, henüz sorgu atılmadı."))
                    .ConfigureAwait(false);
                first = false;
            }
            else if (elapsed >= nextProgress)
            {
                await output.WriteLineAsync(Text($"{source} kilidi hâlâ bekleniyor: {Minutes(elapsed)} / {Minutes(maxWait)} dk.")).ConfigureAwait(false);
                nextProgress += ProgressInterval;
            }

            // Kalan süreden uzun uyunmaz: Süre dolunca son bir deneme daha yapılır, sonra çıkılır.
            var remaining = maxWait - elapsed;
            await Task.Delay(remaining < pollInterval ? remaining : pollInterval, time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// <c>--lock-wait-minutes</c> değeri: boşsa varsayılan, 0 ile <see cref="MaxWaitMinutesLimit"/> arasında tam sayı. Geçersizse <c>null</c>.
    /// </summary>
    public static TimeSpan? ParseMaxWait(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return DefaultMaxWait;
        }

        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) && minutes <= MaxWaitMinutesLimit
            ? TimeSpan.FromMinutes(minutes)
            : null;
    }

    private static string Minutes(TimeSpan span) => ((long)span.TotalMinutes).ToString(CultureInfo.InvariantCulture);

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
