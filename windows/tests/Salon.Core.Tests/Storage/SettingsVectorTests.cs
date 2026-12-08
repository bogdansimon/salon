using System.Globalization;
using System.Text.Json;
using Salon.Core.Storage;
using Salon.Core.Support;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Storage;

/// <summary><c>settings.json</c>: raw documents and the settings they decode to, compared as the re-encoded
/// document (every key). <c>"platformDefault"</c> for nextShortcut is this platform's default shortcut.</summary>
public class SettingsVectorTests
{
    public static TheoryData<string> Cases => Vectors.Names("settings");

    [Theory, MemberData(nameof(Cases))]
    public void Vector(string name)
    {
        var c = Vectors.Case("settings", name);
        var settings = JsonSerializer.Deserialize<AppSettings>(c.Input.GetProperty("document").GetRawText(), SalonJson.Options)!;
        using var actual = JsonDocument.Parse(SalonJson.Serialize(settings));
        using var expected = JsonDocument.Parse(WithPlatformDefault(c.Expected));
        var differences = new List<string>();
        JsonTree.Compare(expected.RootElement, actual.RootElement, "$", differences);
        Assert.True(differences.Count == 0, $"{name}:\n{string.Join("\n", differences)}\nactual: {actual.RootElement}");
    }

    private static string WithPlatformDefault(JsonElement expected)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var property in expected.EnumerateObject())
            {
                writer.WritePropertyName(property.Name);
                if (property.Name == "nextShortcut" && property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() == "platformDefault")
                    JsonSerializer.Serialize(writer, GlobalShortcut.DefaultNext, SalonJson.Options);
                else property.Value.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }
}

/// <summary>Structural JSON comparison: same keys, same array order, numbers compared as doubles.</summary>
internal static class JsonTree
{
    public static void Compare(JsonElement expected, JsonElement actual, string path, List<string> differences)
    {
        if (expected.ValueKind != actual.ValueKind && !(IsBool(expected) && IsBool(actual)))
        {
            differences.Add($"{path}: expected {expected.ValueKind} {expected}, got {actual.ValueKind} {actual}");
            return;
        }
        switch (expected.ValueKind)
        {
            case JsonValueKind.Object:
                var expectedKeys = expected.EnumerateObject().Select(p => p.Name).ToHashSet();
                var actualKeys = actual.EnumerateObject().Select(p => p.Name).ToHashSet();
                foreach (var missing in expectedKeys.Except(actualKeys)) differences.Add($"{path}.{missing}: missing");
                foreach (var extra in actualKeys.Except(expectedKeys)) differences.Add($"{path}.{extra}: unexpected");
                foreach (var key in expectedKeys.Intersect(actualKeys))
                    Compare(expected.GetProperty(key), actual.GetProperty(key), $"{path}.{key}", differences);
                break;
            case JsonValueKind.Array:
                var e = expected.EnumerateArray().ToList();
                var a = actual.EnumerateArray().ToList();
                if (e.Count != a.Count) { differences.Add($"{path}: expected {e.Count} items, got {a.Count}"); return; }
                for (var i = 0; i < e.Count; i++) Compare(e[i], a[i], $"{path}[{i}]", differences);
                break;
            case JsonValueKind.Number:
                if (Math.Abs(expected.GetDouble() - actual.GetDouble()) > 1e-12)
                    differences.Add($"{path}: expected {expected.GetDouble().ToString(CultureInfo.InvariantCulture)}, got {actual.GetDouble().ToString(CultureInfo.InvariantCulture)}");
                break;
            case JsonValueKind.String:
                if (expected.GetString() != actual.GetString()) differences.Add($"{path}: expected \"{expected.GetString()}\", got \"{actual.GetString()}\"");
                break;
            case JsonValueKind.True or JsonValueKind.False:
                if (expected.GetBoolean() != actual.GetBoolean()) differences.Add($"{path}: expected {expected}, got {actual}");
                break;
        }
    }

    private static bool IsBool(JsonElement e) => e.ValueKind is JsonValueKind.True or JsonValueKind.False;
}
