using Salon.Core.Sources;

namespace Salon.App.Model;

public enum PhaseKind { Idle, Loading, Failed }

/// <summary>What the card shows: Swift's <c>AppModel.Phase</c>.</summary>
public sealed record AppPhase(PhaseKind Kind, string? SourceName = null, SourceId? SourceId = null, string? Message = null)
{
    public static AppPhase Idle { get; } = new(PhaseKind.Idle);
    public static AppPhase Loading(string? sourceName) => new(PhaseKind.Loading, SourceName: sourceName);
    public static AppPhase Failed(SourceId? sourceId, string message) => new(PhaseKind.Failed, SourceId: sourceId, Message: message);
}
