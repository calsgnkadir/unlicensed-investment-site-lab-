using Fraud.Evaluation.Metrics;
using Fraud.Evaluation.Network;

namespace Fraud.Evaluation.Tests;

/// <summary>
/// THREAT_MODEL D1 ve D2: Yazılan sayılardan çıkarma yaparak ya da HHI'den geri hesapla küçük hücre bulunamaz. Sayılar uydurmadır.
/// </summary>
public sealed class NetworkResidualTests
{
    private static RateResult Of(int hits, int total = 60) => new(hits, total, (double)hits / total, null, null);

    private static NetworkGroupRow Row(int nx, int servfail, int onlyCdn, int outside, Concentration? ns = null) => new(
        "Positive", true, 60, false, 60, Of(nx), Of(servfail), Of(30), ns, Of(onlyCdn), Of(outside), null, null, [], 0, Of(0, 0), Of(0, 0));

    private static string LineOf(NetworkGroupRow row, string label) =>
        NetworkDescription.ToText([row], 10).Split('\n').First(l => l.TrimStart().StartsWith(label, StringComparison.Ordinal));

    [Fact]
    public void Network_report_does_not_reveal_a_small_residual_by_subtraction()
    {
        // 60 − (12 + 6 + 20 + 20) = 2: hiç yazılmayan "diğer" hücre bulunurdu. SERVFAIL gizlenince kalan 8; 10'dan az olduğu için
        // NXDOMAIN de gizlenir (kalan 20). CDN satırları yazılır.
        var row = Row(nx: 12, servfail: 6, onlyCdn: 20, outside: 20);

        Assert.Contains("- (yazılmadı", LineOf(row, "SERVFAIL"), StringComparison.Ordinal);
        Assert.Contains("- (yazılmadı", LineOf(row, "NXDOMAIN"), StringComparison.Ordinal);
        Assert.Contains("20/60", LineOf(row, "Yalnız CDN"), StringComparison.Ordinal);
        Assert.Contains("20/60", LineOf(row, "En az bir IP"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_row_hidden_as_small_is_not_revealed_by_the_other_rows()
    {
        // SERVFAIL 2 zaten "<5". Ötekiler 58: 60 − 58 = 2 onu geri verirdi. NXDOMAIN da gizlenir.
        var row = Row(nx: 18, servfail: 2, onlyCdn: 20, outside: 20);

        Assert.Contains("<5/60", LineOf(row, "SERVFAIL"), StringComparison.Ordinal);
        Assert.Contains("- (yazılmadı", LineOf(row, "NXDOMAIN"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_remainder_of_five_hides_nothing()
    {
        var text = NetworkDescription.ToText([Row(nx: 12, servfail: 6, onlyCdn: 20, outside: 17)], 10);

        Assert.DoesNotContain("ele verirdi", text, StringComparison.Ordinal);
        Assert.Contains("SERVFAIL: 6/60", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Hiding_the_outside_cdn_row_also_hides_the_rows_below_it()
    {
        // Yazılabilen iki satır CDN satırları; kalan 0 + 1. İkisi de gizlenir ve port satırının paydası da yazılmaz.
        var row = Row(nx: 0, servfail: 1, onlyCdn: 6, outside: 53) with { PortsAnswered = 40, PortsListed = Of(20, 40), PortsBeyondWeb = Of(10, 20) };

        Assert.Contains("- (yazılmadı", LineOf(row, "En az bir IP"), StringComparison.Ordinal);
        Assert.DoesNotContain("40", LineOf(row, "InternetDB cevabı bilinen"), StringComparison.Ordinal);
        Assert.DoesNotContain("20/40", LineOf(row, "InternetDB'de kaydı olan"), StringComparison.Ordinal);
    }

    private static List<HashSet<long>> Units(params (int Count, long Asn)[] parts) =>
        [.. parts.SelectMany(p => Enumerable.Range(0, p.Count).Select(_ => new HashSet<long> { p.Asn }))];

    [Fact]
    public void Asn_share_is_checked_against_its_own_parent_row()
    {
        // Tabanda 10/60 yazılabilir; ama CDN dışında 12 birim var ve 10'u bu ağda: kalan 2 görünürdü.
        var outside = Units((10, 64500), (2, 64501));
        var onlyCdn = Units((20, 13335), (20, 16509), (8, 20940));

        var listed = NetworkDescription.ListableAsns([.. outside, .. onlyCdn], [outside, onlyCdn]);

        Assert.DoesNotContain(64500, listed);
        // CDN satırında üçü birden yazılsaydı kalan 0 olurdu; en küçüğü çıkar.
        Assert.Equal([13335, 16509], listed);
    }

    [Fact]
    public void Asn_with_a_small_cell_in_one_parent_is_not_listed()
    {
        // AS64555 tabanda 12 birim, ama CDN dışı satırda yalnızca 2. Öteki birimler ayrı ağlarda, yani kalan hiçbir yerde küçük değil.
        List<HashSet<long>> Singles(int from, int count) => [.. Enumerable.Range(from, count).Select(i => new HashSet<long> { i })];
        List<HashSet<long>> outside = [.. Units((10, 64500), (2, 64555)), .. Singles(1000, 8)];
        List<HashSet<long>> onlyCdn = [.. Units((10, 64555)), .. Singles(2000, 10)];

        Assert.Equal([64500], NetworkDescription.ListableAsns([.. outside, .. onlyCdn], [outside, onlyCdn]));
    }

    [Fact]
    public void Smallest_listed_asn_is_dropped_when_fewer_than_five_units_remain_outside_the_list()
    {
        // 20 birim: 10 + 8 yazılırsa 2 kalır. 8'lik çıkar, kalan 10.
        var outside = Units((10, 64500), (8, 64501), (2, 64502));

        Assert.Equal([13335, 64500], NetworkDescription.ListableAsns([.. outside, .. Units((40, 13335))], [outside, []]));
    }

    [Fact]
    public void Hidden_top_share_also_hides_the_hhi()
    {
        // 30 birimin 27'si en büyük 3 ağda: tümleyen 3, pay gizli. HHI de yazılmamalı.
        var hidden = LineOf(Row(12, 6, 15, 15, new Concentration(30, 6, 0.9, 27, 0.312)), "NS sağlayıcı yoğunlaşması");
        Assert.Contains("HHI=- (küçük hücre)", hidden, StringComparison.Ordinal);
        Assert.DoesNotContain("0.312", hidden, StringComparison.Ordinal);

        var shown = LineOf(Row(12, 6, 15, 15, new Concentration(30, 8, 0.6, 18, 0.2)), "NS sağlayıcı yoğunlaşması");
        Assert.Contains("HHI=0.200", shown, StringComparison.Ordinal);
    }
}
