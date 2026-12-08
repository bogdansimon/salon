using System.Text;
using System.Text.Json;
using Salon.Core.Models;
using Salon.Core.Selection;
using Salon.Core.Sources;
using Salon.Core.Support;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Selection;

/// <summary>Port of <c>WikipediaLinksTests.swift</c>. <c>testArtistDetailsSplit</c> tests the
/// <c>ArtistDetails</c> model (Models area), not the links, so it lives with that port.</summary>
public sealed class WikipediaLinksTests
{
    // MARK: Tiny Wikidata replies

    private static string Item(string id) =>
        "{\"mainsnak\":{\"datavalue\":{\"type\":\"wikibase-entityid\",\"value\":{\"id\":\"" + id + "\"}}}}";

    private static string Time(int year) =>
        "{\"mainsnak\":{\"datavalue\":{\"type\":\"time\",\"value\":{\"time\":\"+" + year + "-00-00T00:00:00Z\"}}}}";

    private static string Entity(string label, string[]? aliases = null, Dictionary<string, string[]>? claims = null, string? enwiki = null)
    {
        var aliasJson = string.Join(",", (aliases ?? []).Select(a => $$"""{"value":"{{a}}"}"""));
        var claimJson = string.Join(",", (claims ?? []).Select(c => $"\"{c.Key}\":[{string.Join(",", c.Value)}]"));
        var sitelinks = enwiki is null ? "" : "\"sitelinks\":{\"enwiki\":{\"title\":\"" + enwiki + "\"}},";
        return "{" + sitelinks + "\"labels\":{\"en\":{\"value\":\"" + label + "\"}},\"aliases\":{\"en\":[" + aliasJson
            + "]},\"claims\":{" + claimJson + "}}";
    }

    private static byte[] Entities(params (string Id, string Json)[] pairs) =>
        Encoding.UTF8.GetBytes($"{{\"entities\":{{{string.Join(",", pairs.Select(p => $"\"{p.Id}\":{p.Json}"))}}}}}");

    private static byte[] Data(string json) => Encoding.UTF8.GetBytes(json);

    private static WBEntity Decode(string json) => JsonSerializer.Deserialize<WBEntity>(json, SalonJson.Lenient)!;

    private static string Rembrandt => Entity("Rembrandt",
        claims: new() { ["P31"] = [Item("Q5")], ["P106"] = [Item("Q1028181")], ["P569"] = [Time(1606)], ["P570"] = [Time(1669)] },
        enwiki: "Rembrandt");

    private static Artwork Work(string title, string? artist, string? details, string? date = null) => new()
    {
        Id = "rijks:1", SourceId = new SourceId("rijks"), Title = title, Artist = artist, ArtistDetails = details, Date = date,
        Museum = "Rijksmuseum, Amsterdam", ImageUrl = new Uri("https://example.org/a.jpg"),
    };

    // MARK: Search path

    [Fact]
    public async Task LinksArtistAndWorkFoundBySearch()
    {
        var http = new FixtureHttpClient()
            .OnData("wbsearchentities", Data("""{"search":[{"id":"Q5598"},{"id":"Q62743087"}]}"""))
            .OnData("ids=Q5598|Q62743087", Entities(
                ("Q5598", Rembrandt),
                ("Q62743087", Entity("Rembrandt van Rijn", claims: new() { ["P31"] = [Item("Q3305213")] }))))
            .OnData("list=search", Data("""{"query":{"search":[{"title":"Q219831"},{"title":"Q119877393"}]}}"""))
            .OnData("ids=Q219831|Q119877393", Entities(
                ("Q219831", Entity("The Night Watch", aliases: ["Night Watch"], claims: new() { ["P170"] = [Item("Q5598")], ["P571"] = [Time(1642)] },
                    enwiki: "The Night Watch")),
                ("Q119877393", Entity("The Night Watch", claims: new() { ["P170"] = [Item("Q5598")], ["P571"] = [Time(1700)] }))));

        var work = Work("Night Watch, Militia Company of District II under the Command of Captain Frans Banninck Cocq",
            "Rembrandt van Rijn", "Dutch, 1606–1669", "1642");
        var linked = await new WikipediaLinks(http).EnrichAsync(work);

        Assert.Equal("https://en.wikipedia.org/wiki/Rembrandt", linked.ArtistWikipediaUrl?.AbsoluteUri);
        Assert.Equal("https://en.wikipedia.org/wiki/The_Night_Watch", linked.TitleWikipediaUrl?.AbsoluteUri);
        Assert.Equal("Q219831", linked.WikidataId); // the year picks the original over the copy
        Assert.Contains(http.RequestUrls(), url => url.Contains("haswbstatement:P170=Q5598", StringComparison.Ordinal)); // works are searched by that artist only
    }

    [Fact]
    public async Task VersionsSharingOneArticleLinkIt()
    {
        string Version(int year) => Entity("Sunflowers", claims: new() { ["P170"] = [Item("Q5598")], ["P571"] = [Time(year)] },
            enwiki: "Sunflowers (Van Gogh series)");
        var http = new FixtureHttpClient()
            .OnData("wbsearchentities", Data("""{"search":[{"id":"Q5598"}]}"""))
            .OnData("ids=Q5598", Entities(("Q5598", Rembrandt)))
            .OnData("list=search", Data("""{"query":{"search":[{"title":"Q1"},{"title":"Q2"}]}}"""))
            .OnData("ids=Q1|Q2", Entities(("Q1", Version(1888)), ("Q2", Version(1889))));

        var linked = await new WikipediaLinks(http).EnrichAsync(Work("Sunflowers", "Rembrandt", null));

        Assert.Equal("https://en.wikipedia.org/wiki/Sunflowers_(Van_Gogh_series)", linked.TitleWikipediaUrl?.AbsoluteUri);
    }

    [Fact]
    public async Task NoLinkWhenLifeDatesDisagree()
    {
        var http = new FixtureHttpClient()
            .OnData("wbsearchentities", Data("""{"search":[{"id":"Q5598"}]}"""))
            .OnData("wbgetentities", Entities(("Q5598", Rembrandt)));

        var linked = await new WikipediaLinks(http).EnrichAsync(Work("A Mill", "Rembrandt", "American, 1950–2010"));

        Assert.Null(linked.ArtistWikipediaUrl);
        Assert.Null(linked.TitleWikipediaUrl);
    }

    [Fact]
    public async Task NoArtistLinkWhenTwoArtistsShareTheNameAndThereAreNoDates()
    {
        string Painter(int born) => Entity("Jan Brueghel",
            claims: new() { ["P31"] = [Item("Q5")], ["P106"] = [Item("Q1028181")], ["P569"] = [Time(born)] }, enwiki: $"Jan Brueghel {born}");
        var http = new FixtureHttpClient()
            .OnData("wbsearchentities", Data("""{"search":[{"id":"Q1"},{"id":"Q2"}]}"""))
            .OnData("wbgetentities", Entities(("Q1", Painter(1568)), ("Q2", Painter(1601))));

        var linked = await new WikipediaLinks(http).EnrichAsync(Work("Flowers", "Jan Brueghel", null));

        Assert.Null(linked.ArtistWikipediaUrl);
    }

    [Fact]
    public async Task KnownWikidataIDLinksBothWithoutSearching()
    {
        var http = new FixtureHttpClient()
            .OnData("ids=Q467376", Entities(("Q467376", Entity("Officer and Laughing Girl", claims: new() { ["P170"] = [Item("Q41264")] }, enwiki: "Officer and Laughing Girl"))))
            .OnData("ids=Q41264", Entities(("Q41264", Entity("Johannes Vermeer", claims: new() { ["P31"] = [Item("Q5")] }, enwiki: "Johannes Vermeer"))));
        var work = Work("Officer and Laughing Girl", "Johannes Vermeer", "Dutch, 1632–1675") with { WikidataId = "Q467376" };

        var linked = await new WikipediaLinks(http).EnrichAsync(work);

        Assert.Equal("https://en.wikipedia.org/wiki/Officer_and_Laughing_Girl", linked.TitleWikipediaUrl?.AbsoluteUri);
        Assert.Equal("https://en.wikipedia.org/wiki/Johannes_Vermeer", linked.ArtistWikipediaUrl?.AbsoluteUri);
        Assert.DoesNotContain(http.RequestUrls(), url => url.Contains("search", StringComparison.Ordinal));
        Assert.Equal("https://en.wikipedia.org/wiki/Rijksmuseum", linked.MuseumWikipediaUrl?.AbsoluteUri);
        Assert.Equal("Dutch, 1632–1675", linked.ArtistDetails); // the museum's own dates are kept
    }

    [Fact]
    public async Task MissingArtistDatesComeFromWikidata()
    {
        var http = new FixtureHttpClient()
            .OnData("ids=Q1", Entities(("Q1", Entity("Saul and David", claims: new() { ["P170"] = [Item("Q5598")] }))))
            .OnData("ids=Q5598", Entities(("Q5598", Rembrandt)));
        var work = Work("Saul and David", "Rembrandt", null) with { WikidataId = "Q1" };

        var linked = await new WikipediaLinks(http).EnrichAsync(work);

        Assert.Equal("1606–1669", linked.ArtistDetails);
    }

    [Fact]
    public async Task MuseumFoundByNameMustBeAnInstitution()
    {
        var http = new FixtureHttpClient()
            .OnData("wbsearchentities", Data("""{"search":[{"id":"Q9","label":"Hirshhorn","description":"surname"},{"id":"Q1192","label":"Hirshhorn Museum and Sculpture Garden","description":"art museum in Washington, D.C."}]}"""))
            .OnData("ids=Q1192", Entities(("Q1192", Entity("Hirshhorn Museum and Sculpture Garden", enwiki: "Hirshhorn Museum and Sculpture Garden"))));

        var url = await new WikipediaLinks(http).MuseumUrlAsync("Hirshhorn Museum and Sculpture Garden", work: null);

        Assert.Equal("https://en.wikipedia.org/wiki/Hirshhorn_Museum_and_Sculpture_Garden", url?.AbsoluteUri);
    }

    [Fact]
    public async Task NetworkFailureLeavesArtworkUnlinked()
    {
        var work = Work("The Night Watch", "Rembrandt", null);
        var linked = await new WikipediaLinks(new FixtureHttpClient()).EnrichAsync(work);
        Assert.NotNull(linked.MuseumWikipediaUrl); // a known museum needs no network
        linked = linked with { MuseumWikipediaUrl = null };
        Assert.Equal(work, linked);
    }

    // MARK: Checks

    [Fact]
    public void LifeDates()
    {
        var person = Decode(Rembrandt);
        Assert.True(WikipediaLinks.LifeMatches(person, "Dutch, Leiden 1606–1669 Amsterdam"));
        Assert.True(WikipediaLinks.LifeMatches(person, "Dutch, 1606/07–1669"));
        Assert.True(WikipediaLinks.LifeMatches(person, "born 1606"));
        Assert.True(WikipediaLinks.LifeMatches(person, "active 1625–1665"));
        Assert.True(WikipediaLinks.LifeMatches(person, "Dutch"));
        Assert.False(WikipediaLinks.LifeMatches(person, "Dutch, 1632–1675"));
        Assert.False(WikipediaLinks.LifeMatches(person, "active 1700–1720"));
    }

    [Fact]
    public void TitleMatching()
    {
        Assert.True(WikipediaLinks.TitleMatches("The Night-Watch", ["Night Watch"]));
        Assert.True(WikipediaLinks.TitleMatches("Night Watch, Militia Company of District II", ["The Night Watch"]));
        Assert.True(WikipediaLinks.TitleMatches("Les Demoiselles d’Avignon", ["Les Demoiselles d'Avignon"]));
        Assert.False(WikipediaLinks.TitleMatches("Portrait of a Woman", ["Portrait of a Man"]));
    }

    [Fact]
    public void NamedArtist()
    {
        Assert.True(WikipediaLinks.IsNamedArtist("Vincent van Gogh"));
        foreach (var name in new[] { "Workshop of Rubens", "Unknown artist", "After Raphael", "Rembrandt and pupils", "Circle of Titian", null })
            Assert.False(WikipediaLinks.IsNamedArtist(name), name ?? "nil");
    }
}
