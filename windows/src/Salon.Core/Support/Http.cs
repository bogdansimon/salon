using System.Net.Http.Headers;
using System.Text.Json;
using Salon.Core.Sources;

namespace Salon.Core.Support;

/// <summary>One request, as the sources build it. Port of the parts of <c>URLRequest</c> Salon uses.</summary>
public sealed record HttpRequest(Uri Url)
{
    public HttpMethod Method { get; init; } = HttpMethod.Get;
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
    public byte[]? Body { get; init; }
    /// <summary>Null means Salon's default (<see cref="SalonHttp.Timeout"/>).</summary>
    public TimeSpan? Timeout { get; init; }

    public HttpRequest WithHeader(string name, string value) =>
        this with { Headers = new Dictionary<string, string>(Headers, StringComparer.OrdinalIgnoreCase) { [name] = value } };
}

/// <summary>The single network seam. Sources talk to this, tests swap in fixtures. Port of <c>HTTPClient.swift</c>.</summary>
public interface IHttpClient
{
    /// <summary>The response body. Non-2xx answers throw <see cref="SourceException"/> with kind Http.</summary>
    Task<byte[]> SendAsync(HttpRequest request, CancellationToken cancellationToken = default);
}

public static class SalonHttp
{
    /// <summary>Wikimedia and the Art Institute ask clients to identify themselves.</summary>
    public const string UserAgent = "Salon/1.0 (+https://github.com/bogdansimon/salon)";
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>GET <paramref name="url"/> with optional headers.</summary>
    public static HttpRequest Get(Uri url, IReadOnlyDictionary<string, string>? headers = null) =>
        new(url) { Headers = headers ?? new Dictionary<string, string>() };

    /// <summary>Fetches and decodes JSON; decoding failures become <see cref="SourceErrorKind.Decoding"/>.</summary>
    public static async Task<T> JsonAsync<T>(this IHttpClient http, HttpRequest request, CancellationToken cancellationToken = default)
    {
        var data = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        try
        {
            return JsonSerializer.Deserialize<T>(data, SalonJson.Lenient) ?? throw SourceException.Decoding("null");
        }
        catch (JsonException error)
        {
            throw SourceException.Decoding(error.Message, error);
        }
    }

    /// <summary>Fetches and parses JSON into a <see cref="JsonDocument"/>; parse failures become Decoding.</summary>
    public static async Task<JsonDocument> JsonDocumentAsync(this IHttpClient http, HttpRequest request, CancellationToken cancellationToken = default)
    {
        var data = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        try
        {
            return JsonDocument.Parse(data);
        }
        catch (JsonException error)
        {
            throw SourceException.Decoding(error.Message, error);
        }
    }

    /// <summary>Builds a URL from a base and query items, sorted by key like <c>URL.make</c> in Swift.</summary>
    public static Uri MakeUrl(string baseUrl, IReadOnlyDictionary<string, string>? query = null)
    {
        if (query is null || query.Count == 0) return new Uri(baseUrl);
        var items = query.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"{EscapeQuery(kv.Key)}={EscapeQuery(kv.Value)}");
        return new Uri($"{baseUrl}?{string.Join("&", items)}");
    }

    private static string EscapeQuery(string value) => Uri.EscapeDataString(value);
}

/// <summary>The real client: <see cref="HttpClient"/> with Salon's timeout and User-Agent defaults.</summary>
public sealed class SystemHttpClient : IHttpClient, IDisposable
{
    private readonly HttpClient client;

    public SystemHttpClient(HttpMessageHandler? handler = null)
    {
        client = handler is null ? new HttpClient() : new HttpClient(handler);
        // Per-request timeouts are applied with a linked token instead.
        client.Timeout = System.Threading.Timeout.InfiniteTimeSpan;
    }

    public async Task<byte[]> SendAsync(HttpRequest request, CancellationToken cancellationToken = default)
    {
        using var message = new HttpRequestMessage(request.Method, request.Url);
        string? contentType = null;
        foreach (var (name, value) in request.Headers)
        {
            if (string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase)) { contentType = value; continue; }
            message.Headers.TryAddWithoutValidation(name, value);
        }
        // Use Salon's default unless the caller set its own.
        if (!request.Headers.Keys.Any(k => string.Equals(k, "User-Agent", StringComparison.OrdinalIgnoreCase)))
            message.Headers.TryAddWithoutValidation("User-Agent", SalonHttp.UserAgent);
        if (request.Body is not null)
        {
            message.Content = new ByteArrayContent(request.Body);
            if (contentType is not null) message.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(request.Timeout ?? SalonHttp.Timeout);
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(message, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The request to {request.Url.Host} timed out.");
        }
        using (response)
        {
            var status = (int)response.StatusCode;
            if (status is < 200 or >= 300) throw SourceException.HttpStatus(status);
            return await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
        }
    }

    public void Dispose() => client.Dispose();
}
