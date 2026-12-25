using Fraud.Collectors.Control;
using Fraud.Collectors.Network;
using Fraud.Domain.Collection;
using Fraud.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Fraud.Integration.Tests.Network;

/// <summary>
/// DECISIONS 2026-12-25 madde 1: Kontrol kurulumu crt.sh kilidini bekleyerek alır; network durdurulmaz. Ağ yok.
/// </summary>
public sealed class SourceLockWaitTests
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(10);

    [Fact]
    public async Task Waits_until_the_other_process_releases_and_says_so_once_without_names()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeLock(failuresBeforeSuccess: 3);
        using var output = new StringWriter();

        var held = await SourceLockWait.AcquireAsync(fake, CollectionSource.CrtSh, TimeSpan.FromMinutes(30), Poll, TimeProvider.System, output, ct);

        Assert.NotNull(held);
        Assert.Equal(4, fake.Attempts);
        var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Single(lines, l => l.Contains("En çok 30 dk beklenecek", StringComparison.Ordinal));
        Assert.Single(lines, l => l.Contains("kilidi alındı", StringComparison.Ordinal));
        Assert.DoesNotContain(".example", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gives_up_after_the_bound_and_returns_null()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeLock(failuresBeforeSuccess: int.MaxValue);
        using var output = new StringWriter();

        var held = await SourceLockWait.AcquireAsync(fake, CollectionSource.CrtSh, TimeSpan.FromMilliseconds(80), Poll, TimeProvider.System, output, ct);

        Assert.Null(held);
        Assert.True(fake.Attempts >= 2, "Süre dolmadan en az bir kez yeniden denenmeliydi.");
    }

    [Fact]
    public async Task Zero_wait_tries_exactly_once_like_the_old_behaviour()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeLock(failuresBeforeSuccess: int.MaxValue);
        using var output = new StringWriter();

        Assert.Null(await SourceLockWait.AcquireAsync(fake, CollectionSource.CrtSh, TimeSpan.Zero, Poll, TimeProvider.System, output, ct));
        Assert.Equal(1, fake.Attempts);
        Assert.Equal(string.Empty, output.ToString());
    }

    [Theory]
    [InlineData(null, 360)]
    [InlineData("", 360)]
    [InlineData("0", 0)]
    [InlineData("90", 90)]
    [InlineData("1440", 1440)]
    public void Lock_wait_argument_defaults_to_six_hours_and_accepts_zero_to_one_day(string? value, int minutes) =>
        Assert.Equal(TimeSpan.FromMinutes(minutes), SourceLockWait.ParseMaxWait(value));

    [Theory]
    [InlineData("1441")]
    [InlineData("-1")]
    [InlineData("2h")]
    [InlineData("1.5")]
    public void Lock_wait_argument_rejects_out_of_range_or_malformed_values(string value) =>
        Assert.Null(SourceLockWait.ParseMaxWait(value));

    private sealed class FakeLock(int failuresBeforeSuccess) : NetworkSourceLock("Host=localhost")
    {
        public int Attempts { get; private set; }

        public override Task<INetworkSourceLockHandle?> TryAcquireAsync(CollectionSource source, CancellationToken cancellationToken)
        {
            Attempts++;
            return Task.FromResult<INetworkSourceLockHandle?>(Attempts > failuresBeforeSuccess ? new Handle() : null);
        }

        private sealed class Handle : INetworkSourceLockHandle
        {
            public Task<bool> IsHeldAsync(CancellationToken cancellationToken) => Task.FromResult(true);

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}

/// <summary>Aynı davranış gerçek PostgreSQL advisory lock ile (iki ayrı bağlantı = iki süreç).</summary>
[Trait("Category", "Integration")]
public sealed class SourceLockWaitPostgresTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Build_waits_for_networks_crtsh_pass_and_while_it_holds_crtsh_the_other_sources_stay_free()
    {
        await using var db = await postgres.CreateMigratedContextAsync();
        var ct = TestContext.Current.CancellationToken;
        var connectionString = db.Database.GetConnectionString()!;
        var network = new NetworkSourceLock(connectionString);
        var build = new NetworkSourceLock(connectionString);

        // network crt.sh turunda: kilidi tutuyor. Kurulum bekler; tur bitince (kilit bırakılınca) kilidi alır.
        var networkPass = await network.TryAcquireAsync(CollectionSource.CrtSh, ct);
        Assert.NotNull(networkPass);
        using var output = new StringWriter();
        var waiting = SourceLockWait.AcquireAsync(build, CollectionSource.CrtSh, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(50),
            TimeProvider.System, output, ct);
        await Task.Delay(300, ct);
        Assert.False(waiting.IsCompleted);
        await networkPass.DisposeAsync();
        await using var held = await waiting;
        Assert.NotNull(held);

        // Kurulum crt.sh'i tutarken network'ün crt.sh turu kilitli kalır, ama öteki kaynaklar alınabilir: DNS ölçümü durmaz.
        Assert.Null(await network.TryAcquireAsync(CollectionSource.CrtSh, ct));
        foreach (var source in new[] { CollectionSource.Dns, CollectionSource.RipeStat, CollectionSource.InternetDb, CollectionSource.WaybackCdx })
        {
            var other = await network.TryAcquireAsync(source, ct);
            Assert.NotNull(other);
            await other.DisposeAsync();
        }
    }
}
