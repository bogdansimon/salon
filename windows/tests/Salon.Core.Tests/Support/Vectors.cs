using System.Text.Json;

namespace Salon.Core.Tests.Support;

/// <summary>One case from <c>SalonCoreTests/Fixtures/Vectors/&lt;area&gt;.json</c>:
/// <c>{ "name", "input", "expected", "tolerance"? }</c>. The Swift suite reads the same files.</summary>
public sealed record VectorCase(string Name, JsonElement Input, JsonElement Expected, double? Tolerance)
{
    public override string ToString() => Name;
}

public static class Vectors
{
    public static string Directory => Path.Combine(Fixtures.Directory, "Vectors");

    /// <summary>Every case in <c>&lt;file&gt;.json</c>.</summary>
    public static IReadOnlyList<VectorCase> Load(string file)
    {
        var path = Path.Combine(Directory, file.EndsWith(".json", StringComparison.Ordinal) ? file : file + ".json");
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var cases = new List<VectorCase>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var name = item.GetProperty("name").GetString() ?? "";
            var input = item.TryGetProperty("input", out var i) ? i.Clone() : default;
            var expected = item.TryGetProperty("expected", out var e) ? e.Clone() : default;
            double? tolerance = item.TryGetProperty("tolerance", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetDouble() : null;
            cases.Add(new VectorCase(name, input, expected, tolerance));
        }
        if (cases.Count == 0) throw new InvalidOperationException($"{file} has no cases.");
        return cases;
    }

    /// <summary>xUnit <c>[MemberData]</c> rows: one row per case name, so each case reports on its own.</summary>
    public static TheoryData<string> Names(string file)
    {
        var data = new TheoryData<string>();
        foreach (var c in Load(file)) data.Add(c.Name);
        return data;
    }

    public static VectorCase Case(string file, string name) => Load(file).Single(c => c.Name == name);

    /// <summary>|actual − expected| ≤ tolerance (default 1e-6).</summary>
    public static void Near(double expected, double actual, double? tolerance, string what)
    {
        var tol = tolerance ?? 1e-6;
        Assert.True(Math.Abs(expected - actual) <= tol, $"{what}: expected {expected} ± {tol}, got {actual}");
    }
}
