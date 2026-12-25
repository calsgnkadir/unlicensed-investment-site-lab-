using System.Globalization;
using Fraud.Collectors.Collection;
using Fraud.Collectors.CrtSh;
using Fraud.Collectors.Evaluation;
using Fraud.Domain.Control;
using Fraud.Domain.DomainNames;
using Fraud.Infrastructure.DomainNames;
using Fraud.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fraud.Collectors.Control;

/// <summary>Kontrol komutlarını komut satırından kurar: gerçek istemciler, depo kökü, gizli dosyalar.</summary>
public static class ControlCommandLine
{
    public static async Task<int> RunAsync(
        string command, IReadOnlyDictionary<string, string?> args, IServiceProvider services, string? gitPath, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(services);
        var repo = RepoContext.Find(gitPath: gitPath);
        var userAgent = services.GetRequiredService<CollectionOptions>().UserAgent;
        var output = Console.Out;

        // Radar yolu kullanımdan kalktı (G2 Wikidata ile kurulur); token dosyası artık okunmaz.
        using var tranco = command is "control-build-g4a" ? new TrancoClient(userAgent) : null;
        var ctx = new ControlContext
        {
            Db = services.GetRequiredService<FraudDbContext>(),
            Full = services.GetRequiredService<IDomainNameNormalizer>(),
            IcannOnly = PublicSuffixDomainNormalizer.IcannOnly(),
            Repo = repo,
            Output = output,
            Time = services.GetRequiredService<TimeProvider>(),
            FirstCertificate = ControlCommands.CrtShFirstCertificate(services.GetRequiredService<ICrtShClient>()),
            Tranco = tranco,
        };

        // crt.sh kullanan komutlar (G3, G4b, G3a) crt.sh kaynak kilidini alır: network servisi ya da elle başlatılmış
        // collect-crtsh aynı anda crt.sh'e istek atmaz (dakikada 5 istek sınırı süreçler arasında korunur).
        // 2026-12-25: Kilit artık BEKLENEREK alınır. network yalnızca kendi crt.sh turu sürerken kilidi tutar; o tur bitince
        // kurulum başlar. Kurulum sürerken network'ün crt.sh turu "kilitli" diye atlanır, DNS/RIPEstat/InternetDB sürer.
        // Bu yüzden network'ü durdurmak gerekmez (DECISIONS 2026-12-25 madde 1).
        var usesCrtSh = command is "control-build-g3" or "control-build-g4b" or "control-g3a-trial";
        var maxWait = SourceLockWait.ParseMaxWait(Arg(args, "lock-wait-minutes"));
        if (usesCrtSh && maxWait is null)
        {
            return await UsageAsync(output, command + " [--lock-wait-minutes 0-" + SourceLockWait.MaxWaitMinutesLimit.ToString(CultureInfo.InvariantCulture) + "]")
                .ConfigureAwait(false);
        }

        await using var crtShLock = usesCrtSh
            ? await SourceLockWait.AcquireAsync(
                services.GetRequiredService<Fraud.Collectors.Network.NetworkSourceLock>(), Fraud.Domain.Collection.CollectionSource.CrtSh,
                maxWait!.Value, SourceLockWait.DefaultPollInterval, services.GetRequiredService<TimeProvider>(), output, cancellationToken)
                .ConfigureAwait(false)
            : null;
        if (usesCrtSh && crtShLock is null)
        {
            await output.WriteLineAsync("crt.sh kilidi bekleme süresi içinde alınamadı (başka bir süreç tutuyor). Sorgu atılmadı; daha sonra yeniden çalıştırın.")
                .ConfigureAwait(false);
            return 75;
        }

        var maxQueries = int.TryParse(Arg(args, "max-queries"), NumberStyles.None, CultureInfo.InvariantCulture, out var m) && m > 0 ? m : 600;
        switch (command)
        {
            case "control-fetch-g1":
            {
                var (client, http) = ControlHttp.Create(ControlSourceOptions.Bddk(), userAgent);
                using (http)
                {
                    return await ControlCommands.FetchG1Async(
                        ctx, token => client.GetAsync(new Uri("https://www.bddk.org.tr/Kurulus/Liste/77"), token), cancellationToken).ConfigureAwait(false);
                }
            }

            case "control-build-g1":
                return Arg(args, "input") is { } input
                    ? await ControlCommands.BuildG1Async(ctx, input, cancellationToken).ConfigureAwait(false)
                    : await UsageAsync(output, "control-build-g1 --input <kaydedilmiş BDDK HTML>").ConfigureAwait(false);

            case "control-build-g2":
                // Kullanımdan kalktı (Değişiklik kaydı 2026-11-21): Radar önkoşulu geçmedi. Kod kayıt için duruyor.
                await output.WriteLineAsync("control-build-g2 (Radar) kullanımdan kalktı. G2: control-fetch-g2-wikidata, sonra control-build-g2-wikidata --input <ham cevap>.")
                    .ConfigureAwait(false);
                return 64;

            case "control-fetch-g2-wikidata":
            {
                // İletişim adresi yalnızca sabitlenmiş dosyadan (git'te izlenen, temiz ağaç).
                if (await ControlSourcesFile.LoadAsync(repo, output, cancellationToken).ConfigureAwait(false) is not { WikidataContactUrl: { } contact })
                {
                    await output.WriteLineAsync("Komut durdu: " + ControlSourcesFile.RelativePath + " içinde wikidata.contactUrl yok.").ConfigureAwait(false);
                    return 2;
                }

                using var wikidata = new WikidataSparqlClient(contact);
                return await G2WikidataCommands.FetchAsync(ctx, wikidata, cancellationToken).ConfigureAwait(false);
            }

            case "control-build-g2-wikidata":
                return Arg(args, "input") is { } g2Input
                    ? await G2WikidataCommands.BuildAsync(ctx, g2Input, cancellationToken).ConfigureAwait(false)
                    : await UsageAsync(output, "control-build-g2-wikidata --input <data/private/control/src altındaki ham cevap>").ConfigureAwait(false);

            case "control-build-g4a":
                return await ControlCommands.BuildG4aAsync(ctx, cancellationToken).ConfigureAwait(false);

            case "control-build-g3":
            case "control-build-g4b":
                return await ControlCommands.BuildWeeklyAsync(
                    ctx, command == "control-build-g3" ? ControlGroup.G3 : ControlGroup.G4b, Arg(args, "week") ?? string.Empty, maxQueries,
                    cancellationToken).ConfigureAwait(false);

            default:
            {
                var (client, http) = G3aTrial.CreateClient(userAgent);
                using (http)
                {
                    return await G3aTrial.RunAsync(ctx, client.GetAsync, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    /// Radar token'ı dosyadan okunur (varsayılan deploy/linux/secrets/cloudflare_radar_token). Token yalnızca istemcinin
    /// Authorization başlığına gider; ekrana, loga ve hata mesajına yazılmaz. Dosya yoksa <c>null</c>: komut net bir
    /// mesajla durur.
    /// </summary>
    public static RadarClient? RadarFromTokenFile(RepoContext repo, IReadOnlyDictionary<string, string?> args)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(args);
        var path = Arg(args, "token-file") ?? Path.Combine(repo.PrivateRootBase, ControlCommands.RadarTokenFile);
        if (!File.Exists(path) || new FileInfo(path).Length is 0 or > 4096)
        {
            return null;
        }

        var token = File.ReadAllText(path).Trim();
        return token.Length == 0 || token.Any(char.IsWhiteSpace) ? null : new RadarClient(token, "FraudLab/0.1 (passive research)");
    }

    private static async Task<int> UsageAsync(TextWriter output, string usage)
    {
        await output.WriteLineAsync("Kullanım: " + usage).ConfigureAwait(false);
        return 64;
    }

    private static string? Arg(IReadOnlyDictionary<string, string?> args, string name) =>
        args.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
}
