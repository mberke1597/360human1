using System.Net;
using System.Text;

namespace Human360.Mobile.Core.Tests.Support;

/// <summary>What the client sent, captured before the handler returns (request content is disposed later).</summary>
internal sealed record CapturedRequest(string Method, string PathAndQuery, string? Body, string? Authorization = null);

/// <summary>Replaces the network: records each request and answers with <paramref name="respond"/>.</summary>
internal sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<CapturedRequest> Requests { get; } = [];

    public CapturedRequest Last => Requests[^1];

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new CapturedRequest(request.Method.Method, request.RequestUri!.PathAndQuery, body,
            request.Headers.Authorization?.ToString()));
        return respond(request);
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Html(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "text/html") };
}
