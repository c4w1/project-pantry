using System.Net;
using System.Text;

namespace ProjectPantry.Tests.Fixtures;

/// <summary>
/// Stands in for the network in provider-client tests: replies from a queue of canned responses (the last
/// one repeats) and records each request, body included. Nothing leaves the process.
/// </summary>
internal sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _responses = new();
    private Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? _last;

    public List<RecordedRequest> Requests { get; } = [];

    public FakeHttpMessageHandler Returns(HttpStatusCode status, string body = "")
        => Enqueue((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        }));

    public FakeHttpMessageHandler Throws(Exception exception)
        => Enqueue((_, _) => Task.FromException<HttpResponseMessage>(exception));

    /// <summary>Never answers; only the caller's token or HttpClient.Timeout ends the request.</summary>
    public FakeHttpMessageHandler Hangs()
        => Enqueue(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("unreachable");
        });

    public HttpClient CreateClient(TimeSpan? timeout = null)
        => new(this) { Timeout = timeout ?? TimeSpan.FromSeconds(30) };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new RecordedRequest(
            request.Method,
            request.RequestUri!,
            request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase),
            body));

        var respond = _responses.Count > 0 ? _responses.Dequeue() : _last
            ?? throw new InvalidOperationException("No canned response configured.");
        return await respond(request, cancellationToken);
    }

    private FakeHttpMessageHandler Enqueue(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> response)
    {
        _responses.Enqueue(response);
        _last = response;
        return this;
    }

    internal sealed record RecordedRequest(
        HttpMethod Method,
        Uri Uri,
        IReadOnlyDictionary<string, string> Headers,
        string Body);
}
