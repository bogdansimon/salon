using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Salon.Core.Models;
using Salon.Core.Selection;
using Salon.Core.Sources;
using Salon.Core.Support;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Sources;

/// <summary>Each adapter against recorded, scrubbed responses (no live calls). Port of <c>SourceAdapterTests.swift</c>.</summary>
public sealed class SourceAdapterTests
{
    private static readonly ArtworkQuery Paintings = new()
    {
        ObjectTypes = new HashSet<ObjectType> { ObjectType.Painting },
        HighlightsOnly = true,
    };

    private static List<SmkItem> SmkItems() =>
        JsonSerializer.Deserialize<SmkSearch>(Fixtures.Data("smk_search.json"), SalonJson.Lenient)!.Items ?? [];

    [Fact]
    public async Task Met()
    {
        var http = new FixtureHttpClient()
            .On("/v1.1/search", "met_search.json")
            .On("/v1/objects/", "met_object.json");

        var artwork = await new MetSource(http).RandomArtworkAsync(Paintings);

        Assert.Equal("met:436535", artwork.Id);
        Assert.Equal("Wheat Field with Cypresses", artwork.Title);
        Assert.Equal("Vincent van Gogh", artwork.Artist);
        Assert.Equal("1889", artwork.Date);
        Assert.Equal("73.2 × 93.4 cm", artwork.Dimensions);
        Assert.Equal("Q18689458", artwork.WikidataId);
        Assert.Equal("images.metmuseum.org", artwork.ImageUrl.Host);
        Assert.Null(artwork.Summary); // The Met has no descriptions; Wikipedia fills them in later
        var search = http.RequestUrls()[0];
        Assert.Contains("isHighlight=true", search);
        Assert.Contains("medium=Paintings", search);
    }

    [Fact]
    public async Task ArtInstitute()
    {
        var http = new FixtureHttpClient().On("api.artic.edu/api/v1/artworks/search", "aic_search.json");

        var artwork = await new ArtInstituteSource(http).RandomArtworkAsync(Paintings);

        Assert.Equal("aic:28560", artwork.Id);
        Assert.Equal("The Bedroom", artwork.Title);
        Assert.Equal("Vincent van Gogh", artwork.Artist);
        Assert.Equal("Dutch, 1853–1890", artwork.ArtistDetails);
        Assert.Equal("73.6 × 92.3 cm", artwork.Dimensions);
        Assert.Equal(3000, artwork.ReportedPixelSize?.LongSide); // IIIF is capped at 3000 px
        Assert.EndsWith("/full/3000,/0/default.jpg", artwork.ImageUrl.AbsoluteUri);
        Assert.Equal(SalonHttp.UserAgent, artwork.ImageRequestHeaders?["AIC-User-Agent"]);
        var summary = Assert.IsType<string>(artwork.Summary);
        Assert.DoesNotContain("<p>", summary); // HTML is stripped
        Assert.StartsWith("Perhaps the most famous depiction of a bedroom", summary);
    }

    [Fact]
    public async Task ArtInstituteSendsHighlightFilter()
    {
        var http = new FixtureHttpClient().On("api.artic.edu", "aic_search.json");
        await new ArtInstituteSource(http).RandomArtworkAsync(Paintings);
        var body = Encoding.UTF8.GetString(Assert.IsType<byte[]>(http.Requests[0].Body));
        Assert.Contains("is_boosted", body);
        Assert.Contains("is_public_domain", body);
    }

    [Fact]
    public async Task Cleveland()
    {
        var http = new FixtureHttpClient().On("openaccess-api.clevelandart.org", "cma_search.json");

        var artwork = await new ClevelandSource(http).RandomArtworkAsync(Paintings);

        Assert.Equal("cma:135382", artwork.Id);
        Assert.Equal("The Red Kerchief", artwork.Title);
        Assert.Equal("Claude Monet", artwork.Artist);
        Assert.Equal("French, 1840–1926", artwork.ArtistDetails);
        Assert.Equal("Oil on fabric", artwork.Medium);
        Assert.Equal("99 × 79.8 cm", artwork.Dimensions);
        Assert.Equal(new PixelSize(2732, 3400), artwork.ReportedPixelSize);
        Assert.True(artwork.Summary?.StartsWith("Madame Monet’s red cape", StringComparison.Ordinal) ?? false, "did_you_know is preferred");
        Assert.Contains("highlight=1", http.RequestUrls()[0]);
    }

    [Fact]
    public async Task RijksmuseumWalksCatalogueThenParsesLinkedArt()
    {
        var http = new FixtureHttpClient()
            .On("pageToken=", "rijks_search_last.json")
            .On("data.rijksmuseum.nl/search/collection", "rijks_search_first.json")
            .On("id.rijksmuseum.nl/", "rijks_object.json");
        var store = new MemoryCatalogStore();

        var source = new RijksmuseumSource(http, store);
        var ids = await source.FetchAllIdsAsync();
        Assert.True(ids.Count > 100, "first page (100) plus the last page");

        var artwork = await source.RandomArtworkAsync(Paintings);
        Assert.Equal("Cat at Play", artwork.Title);
        Assert.Equal("Henriëtte Ronner", artwork.Artist);
        Assert.Equal("Oil on panel", artwork.Medium);
        Assert.Equal("c. 1860 - c. 1878", artwork.Date);
        Assert.Equal("https://www.rijksmuseum.nl/en/collection/SK-A-3089", artwork.ObjectUrl?.AbsoluteUri);
        Assert.Equal("iiif.micr.io", artwork.ImageUrl.Host);
        Assert.True(artwork.Summary?.StartsWith("A young cat plays with dominoes", StringComparison.Ordinal) ?? false);
        Assert.True(store.Files.ContainsKey("rijksmuseum-paintings"), "catalogue is cached");
    }

    [Fact]
    public async Task RijksmuseumOffersPaintingsOnly()
    {
        var source = new RijksmuseumSource(new FixtureHttpClient(), new MemoryCatalogStore());
        var error = await Assert.ThrowsAsync<SourceException>(() => source.RandomArtworkAsync(new ArtworkQuery
        {
            ObjectTypes = new HashSet<ObjectType> { ObjectType.Print },
            HighlightsOnly = false,
        }));
        Assert.Equal(SourceErrorKind.NoMatchingWorks, error.Kind);
    }

    [Fact]
    public async Task SMKUsesExhibitionHistoryAsHighlight()
    {
        var http = new FixtureHttpClient().On("api.smk.dk", "smk_search.json");

        var artwork = await new SMKSource(http).RandomArtworkAsync(Paintings);

        Assert.StartsWith("smk:", artwork.Id);
        Assert.Equal("SMK – National Gallery of Denmark, Copenhagen", artwork.Museum);
        Assert.NotNull(artwork.ReportedPixelSize);
        var picked = SmkItems().First(item => $"smk:{item.ObjectNumber}" == artwork.Id);
        Assert.True(picked.HasExhibitionHistory);
    }

    [Fact]
    public void SMKCapsLargeImagesThroughIIIF()
    {
        var items = SmkItems();
        foreach (var artwork in items.Select(item => item.Artwork).OfType<Artwork>())
            Assert.True((artwork.ReportedPixelSize?.LongSide ?? 0) <= SmkItem.MaxLongSide);
        var large = items.First(item =>
            Math.Max(item.ImageWidth ?? 0, item.ImageHeight ?? 0) > SmkItem.MaxLongSide && item.ImageIiifId is not null);
        Assert.EndsWith("/full/!5120,5120/0/default.jpg", Assert.IsType<Artwork>(large.Artwork).ImageUrl.AbsoluteUri);
    }

    [Fact]
    public void SMKArtistDetails()
    {
        var item = SmkItems()[0];
        var maker = Assert.IsType<SmkItem.Production>(item.Productions?.FirstOrDefault());
        Assert.NotNull(SmkItem.Name(maker));
        Assert.Matches(new Regex("[0-9]{4}–[0-9]{4}"), SmkItem.Details(maker) ?? "");
    }

    [Fact]
    public async Task Wikidata()
    {
        var http = new FixtureHttpClient()
            .On("query.wikidata.org/sparql", "wikidata_sparql.json")
            .On("props=labels|claims", "wikidata_entity.json")
            .On("wbgetentities", "wikidata_labels.json")
            .On("commons.wikimedia.org", "commons_imageinfo.json");

        var source = new WikidataSource(http, new MemoryCatalogStore());
        var catalog = await source.FetchCatalogAsync();
        Assert.Equal(3, catalog.Count);
        Assert.Contains(catalog, e => e.Id == "Q12418" && e.Sitelinks > 100); // Mona Lisa

        var entry = catalog.First(e => e.Id == "Q467376");
        var artwork = Assert.IsType<Artwork>(await source.ArtworkAsync(entry));
        Assert.Equal("Officer and Laughing Girl", artwork.Title);
        Assert.Equal("Johannes Vermeer", artwork.Artist);
        Assert.Equal("The Frick Collection", artwork.Museum);
        Assert.Equal("1658", artwork.Date);
        Assert.Equal("Oil paint", artwork.Medium);
        Assert.Equal("50.5 × 46 cm", artwork.Dimensions);
        Assert.Equal(new PixelSize(4096, 4462), artwork.ReportedPixelSize);
        Assert.Equal("Q467376", artwork.WikidataId);
    }

    [Fact]
    public async Task WikipediaSummaryFillsMissingDescription()
    {
        var http = new FixtureHttpClient()
            .On("wbgetentities", "wikidata_entity.json")
            .On("en.wikipedia.org/api/rest_v1/page/summary/", "wikipedia_summary.json");
        var bare = new Artwork
        {
            Id = "x:1", SourceId = MetSource.SourceId, Title = "Officer and Laughing Girl", Museum = "The Frick Collection",
            WikidataId = "Q467376", ImageUrl = new Uri("https://example.org/a.jpg"),
        };

        var enriched = await new WikipediaSummary(http).EnrichAsync(bare);

        Assert.Equal("Wikipedia", enriched.SummaryCredit);
        Assert.Equal("https://en.wikipedia.org/wiki/Officer_and_Laughing_Girl", enriched.SummaryUrl?.AbsoluteUri);
        Assert.True(enriched.Summary?.StartsWith("Officer and Laughing Girl", StringComparison.Ordinal) ?? false);
        Assert.EndsWith("/Officer_and_Laughing_Girl", http.RequestUrls()[^1]);
    }
}
