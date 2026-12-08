using System.Text.Json;
using System.Text.Json.Serialization;

namespace Salon.Core.Selection;

/// <summary>Rolling health record for one source, persisted in health.json.
/// Port of <c>SalonCore/Selection/SourceHealth.swift</c>. JSON: <c>lastSuccess</c>, <c>lastAttempt</c>,
/// <c>lastLatency</c> (seconds), <c>lastError</c>, <c>consecutiveFailures</c>; absent optionals are omitted.</summary>
public sealed record SourceHealth
{
    /// <summary>A source is skipped after this many failures in a row (matches the Sources design).</summary>
    public const int FailingAfter = 3;
    /// <summary>Answers slower than this mark the source degraded.</summary>
    public static readonly TimeSpan SlowLatency = TimeSpan.FromSeconds(8);

    [JsonPropertyName("lastSuccess")] public DateTimeOffset? LastSuccess { get; set; }
    [JsonPropertyName("lastAttempt")] public DateTimeOffset? LastAttempt { get; set; }
    [JsonPropertyName("lastLatency"), JsonConverter(typeof(SecondsJsonConverter))] public TimeSpan? LastLatency { get; set; }
    [JsonPropertyName("lastError")] public string? LastError { get; set; }
    // Swift's synthesised decoding requires this key.
    [JsonPropertyName("consecutiveFailures"), JsonRequired] public int ConsecutiveFailures { get; set; }

    [JsonIgnore]
    public SourceHealthStatus Status
    {
        get
        {
            if (ConsecutiveFailures >= FailingAfter) return SourceHealthStatus.Failing;
            if (ConsecutiveFailures > 0) return SourceHealthStatus.Degraded;
            if (LastLatency is { } latency && latency > SlowLatency) return SourceHealthStatus.Degraded;
            return LastSuccess is null ? SourceHealthStatus.Unknown : SourceHealthStatus.Healthy;
        }
    }

    public void RecordSuccess(TimeSpan latency, DateTimeOffset? at = null)
    {
        var date = at ?? DateTimeOffset.Now;
        LastSuccess = date;
        LastAttempt = date;
        LastLatency = latency;
        LastError = null;
        ConsecutiveFailures = 0;
    }

    /// <summary>Keeps the previous latency when none was measured. The error text is <see cref="Exception.Message"/>
    /// (Swift's <c>errorDescription</c>).</summary>
    public void RecordFailure(Exception error, TimeSpan? latency = null, DateTimeOffset? at = null)
    {
        LastAttempt = at ?? DateTimeOffset.Now;
        LastLatency = latency ?? LastLatency;
        LastError = error.Message;
        ConsecutiveFailures += 1;
    }
}

/// <summary>What the picker makes of a <see cref="SourceHealth"/> (checked in the order failing, degraded, unknown, healthy).</summary>
public enum SourceHealthStatus { Unknown, Healthy, Degraded, Failing }

/// <summary>A <see cref="TimeSpan"/> as seconds (a JSON number), like Swift's <c>TimeInterval</c>.</summary>
public sealed class SecondsJsonConverter : JsonConverter<TimeSpan>
{
    public override TimeSpan Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number ? TimeSpan.FromSeconds(reader.GetDouble()) : throw new JsonException("Expected seconds.");

    public override void Write(Utf8JsonWriter writer, TimeSpan value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.TotalSeconds);
}
