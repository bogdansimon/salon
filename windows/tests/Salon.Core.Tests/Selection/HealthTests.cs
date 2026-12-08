using System.Text.Json;
using Salon.Core.Selection;
using Salon.Core.Sources;
using Salon.Core.Support;

namespace Salon.Core.Tests.Selection;

/// <summary>Port of <c>HealthTests</c> in <c>CoreLogicTests.swift</c>.</summary>
public class HealthTests
{
    [Fact]
    public void StatusTransitions()
    {
        var health = new SourceHealth();
        Assert.Equal(SourceHealthStatus.Unknown, health.Status);
        health.RecordSuccess(TimeSpan.FromSeconds(0.4));
        Assert.Equal(SourceHealthStatus.Healthy, health.Status);
        health.RecordSuccess(TimeSpan.FromSeconds(9));
        Assert.Equal(SourceHealthStatus.Degraded, health.Status); // slow answers degrade
        health.RecordFailure(SourceException.HttpStatus(500));
        Assert.Equal(SourceHealthStatus.Degraded, health.Status);
        health.RecordFailure(SourceException.HttpStatus(500));
        health.RecordFailure(SourceException.HttpStatus(500));
        Assert.Equal(SourceHealthStatus.Failing, health.Status);
        health.RecordSuccess(TimeSpan.FromSeconds(0.3));
        Assert.Equal(SourceHealthStatus.Healthy, health.Status);
        Assert.Null(health.LastError);
    }

    [Fact]
    public void FailureRecordsTheMessageAndKeepsTheLatency()
    {
        var at = new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);
        var health = new SourceHealth();
        health.RecordSuccess(TimeSpan.FromSeconds(1.5), at);
        health.RecordFailure(SourceException.HttpStatus(500), at: at.AddMinutes(1));
        Assert.Equal("The server answered with error 500.", health.LastError);
        Assert.Equal(TimeSpan.FromSeconds(1.5), health.LastLatency);
        Assert.Equal(at, health.LastSuccess);
        Assert.Equal(at.AddMinutes(1), health.LastAttempt);
        Assert.Equal(1, health.ConsecutiveFailures);
    }

    [Fact]
    public void JsonUsesSecondsAndOmitsAbsentValues()
    {
        var health = new SourceHealth();
        health.RecordSuccess(TimeSpan.FromSeconds(0.25), new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
        var json = System.Text.Encoding.UTF8.GetString(SalonJson.Serialize(health));
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(["consecutiveFailures", "lastAttempt", "lastLatency", "lastSuccess"], doc.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(0.25, doc.RootElement.GetProperty("lastLatency").GetDouble());
        Assert.Equal("2026-12-08T09:00:00Z", doc.RootElement.GetProperty("lastSuccess").GetString());
        Assert.Equal(health, SalonJson.Deserialize<SourceHealth>(SalonJson.Serialize(health)));
    }

    [Fact]
    public void MissingConsecutiveFailuresFailsLikeSwift() =>
        Assert.Throws<JsonException>(() => SalonJson.Deserialize<SourceHealth>("""{"lastLatency":1}"""u8));
}
