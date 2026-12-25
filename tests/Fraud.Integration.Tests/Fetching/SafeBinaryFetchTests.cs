using System.Net;
using System.Net.Http.Headers;
using Fraud.Collectors.SpkBulletins;
using Fraud.Domain.Fetching;
using Fraud.Infrastructure.Fetching;
using Fraud.Integration.Tests.Infrastructure;
using Microsoft.Extensions.Time.Testing;

namespace Fraud.Integration.Tests.Fetching;

// Ham bayt çekme yolu: aynı döngü, aynı güvenlik kuralları. Sahte işleyici; ağa çıkılmaz. Adresler uydurmadır.
[Trait("Category", "Unit")]
public sealed class SafeBinaryFetchTests
{
    private static readonly Uri PdfUrl = new("https://spk.gov.tr/data/a/2026-5.docx.pdf");

    private static SafeFetcher Spk(FakeHttpHandler handler, TimeProvider? time = null) =>
        SpkBulletinCommands.CreateFetcher(new SpkBulletinOptions(), "FraudLab/test", time ?? TimeProvider.System, handler);

    private static SafeBinaryRequest PdfRequest(string? etag = null, DateTimeOffset? since = null, long max = 1024) =>
        new(PdfUrl, ["application/pdf"], max, etag, since);

    private static HttpResponseMessage Body(byte[] bytes, string type, Action<HttpResponseMessage>? configure = null)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue(type);
        configure?.Invoke(response);
        return response;
    }

    [Fact]
    public async Task Pdf_bytes_and_validators_are_returned()
    {
        var bytes = "%PDF-1.4 uydurma"u8.ToArray();
        var handler = new FakeHttpHandler().Enqueue(() => Body(bytes, "application/pdf", r =>
        {
            r.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
            r.Content.Headers.LastModified = new DateTimeOffset(2026, 1, 15, 18, 0, 0, TimeSpan.Zero);
        }));
        using var fetcher = Spk(handler);

        var result = await fetcher.FetchBinaryAsync(PdfRequest(), TestContext.Current.CancellationToken);

        Assert.Equal(SafeFetchStatus.Success, result.Status);
        Assert.Equal(bytes, result.Body);
        Assert.Equal("\"v1\"", result.ETag);
        Assert.Equal(new DateTimeOffset(2026, 1, 15, 18, 0, 0, TimeSpan.Zero), result.LastModified);
        Assert.Equal("application/pdf", Assert.Single(handler.Accepts));
    }

    [Fact]
    public async Task Conditional_request_is_sent_and_304_means_not_modified()
    {
        string? ifNoneMatch = null;
        DateTimeOffset? ifModifiedSince = null;
        var handler = new FakeHttpHandler().Enqueue((request, _) =>
        {
            ifNoneMatch = request.Headers.IfNoneMatch.ToString();
            ifModifiedSince = request.Headers.IfModifiedSince;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified) { Content = new ByteArrayContent([]) });
        });
        using var fetcher = Spk(handler);
        var since = new DateTimeOffset(2026, 1, 15, 18, 0, 0, TimeSpan.Zero);

        var result = await fetcher.FetchBinaryAsync(PdfRequest("\"v1\"", since), TestContext.Current.CancellationToken);

        Assert.Equal(SafeFetchStatus.NotModified, result.Status);
        Assert.Null(result.Body);
        Assert.Equal("\"v1\"", ifNoneMatch);
        Assert.Equal(since, ifModifiedSince);
    }

    [Fact]
    public async Task Invalid_etag_is_not_sent()
    {
        var sent = true;
        var handler = new FakeHttpHandler().Enqueue((request, _) =>
        {
            sent = request.Headers.IfNoneMatch.Count > 0;
            return Task.FromResult(Body("%PDF-"u8.ToArray(), "application/pdf"));
        });
        using var fetcher = Spk(handler);

        await fetcher.FetchBinaryAsync(PdfRequest("başlık\r\nX-Enjekte: 1"), TestContext.Current.CancellationToken);

        Assert.False(sent);
    }

    [Theory]
    [InlineData("text/html")]          // istekte kabul edilmeyen tür
    [InlineData("application/zip")]    // çekicinin genel listesinde de yok
    public async Task Unexpected_content_type_is_refused(string type)
    {
        using var fetcher = Spk(new FakeHttpHandler().Enqueue(() => Body("%PDF-"u8.ToArray(), type)));

        var result = await fetcher.FetchBinaryAsync(PdfRequest(), TestContext.Current.CancellationToken);

        Assert.Equal(SafeFetchStatus.UnsupportedContent, result.Status);
        Assert.Null(result.Body);
    }

    [Fact]
    public async Task Body_over_the_request_limit_is_refused()
    {
        using var fetcher = Spk(new FakeHttpHandler().Enqueue(() => Body(new byte[2048], "application/pdf")));

        var result = await fetcher.FetchBinaryAsync(PdfRequest(max: 1024), TestContext.Current.CancellationToken);

        Assert.Equal(SafeFetchStatus.TooLarge, result.Status);
    }

    [Theory]
    [InlineData("https://baska.example/2026-5.pdf")]
    [InlineData("http://spk.gov.tr/data/a/2026-5.pdf")]
    [InlineData("https://127.0.0.1/2026-5.pdf")]
    public async Task Redirect_away_from_the_official_host_is_blocked(string location)
    {
        var handler = new FakeHttpHandler().EnqueueRedirect(location);
        using var fetcher = Spk(handler);

        var result = await fetcher.FetchBinaryAsync(PdfRequest(), TestContext.Current.CancellationToken);

        Assert.Equal(SafeFetchStatus.Blocked, result.Status);
        Assert.Single(handler.Requests); // yönlendirilen adrese istek gitmedi
    }

    [Fact]
    public async Task The_archive_host_is_not_allowed_in_the_spk_fetcher()
    {
        var handler = new FakeHttpHandler();
        using var fetcher = Spk(handler);

        var result = await fetcher.FetchBinaryAsync(
            new SafeBinaryRequest(new Uri("https://web.archive.org/x.pdf"), ["application/pdf"], 1024), TestContext.Current.CancellationToken);

        Assert.Equal((SafeFetchStatus.Blocked, SafeFetchBlockReason.HostNotAllowed), (result.Status, result.BlockReason));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Server_error_keeps_status_and_retry_after()
    {
        using var fetcher = Spk(new FakeHttpHandler().EnqueueStatus(HttpStatusCode.ServiceUnavailable,
            r => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(120))));

        var result = await fetcher.FetchBinaryAsync(PdfRequest(), TestContext.Current.CancellationToken);

        Assert.Equal((SafeFetchStatus.HttpError, 503, TimeSpan.FromSeconds(120)), (result.Status, result.HttpStatus!.Value, result.RetryAfter!.Value));
    }

    [Fact]
    public async Task Requests_are_at_least_five_seconds_apart()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
        var handler = new FakeHttpHandler()
            .Enqueue(() => Body("%PDF-"u8.ToArray(), "application/pdf"))
            .Enqueue(() => Body("%PDF-"u8.ToArray(), "application/pdf"));
        using var fetcher = Spk(handler, time);
        var ct = TestContext.Current.CancellationToken;

        await fetcher.FetchBinaryAsync(PdfRequest(), ct);
        var second = fetcher.FetchBinaryAsync(PdfRequest(), ct);
        time.Advance(TimeSpan.FromSeconds(4.9));
        await Task.Delay(50, ct);
        Assert.Single(handler.Requests);

        time.Advance(TimeSpan.FromSeconds(0.1));
        await second.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(2, handler.Requests.Count);
    }
}
