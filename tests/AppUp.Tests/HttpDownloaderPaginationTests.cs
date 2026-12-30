using System.Net;

namespace AppUp.Tests;

public sealed class HttpDownloaderPaginationTests
{
    private const string RequestUrl = "https://api.example.test/items?per_page=20";

    private static HttpResponseMessage CreateResponse(string? link = null, string? xNextPage = null, string? requestUrl = RequestUrl)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, requestUrl),
        };
        if (link is not null)
        {
            response.Headers.TryAddWithoutValidation("Link", link);
        }

        if (xNextPage is not null)
        {
            response.Headers.TryAddWithoutValidation("X-Next-Page", xNextPage);
        }

        return response;
    }

    [Fact]
    public void GetNextPageUrl_LinkHeader_ReturnsNextLink()
    {
        using HttpResponseMessage response = CreateResponse(
            "<https://api.example.test/items?page=2>; rel=\"next\", <https://api.example.test/items?page=5>; rel=\"last\"");

        Uri? next = HttpDownloader.GetNextPageUrl(response);

        Assert.Equal("https://api.example.test/items?page=2", next?.AbsoluteUri);
    }

    [Fact]
    public void GetNextPageUrl_LinkHeader_ResolvesRelativeTargetAndSupportsMultipleRelValues()
    {
        using HttpResponseMessage response = CreateResponse(
            "<https://api.example.test/items?page=1>; rel=\"prev\", </items?page=3>; rel=\"next last\"");

        Uri? next = HttpDownloader.GetNextPageUrl(response);

        Assert.Equal("https://api.example.test/items?page=3", next?.AbsoluteUri);
    }

    [Fact]
    public void GetNextPageUrl_LinkHeader_SupportsUnquotedRel()
    {
        using HttpResponseMessage response = CreateResponse("<https://api.example.test/items?page=2>; rel=next");

        Uri? next = HttpDownloader.GetNextPageUrl(response);

        Assert.Equal("https://api.example.test/items?page=2", next?.AbsoluteUri);
    }

    [Fact]
    public void GetNextPageUrl_LinkHeaderWithoutNext_ReturnsNull()
    {
        using HttpResponseMessage response = CreateResponse(
            "<https://api.example.test/items?page=1>; rel=\"prev\", <https://api.example.test/items?page=5>; rel=\"last\"");

        Assert.Null(HttpDownloader.GetNextPageUrl(response));
    }

    [Fact]
    public void GetNextPageUrl_LinkHeaderTakesPrecedenceOverXNextPage()
    {
        using HttpResponseMessage response = CreateResponse(
            "<https://api.example.test/items?page=2>; rel=\"next\"",
            "7");

        Uri? next = HttpDownloader.GetNextPageUrl(response);

        Assert.Equal("https://api.example.test/items?page=2", next?.AbsoluteUri);
    }

    [Fact]
    public void GetNextPageUrl_XNextPageHeader_AddsOrReplacesPageQuery()
    {
        using HttpResponseMessage response = CreateResponse(
            xNextPage: "3",
            requestUrl: "https://api.example.test/items?per_page=20&direction=desc&page=2");

        Uri? next = HttpDownloader.GetNextPageUrl(response);

        Assert.Equal(
            "https://api.example.test/items?per_page=20&direction=desc&page=3",
            next?.AbsoluteUri);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    public void GetNextPageUrl_InvalidXNextPage_ReturnsNull(string value)
    {
        using HttpResponseMessage response = CreateResponse(xNextPage: value);

        Assert.Null(HttpDownloader.GetNextPageUrl(response));
    }

    [Fact]
    public void GetNextPageUrl_NoPaginationHeaders_ReturnsNull()
    {
        using HttpResponseMessage response = CreateResponse();

        Assert.Null(HttpDownloader.GetNextPageUrl(response));
    }

    [Fact]
    public void GetNextPageUrl_NullResponse_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => HttpDownloader.GetNextPageUrl(null!));
    }

    [Fact]
    public void GetNextPageUrl_ExplicitCurrentUrl_IsUsedForRelativeLinks()
    {
        using HttpResponseMessage response = CreateResponse("</items?page=2>; rel=\"next\"");
        response.RequestMessage = null;

        Uri? next = HttpDownloader.GetNextPageUrl(
            response,
            new Uri("https://fallback.example.test/items?per_page=20"));

        Assert.Equal("https://fallback.example.test/items?page=2", next?.AbsoluteUri);
    }

    [Theory]
    [InlineData("<https://other.example.test/items?page=2>; rel=\"next\"")]
    [InlineData("<http://api.example.test/items?page=2>; rel=\"next\"")]
    [InlineData("<https://api.example.test:8443/items?page=2>; rel=\"next\"")]
    [InlineData("<https://api.example.test/items?per_page=20>; rel=\"next\"")]
    public void GetNextPageUrl_LinkHeaderWithUnsafeTarget_ReturnsNull(string link)
    {
        using HttpResponseMessage response = CreateResponse(link);

        Assert.Null(HttpDownloader.GetNextPageUrl(response));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a link header")]
    [InlineData("<unterminated; rel=\"next\"")]
    [InlineData("< >; rel=\"next\"")]
    [InlineData("<https://api.example.test/items?page=2>; rel=\"last\"")]
    public void GetNextPageUrl_MalformedLinkHeader_ReturnsNull(string link)
    {
        using HttpResponseMessage response = CreateResponse(link);

        Assert.Null(HttpDownloader.GetNextPageUrl(response));
    }

    [Fact]
    public void GetNextPageUrl_RelativeLinkWithoutAnyBaseUrl_ReturnsNull()
    {
        using HttpResponseMessage response = CreateResponse("</items?page=2>; rel=\"next\"");
        response.RequestMessage = null;

        Assert.Null(HttpDownloader.GetNextPageUrl(response));
    }

    [Fact]
    public void GetNextPageUrl_XNextPageHeaderWithoutExistingQuery_AddsPageQuery()
    {
        using HttpResponseMessage response = CreateResponse(
            xNextPage: "2",
            requestUrl: "https://api.example.test/items");

        Uri? next = HttpDownloader.GetNextPageUrl(response);

        Assert.Equal("https://api.example.test/items?page=2", next?.AbsoluteUri);
    }

    [Fact]
    public void GetNextPageUrl_XNextPageHeaderRepeatingCurrentPage_ReturnsNull()
    {
        using HttpResponseMessage response = CreateResponse(
            xNextPage: "2",
            requestUrl: "https://api.example.test/items?page=2");

        Assert.Null(HttpDownloader.GetNextPageUrl(response));
    }
}
