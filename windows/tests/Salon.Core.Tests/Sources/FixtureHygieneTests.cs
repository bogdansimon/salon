using System.Text.RegularExpressions;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Sources;

/// <summary>Guards the public repo: recorded fixtures must never carry API keys or personal paths.
/// If this fails, run <c>python3 scripts/scrub-fixtures.py</c>. Port of <c>FixtureHygieneTests.swift</c>;
/// it also covers the shared vectors under <c>Fixtures/Vectors</c>.</summary>
public sealed class FixtureHygieneTests
{
    private static List<(string Name, string Text)> FixtureTexts()
    {
        var files = Directory.GetFiles(Fixtures.Directory, "*", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        return files.Select(path => (Path.GetRelativePath(Fixtures.Directory, path), File.ReadAllText(path))).ToList();
    }

    [Fact]
    public void NoAPIKeysInURLs()
    {
        var pattern = new Regex("(?i)[?&](api_key|apikey|wskey|key|access_token)=(?!REDACTED)[^&\"\\s]+");
        foreach (var (name, text) in FixtureTexts())
            Assert.False(pattern.IsMatch(text), $"{name} contains an API key in a URL");
    }

    [Fact]
    public void NoAPIKeysInFieldsOrHeaders()
    {
        var pattern = new Regex("(?i)\"(api_key|apikey|wskey|x-api-key|authorization)\"\\s*:\\s*\"(?!REDACTED)[^\"]+\"");
        foreach (var (name, text) in FixtureTexts())
            Assert.False(pattern.IsMatch(text), $"{name} contains a key field");
    }

    [Fact]
    public void NoDemoOrPersonalKeys()
    {
        foreach (var (name, text) in FixtureTexts())
            Assert.False(text.Contains("DEMO_KEY", StringComparison.Ordinal), $"{name} contains DEMO_KEY");
    }

    [Fact]
    public void NoPersonalPaths()
    {
        var pattern = new Regex("/Users/[A-Za-z0-9._-]+");
        foreach (var (name, text) in FixtureTexts())
            Assert.False(pattern.IsMatch(text), $"{name} contains a home path");
    }
}
