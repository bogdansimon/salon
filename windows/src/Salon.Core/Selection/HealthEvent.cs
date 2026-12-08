namespace Salon.Core.Selection;

/// <summary>What the picker reports back while it works, so the app can update health.
/// Port of <c>HealthEvent</c> in <c>SourceHealth.swift</c>.</summary>
public abstract record HealthEvent
{
    private HealthEvent() { }

    public sealed record Success(TimeSpan Latency) : HealthEvent;
    public sealed record Failure(Exception Error, TimeSpan Latency) : HealthEvent;
}
