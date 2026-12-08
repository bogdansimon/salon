using System.Text.Json.Serialization;
using Salon.Core.Models;
using Salon.Core.Sources;
using Salon.Core.Support;

namespace Salon.Core.Selection;

/// <summary>Fills in a description when the museum has none: Wikidata id → English
/// Wikipedia article → its REST summary. Port of <c>WikipediaSummary.swift</c>.</summary>
public sealed class WikipediaSummary(IHttpClient http)
{
    public async Task<string?> SummaryAsync(string wikidataId, CancellationToken cancellationToken = default) =>
        (await ArticleAsync(wikidataId, cancellationToken).ConfigureAwait(false))?.Text;

    /// <summary>The summary text and the article it came from.</summary>
    internal async Task<(string Text, Uri Url)?> ArticleAsync(string wikidataId, CancellationToken cancellationToken = default)
    {
        try
        {
            var entities = await http.JsonAsync<WBEntities>(SalonHttp.Get(SalonHttp.MakeUrl("https://www.wikidata.org/w/api.php", new Dictionary<string, string>
            {
                ["action"] = "wbgetentities", ["format"] = "json", ["ids"] = wikidataId, ["props"] = "sitelinks", ["sitefilter"] = "enwiki",
            })), cancellationToken).ConfigureAwait(false);
            if (entities.Entities.GetValueOrDefault(wikidataId)?.EnglishWikipediaUrl() is not { } page) return null;
            var summaryUrl = new Uri($"https://en.wikipedia.org/api/rest_v1/page/summary/{LastPathComponentEncoded(page)}");
            var summary = await http.JsonAsync<RestSummary>(SalonHttp.Get(summaryUrl), cancellationToken).ConfigureAwait(false);
            if (Text.Clean(summary.Extract) is not { } text) return null;
            return (text, page);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Returns the artwork with <c>Summary</c> filled from Wikipedia when it was missing.</summary>
    public async Task<Artwork> EnrichAsync(Artwork artwork, CancellationToken cancellationToken = default)
    {
        if (artwork.Summary is not null || artwork.WikidataId is not { } id
            || await ArticleAsync(id, cancellationToken).ConfigureAwait(false) is not { } found) return artwork;
        return artwork with { Summary = found.Text, SummaryCredit = "Wikipedia", SummaryUrl = found.Url };
    }

    /// <summary>The last path segment still percent-encoded ("Saul_and_David_(Rembrandt)").</summary>
    private static string LastPathComponentEncoded(Uri url) => url.AbsoluteUri.Split('/')[^1];
}

internal sealed class RestSummary
{
    [JsonPropertyName("extract")] public string? Extract { get; init; }
}
