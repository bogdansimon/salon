using Salon.Core.Sources;
using Salon.Core.Support;

namespace Salon.Core.Tests.Support;

/// <summary>Serves recorded fixtures instead of the network. Port of <c>FixtureHTTPClient.swift</c>:
/// routes match on a substring of the full, percent-decoded URL (first match wins). Unmatched
/// requests fail with HTTP 599, so tests never touch the network.</summary>
public sealed class FixtureHttpClient : IHttpClient
{
    private readonly List<(string Match, Func<byte[]> Response)> routes = [];
    private readonly List<HttpRequest> requests = [];
    private readonly Lock gate = new();

    public FixtureHttpClient On(string match, string fixture)
    {
        lock (gate) routes.Add((match, () => Fixtures.Data(fixture)));
        return this;
    }

    public FixtureHttpClient OnData(string match, byte[] data)
    {
        lock (gate) routes.Add((match, () => data));
        return this;
    }

    public FixtureHttpClient OnError(string match, Exception error)
    {
        lock (gate) routes.Add((match, () => throw error));
        return this;
    }

    public Task<byte[]> SendAsync(HttpRequest request, CancellationToken cancellationToken = default)
    {
        Func<byte[]>? response;
        lock (gate)
        {
            requests.Add(request);
            var url = Decoded(request.Url);
            response = routes.FirstOrDefault(r => url.Contains(r.Match, StringComparison.Ordinal)).Response;
        }
        if (response is null) return Task.FromException<byte[]>(SourceException.HttpStatus(599));
        try { return Task.FromResult(response()); }
        catch (Exception error) { return Task.FromException<byte[]>(error); }
    }

    public IReadOnlyList<HttpRequest> Requests { get { lock (gate) return [.. requests]; } }

    public IReadOnlyList<string> RequestUrls() { lock (gate) return requests.Select(r => Decoded(r.Url)).ToList(); }

    private static string Decoded(Uri url) => Uri.UnescapeDataString(url.AbsoluteUri);
}
