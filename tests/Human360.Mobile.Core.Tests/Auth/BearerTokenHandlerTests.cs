using System.Net;
using System.Text;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Auth;
using Human360.Mobile.Core.Tests.Support;

namespace Human360.Mobile.Core.Tests.Auth;

public sealed class BearerTokenHandlerTests
{
    private static readonly Uri Base = new("https://api.example.test/");

    private const string RefreshedJson = """
        { "accessToken": "h360_access2", "accessExpiresAt": "2026-12-16T10:30:00Z",
          "refreshToken": "h360_refresh2", "refreshExpiresAt": "2027-01-15T10:00:00Z",
          "user": { "id": 7, "fullName": null, "email": null, "phone": "+905550000000", "phoneVerified": true, "profileComplete": false } }
        """;

    /// <summary>A fake server: <paramref name="validAccess"/> is the only access token that gets 200; refresh answers with <paramref name="refresh"/>.</summary>
    private sealed class Server(Func<string?> validAccess, Func<HttpResponseMessage>? refresh = null)
    {
        public List<(string Path, string? Auth)> Calls { get; } = [];
        public int RefreshCalls => Calls.Count(c => c.Path.EndsWith("/auth/refresh"));
        public SemaphoreSlim? HoldRefresh { get; set; }

        public HttpResponseMessage Respond(HttpRequestMessage request)
        {
            Calls.Add((request.RequestUri!.AbsolutePath, request.Headers.Authorization?.ToString()));
            if (request.RequestUri.AbsolutePath.EndsWith("/auth/refresh"))
            {
                HoldRefresh?.Wait();
                return (refresh ?? (() => FakeHttpMessageHandler.Json(HttpStatusCode.OK, RefreshedJson)))();
            }
            return request.Headers.Authorization?.Parameter == validAccess()
                ? FakeHttpMessageHandler.Json(HttpStatusCode.OK, "{}")
                : new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }
    }

    private static (HttpClient Http, FakeTokenStore Store, Server Server, Counter Ended) Build(
        StoredSession? stored, Server server, Uri? baseUri = null)
    {
        var store = new FakeTokenStore(stored);
        var ended = new Counter();
        var fake = new FakeHttpMessageHandler(server.Respond);
        var handler = new BearerTokenHandler(store, baseUri ?? Base, () => { ended.Count++; return Task.CompletedTask; }) { InnerHandler = fake };
        return (new HttpClient(handler) { BaseAddress = baseUri ?? Base }, store, server, ended);
    }

    private sealed class Counter { public int Count; }

    [Fact]
    public async Task Adds_the_bearer_token_to_api_requests()
    {
        var (http, _, server, _) = Build(TestData.Stored(), new Server(() => "h360_access1"));
        var response = await http.GetAsync("api/elders/1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Bearer h360_access1", server.Calls[0].Auth);
        Assert.Equal(0, server.RefreshCalls);
    }

    [Fact]
    public async Task Sends_no_token_when_signed_out_and_a_401_with_nothing_to_refresh_ends_the_session()
    {
        var (http, _, server, ended) = Build(null, new Server(() => "x"));
        var response = await http.GetAsync("api/elders/1");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(server.Calls[0].Auth);
        Assert.Equal(1, ended.Count);
    }

    [Fact]
    public async Task Refreshes_once_on_401_stores_the_new_tokens_and_repeats_the_request()
    {
        var (http, store, server, ended) = Build(TestData.Stored(), new Server(() => "h360_access2"));
        var response = await http.GetAsync("api/elders/1/measurements");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Bearer h360_access1", null, "Bearer h360_access2"], server.Calls.Select(c => c.Auth));
        Assert.Equal(1, server.RefreshCalls);
        Assert.Equal("h360_access2", store.Current!.AccessToken);
        Assert.Equal("h360_refresh2", store.Current.RefreshToken);
        Assert.Equal(1, store.Current.ElderId); // the selected elder survives a refresh
        Assert.Equal(0, ended.Count);
    }

    [Fact]
    public async Task The_refresh_request_carries_the_refresh_token_in_the_body_and_no_bearer()
    {
        var bodies = new List<string?>();
        var store = new FakeTokenStore(TestData.Stored());
        var fake = new FakeHttpMessageHandler(r =>
            r.RequestUri!.AbsolutePath.EndsWith("/auth/refresh") ? FakeHttpMessageHandler.Json(HttpStatusCode.OK, RefreshedJson)
            : r.Headers.Authorization?.Parameter == "h360_access2" ? FakeHttpMessageHandler.Json(HttpStatusCode.OK, "{}")
            : new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var http = new HttpClient(new BearerTokenHandler(store, Base, () => Task.CompletedTask) { InnerHandler = fake }) { BaseAddress = Base };
        await http.GetAsync("api/me");

        var refresh = fake.Requests.Single(r => r.PathAndQuery.EndsWith("/auth/refresh"));
        Assert.Equal("""{"refreshToken":"h360_refresh1"}""", refresh.Body);
        Assert.Null(refresh.Authorization);
        _ = bodies;
    }

    [Fact]
    public async Task Parallel_401s_share_one_refresh()
    {
        var server = new Server(() => "h360_access2") { HoldRefresh = new SemaphoreSlim(0) };
        var (http, store, _, _) = Build(TestData.Stored(), server);

        var calls = Enumerable.Range(0, 5).Select(_ => Task.Run(() => http.GetAsync("api/elders/1"))).ToList();
        await Task.Delay(100); // all five hit 401 and queue behind the gate
        server.HoldRefresh.Release(5);
        var responses = await Task.WhenAll(calls);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, server.RefreshCalls);
        Assert.Equal("h360_access2", store.Current!.AccessToken);
    }

    [Fact]
    public async Task Rejected_refresh_wipes_the_tokens_ends_the_session_and_returns_the_401()
    {
        var server = new Server(() => "never", () => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var (http, store, _, ended) = Build(TestData.Stored(), server);
        var response = await http.GetAsync("api/elders/1");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(store.Current);
        Assert.Equal(1, ended.Count);
        Assert.Equal(1, server.RefreshCalls); // no retry loop
        Assert.Equal(2, server.Calls.Count);
    }

    [Fact]
    public async Task Refresh_that_fails_for_network_reasons_keeps_the_tokens_and_does_not_end_the_session()
    {
        var server = new Server(() => "never", () => throw new HttpRequestException("offline"));
        var (http, store, _, ended) = Build(TestData.Stored(), server);

        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync("api/elders/1"));
        Assert.Equal("h360_refresh1", store.Current!.RefreshToken);
        Assert.Equal(0, ended.Count);
    }

    [Fact]
    public async Task Refresh_that_gets_a_5xx_keeps_the_tokens()
    {
        var server = new Server(() => "never", () => new HttpResponseMessage(HttpStatusCode.BadGateway));
        var (http, store, _, ended) = Build(TestData.Stored(), server);

        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync("api/elders/1"));
        Assert.NotNull(store.Current);
        Assert.Equal(0, ended.Count);
    }

    [Fact]
    public async Task A_second_401_after_a_successful_refresh_is_returned_and_not_retried_again()
    {
        var (http, store, server, ended) = Build(TestData.Stored(), new Server(() => "something-else"));
        var response = await http.GetAsync("api/elders/1");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(1, server.RefreshCalls);
        Assert.Equal(3, server.Calls.Count);
        Assert.NotNull(store.Current); // the refresh itself worked
        Assert.Equal(0, ended.Count);
    }

    [Fact]
    public async Task A_post_body_is_sent_again_after_the_refresh()
    {
        var store = new FakeTokenStore(TestData.Stored());
        var fake = new FakeHttpMessageHandler(r =>
            r.RequestUri!.AbsolutePath.EndsWith("/auth/refresh") ? FakeHttpMessageHandler.Json(HttpStatusCode.OK, RefreshedJson)
            : r.Headers.Authorization?.Parameter == "h360_access2" ? FakeHttpMessageHandler.Json(HttpStatusCode.Created, "{}")
            : new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var http = new HttpClient(new BearerTokenHandler(store, Base, () => Task.CompletedTask) { InnerHandler = fake }) { BaseAddress = Base };

        var response = await http.PostAsync("api/elders/1/measurements", new StringContent("""{"value":72}""", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var posts = fake.Requests.Where(r => r.Method == "POST" && r.PathAndQuery.EndsWith("/measurements")).ToList();
        Assert.Equal(2, posts.Count);
        Assert.All(posts, p => Assert.Equal("""{"value":72}""", p.Body));
    }

    [Theory]
    [InlineData("https://other.example.test/api/elders/1")]
    [InlineData("http://api.example.test/api/elders/1")]      // other scheme
    [InlineData("https://api.example.test:8443/api/elders/1")] // other port
    public async Task The_token_is_never_sent_to_another_host(string url)
    {
        var (http, _, server, _) = Build(TestData.Stored(), new Server(() => "h360_access1"));
        await http.GetAsync(url);

        Assert.Null(server.Calls[0].Auth);
        Assert.Single(server.Calls); // no refresh attempt either
    }

    [Theory]
    [InlineData("api/auth/request-code")]
    [InlineData("api/auth/verify-code")]
    [InlineData("api/auth/refresh")]
    public async Task Sign_in_endpoints_get_no_token_and_are_never_refreshed(string path)
    {
        var (http, _, server, ended) = Build(TestData.Stored(), new Server(() => "x", () => new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        var response = await http.PostAsync(path, new StringContent("{}", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(server.Calls[0].Auth);
        Assert.Single(server.Calls);
        Assert.Equal(0, ended.Count);
    }

    [Fact]
    public async Task Sign_out_carries_the_token()
    {
        var (http, _, server, _) = Build(TestData.Stored(), new Server(() => "h360_access1"));
        await http.PostAsync("api/auth/sign-out", null);
        Assert.Equal("Bearer h360_access1", server.Calls[0].Auth);
    }

    [Fact]
    public async Task A_base_path_is_respected()
    {
        var (http, _, server, _) = Build(TestData.Stored(), new Server(() => "h360_access2"), new Uri("https://api.example.test/360/"));
        var response = await http.GetAsync("api/elders/1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(server.Calls, c => c.Path == "/360/api/auth/refresh");
    }

    [Fact]
    public void StoredSession_never_prints_its_tokens()
    {
        var text = TestData.Stored(access: "SECRET-ACCESS", refresh: "SECRET-REFRESH").ToString();
        Assert.DoesNotContain("SECRET", text);
    }
}
