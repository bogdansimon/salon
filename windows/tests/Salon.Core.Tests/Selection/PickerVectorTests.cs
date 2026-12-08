using System.Text.Json;
using Salon.Core.Models;
using Salon.Core.Selection;
using Salon.Core.Sources;
using Salon.Core.Storage;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Selection;

/// <summary>The shared <c>picker.json</c> vectors: which sources <c>CandidateOrder</c> keeps (compared as a sorted
/// set, since the order is shuffled), and the preferred-first rule.</summary>
public sealed class PickerVectorTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "salon-picker-vectors-" + Guid.NewGuid().ToString("N"));

    public static TheoryData<string> Cases => Vectors.Names("picker");

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    private static HashSet<string> Strings(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? value.EnumerateArray().Select(v => v.GetString()!).ToHashSet() : [];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Case(string name)
    {
        var c = Vectors.Case("picker", name);
        var sources = c.Input.GetProperty("sources").EnumerateArray().Select(s => (IArtSource)new StubSource(
            s.GetProperty("id").GetString()!,
            types: s.GetProperty("supportedTypes").EnumerateArray().Select(t => ObjectTypeExtensions.FromRawValue(t.GetString())!.Value).ToArray(),
            needsKey: s.GetProperty("requiresApiKey").GetBoolean())).ToList();
        var r = c.Input.GetProperty("request");
        var apiKeys = new Dictionary<SourceId, string>();
        if (r.TryGetProperty("apiKeys", out var keys))
            foreach (var key in keys.EnumerateObject()) apiKeys[new SourceId(key.Name)] = key.Value.GetString()!;
        SourceId? preferred = r.TryGetProperty("preferredSource", out var p) ? new SourceId(p.GetString()!) : (SourceId?)null;
        var request = new ArtworkPicker.Request
        {
            ObjectTypes = Strings(r, "objectTypes").Select(t => ObjectTypeExtensions.FromRawValue(t)!.Value).ToHashSet(),
            HighlightsOnly = false,
            EnabledSources = Strings(r, "enabledSources").Select(id => new SourceId(id)).ToHashSet(),
            ExcludedIds = new HashSet<string>(),
            ApiKeys = apiKeys,
            PreferredSource = preferred,
            AvoidedSources = Strings(r, "avoidedSources").Select(id => new SourceId(id)).ToHashSet(),
            FailingSources = Strings(r, "failingSources").Select(id => new SourceId(id)).ToHashSet(),
        };
        var picker = new ArtworkPicker(sources, new FixtureHttpClient(), new ImageCache(directory));

        var order = picker.CandidateOrder(request).Select(s => s.Id.RawValue).ToList();

        var eligible = c.Expected.GetProperty("eligible").EnumerateArray().Select(v => v.GetString()!).ToList();
        Assert.Equal(eligible, order.Order(StringComparer.Ordinal).ToList());
        if (c.Expected.TryGetProperty("first", out var first))
        {
            if (first.ValueKind == JsonValueKind.String)
                Assert.Equal(first.GetString(), order.FirstOrDefault());
            else
                Assert.DoesNotContain(preferred?.RawValue, order); // no preference: the preferred source isn't eligible
        }
    }
}
