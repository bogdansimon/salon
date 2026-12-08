using System.Text.Json;
using Salon.Core.Selection;
using Salon.Core.Sources;
using Salon.Core.Tests.Support;

namespace Salon.Core.Tests.Selection;

/// <summary><c>health.json</c>: status, failures and latency after a sequence of successes and failures.</summary>
public class HealthVectorTests
{
    public static TheoryData<string> Cases => Vectors.Names("health");

    [Theory, MemberData(nameof(Cases))]
    public void Vector(string name)
    {
        var c = Vectors.Case("health", name);
        var health = new SourceHealth();
        foreach (var e in c.Input.GetProperty("events").EnumerateArray())
        {
            var latency = e.TryGetProperty("latency", out var l) && l.ValueKind == JsonValueKind.Number ? TimeSpan.FromSeconds(l.GetDouble()) : (TimeSpan?)null;
            switch (e.GetProperty("event").GetString())
            {
                case "success": health.RecordSuccess(latency ?? throw new InvalidOperationException("success needs a latency")); break;
                case "failure": health.RecordFailure(SourceException.HttpStatus(500), latency); break;
                default: throw new InvalidOperationException($"unknown event in {name}");
            }
        }

        var expected = c.Expected;
        Assert.Equal(expected.GetProperty("status").GetString(), health.Status.ToString().ToLowerInvariant());
        Assert.Equal(expected.GetProperty("consecutiveFailures").GetInt32(), health.ConsecutiveFailures);
        Assert.Equal(expected.GetProperty("hasError").GetBoolean(), health.LastError is not null);
        var lastLatency = expected.GetProperty("lastLatency");
        if (lastLatency.ValueKind == JsonValueKind.Null) Assert.Null(health.LastLatency);
        else Vectors.Near(lastLatency.GetDouble(), health.LastLatency!.Value.TotalSeconds, c.Tolerance, $"{name}: lastLatency");
    }
}
