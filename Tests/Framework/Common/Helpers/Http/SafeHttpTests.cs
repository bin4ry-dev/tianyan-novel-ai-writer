using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Http;
using Xunit;

namespace TY.Tests.Framework.Common.Helpers.Http;

public class SafeHttpTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Func<Uri, HttpResponseMessage> _respond;

        public int Sends { get; private set; }

        public ScriptedHandler(Func<Uri, HttpResponseMessage> respond)
        {
            _respond = respond;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Sends++;

            HttpResponseMessage response = _respond(request.RequestUri!);

            response.RequestMessage = request;

            return Task.FromResult(response);
        }
    }

    private static HttpResponseMessage RedirectTo(string url)
    {
        HttpResponseMessage response = new(HttpStatusCode.Found);

        response.Headers.Location = new Uri(url);

        return response;
    }

    private static HttpResponseMessage Ok(string body)
    {
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
    }

    private static void NoHeaders(HttpRequestMessage request)
    {
        _ = request;
    }

    [Fact]
    public async Task FollowsRedirectsThroughPublicHopsToTheFinalResponse()
    {
        ScriptedHandler handler = new(uri => uri.AbsolutePath == "/start"
            ? RedirectTo("http://8.8.8.8/final")
            : Ok("landed"));

        using HttpClient client = new(handler);
        using HttpResponseMessage? response = await SafeHttp.GetAsync(
            client,
            new Uri("http://8.8.8.8/start"),
            NoHeaders,
            Token);

        Assert.NotNull(response);
        Assert.Equal(HttpStatusCode.OK, response!.StatusCode);
        Assert.Equal("http://8.8.8.8/final", response.RequestMessage!.RequestUri!.ToString());
        Assert.Equal(2, handler.Sends);
    }

    [Fact]
    public async Task RefusesWhenARedirectPointsAtAPrivateAddress()
    {
        ScriptedHandler handler = new(uri => uri.AbsolutePath == "/start"
            ? RedirectTo("http://10.0.0.1/secret")
            : Ok("should not reach"));

        using HttpClient client = new(handler);
        HttpResponseMessage? response = await SafeHttp.GetAsync(
            client,
            new Uri("http://8.8.8.8/start"),
            NoHeaders,
            Token);

        Assert.Null(response);
        Assert.Equal(1, handler.Sends);
    }

    [Fact]
    public async Task RefusesAPrivateStartAddressBeforeSending()
    {
        ScriptedHandler handler = new(_ => Ok("should not reach"));

        using HttpClient client = new(handler);
        HttpResponseMessage? response = await SafeHttp.GetAsync(
            client,
            new Uri("http://192.168.0.1/admin"),
            NoHeaders,
            Token);

        Assert.Null(response);
        Assert.Equal(0, handler.Sends);
    }

    [Fact]
    public async Task GivesUpAfterTooManyRedirects()
    {
        ScriptedHandler handler = new(uri => RedirectTo("http://8.8.8.8/next" + uri.AbsolutePath));

        using HttpClient client = new(handler);
        HttpResponseMessage? response = await SafeHttp.GetAsync(
            client,
            new Uri("http://8.8.8.8/a"),
            NoHeaders,
            Token);

        Assert.Null(response);
        Assert.Equal(SafeHttp.MaxRedirects + 1, handler.Sends);
    }

    [Fact]
    public async Task HandsBackNonSuccessResponsesForTheCallerToInspect()
    {
        ScriptedHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        using HttpClient client = new(handler);
        using HttpResponseMessage? response = await SafeHttp.GetAsync(
            client,
            new Uri("http://8.8.8.8/missing"),
            NoHeaders,
            Token);

        Assert.NotNull(response);
        Assert.Equal(HttpStatusCode.NotFound, response!.StatusCode);
    }
}
