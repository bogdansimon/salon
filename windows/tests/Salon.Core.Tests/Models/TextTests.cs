using Salon.Core.Models;
using Salon.Core.Support;

namespace Salon.Core.Tests.Models;

/// <summary>Port of <c>TextTests</c> in <c>CoreLogicTests.swift</c> and <c>testArtistDetailsSplit</c> in
/// <c>WikipediaLinksTests.swift</c>.</summary>
public class TextTests
{
    [Fact]
    public void SplitArtist()
    {
        Assert.Equal("Vincent van Gogh", Text.SplitArtist("Vincent van Gogh (Dutch, 1853–1890)").Name);
        Assert.Equal("Dutch, 1853–1890", Text.SplitArtist("Vincent van Gogh (Dutch, 1853–1890)").Details);
        Assert.Equal("French, 1859–1891", Text.SplitArtist("Georges Seurat\nFrench, 1859–1891").Details);
        Assert.Null(Text.SplitArtist("Anonymous").Details);
    }

    [Fact]
    public void Plain()
    {
        Assert.Equal("One & two\n\nThree", Text.Plain("<p>One &amp; two</p><p>Three</p>"));
        Assert.Null(Text.Plain("<p> </p>"));
    }

    [Theory]
    [InlineData("Dutch, Zundert 1853–1890 Auvers-sur-Oise", "1853–1890", "Dutch")]
    [InlineData("Dutch, 1606/07–1669", "1606–1669", "Dutch")]
    [InlineData("American, born Germany, 1830–1902", "1830–1902", "American")]
    [InlineData("Danish, born 1843", "born 1843", "Danish")]
    [InlineData("Flemish, active 1620–1650", "active 1620–1650", "Flemish")]
    [InlineData("Dutch, ca. 1600–1650", "c. 1600–1650", "Dutch")]
    [InlineData("1606–1669", "1606–1669", null)]
    [InlineData("French", null, "French")]
    [InlineData(null, null, null)]
    public void ArtistDetailsSplit(string? details, string? lifespan, string? nationality)
    {
        var split = new ArtistDetails(details);
        Assert.Equal(lifespan, split.Lifespan);
        Assert.Equal(nationality, split.Nationality);
    }
}
