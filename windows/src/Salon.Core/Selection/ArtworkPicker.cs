using System.Diagnostics;
using Salon.Core.Models;
using Salon.Core.Sources;
using Salon.Core.Storage;
using Salon.Core.Support;

namespace Salon.Core.Selection;

/// <summary>A chosen work whose full image is on disk and big enough.</summary>
public sealed record PickedArtwork(Artwork Artwork, string ImageFile, PixelSize PixelSize);

/// <summary>Picks today's work: a random enabled source, then a random qualifying work from
/// it. Fully random, no taste weighting. Falls back to the other sources when one
/// fails, rejects images below the resolution threshold, never repeats a work.
/// Port of <c>ArtworkPicker.swift</c>.</summary>
public sealed class ArtworkPicker(IReadOnlyList<IArtSource> sources, IHttpClient http, ImageCache cache, int minimumLongSide = ArtworkPicker.MinimumLongSide)
{
    /// <summary>Images must be at least this long on their long side. The Art Institute
    /// serves exactly 3000 px, so it is inclusive.</summary>
    public const int MinimumLongSide = 3000;
    /// <summary>Reject extreme shapes (handscrolls, friezes): longer side over 3× the shorter.
    /// On a mat they would hang as a sliver.</summary>
    public const double MaxAspectRatio = 3.0;
    /// <summary>How many works to try from one source before moving to the next.</summary>
    internal const int AttemptsPerSource = 3;
    internal static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(120);

    public sealed record Request
    {
        public required IReadOnlySet<ObjectType> ObjectTypes { get; init; }
        public required bool HighlightsOnly { get; init; }
        public required IReadOnlySet<SourceId> EnabledSources { get; init; }
        public required IReadOnlySet<string> ExcludedIds { get; init; }
        public IReadOnlyDictionary<SourceId, string> ApiKeys { get; init; } = new Dictionary<SourceId, string>();
        /// <summary>Try this source first (e.g. "Try Again"); otherwise the order is random.</summary>
        public SourceId? PreferredSource { get; init; }
        /// <summary>Leave these out (e.g. "Use Another Museum").</summary>
        public IReadOnlySet<SourceId> AvoidedSources { get; init; } = new HashSet<SourceId>();
        /// <summary>Skip sources currently marked failing, unless nothing else is left.</summary>
        public IReadOnlySet<SourceId> FailingSources { get; init; } = new HashSet<SourceId>();
    }

    /// <summary>The order sources will be tried in.</summary>
    internal IReadOnlyList<IArtSource> CandidateOrder(Request request)
    {
        var usable = sources.Where(source =>
            request.EnabledSources.Contains(source.Id)
            && !request.AvoidedSources.Contains(source.Id)
            && source.Info.SupportedTypes.Overlaps(request.ObjectTypes)
            && (!source.Info.RequiresApiKey || !string.IsNullOrEmpty(request.ApiKeys.GetValueOrDefault(source.Id)))).ToList();
        var healthy = usable.Where(source => !request.FailingSources.Contains(source.Id)).ToList();
        var order = SourceSupport.Shuffled(healthy.Count == 0 ? usable : healthy);
        if (request.PreferredSource is { } preferred && order.FindIndex(source => source.Id == preferred) is var index and >= 0)
        {
            var source = order[index];
            order.RemoveAt(index);
            order.Insert(0, source);
        }
        return order;
    }

    /// <summary>Picks, downloads and checks a work. <paramref name="onStart"/> is told each source as it is tried
    /// ("Fetching from …"); <paramref name="report"/> receives a health event per source tried.</summary>
    public async Task<PickedArtwork> PickAsync(
        Request request,
        Func<SourceId, Task>? onStart = null,
        Func<SourceId, HealthEvent, Task>? report = null,
        CancellationToken cancellationToken = default)
    {
        var order = CandidateOrder(request);
        if (order.Count == 0) throw SourceException.NoMatchingWorks();

        var excluded = new HashSet<string>(request.ExcludedIds);
        Exception lastError = SourceException.NoMatchingWorks();

        foreach (var source in order)
        {
            if (onStart is not null) await onStart(source.Id).ConfigureAwait(false);
            for (var attempt = 0; attempt < AttemptsPerSource; attempt++)
            {
                // Health latency measures the API, not the (often large) image download.
                var clock = Stopwatch.StartNew();
                TimeSpan? measured = null;
                try
                {
                    var query = new ArtworkQuery
                    {
                        ObjectTypes = request.ObjectTypes,
                        HighlightsOnly = request.HighlightsOnly,
                        ExcludedIds = new HashSet<string>(excluded),
                        ApiKey = request.ApiKeys.GetValueOrDefault(source.Id),
                    };
                    var artwork = await source.RandomArtworkAsync(query, cancellationToken).ConfigureAwait(false);
                    measured = clock.Elapsed;
                    excluded.Add(artwork.Id);
                    var picked = await DownloadAsync(artwork, cancellationToken).ConfigureAwait(false);
                    if (report is not null) await report(source.Id, new HealthEvent.Success(measured ?? clock.Elapsed)).ConfigureAwait(false);
                    return picked;
                }
                catch (SourceException error) when (error.IsWorkUnsuitable)
                {
                    // The work's fault, not the source's: draw another from the same source.
                    lastError = error;
                }
                catch (SourceException error) when (error.Kind == SourceErrorKind.NoMatchingWorks)
                {
                    // Nothing unseen matches the filters here; not a health problem.
                    lastError = error;
                    break;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception error)
                {
                    lastError = error;
                    if (report is not null) await report(source.Id, new HealthEvent.Failure(error, measured ?? clock.Elapsed)).ConfigureAwait(false);
                    break;
                }
            }
        }
        throw SourceException.AllSourcesFailed(lastError.Message);
    }

    /// <summary>Downloads (or reuses) the full image and checks its real size.</summary>
    public async Task<PickedArtwork> DownloadAsync(Artwork artwork, CancellationToken cancellationToken = default)
    {
        if (artwork.ReportedPixelSize is { } reported) CheckSuitable(reported);
        string file;
        if (cache.CachedFile(artwork.Id) is { } cached)
        {
            file = cached;
        }
        else
        {
            var request = new HttpRequest(artwork.ImageUrl)
            {
                Timeout = DownloadTimeout,
                Headers = artwork.ImageRequestHeaders ?? new Dictionary<string, string>(),
            };
            file = cache.Store(await http.SendAsync(request, cancellationToken).ConfigureAwait(false), artwork.Id);
        }
        if (ImageInspector.PixelSize(file) is not { } size)
        {
            TryDelete(file);
            throw SourceException.UnsupportedImage();
        }
        try
        {
            CheckSuitable(size);
        }
        catch
        {
            TryDelete(file);
            throw;
        }
        return new PickedArtwork(artwork, file, size);
    }

    private void CheckSuitable(PixelSize size)
    {
        if (size.LongSide < minimumLongSide) throw SourceException.ImageTooSmall(size);
        var shortSide = Math.Max(Math.Min(size.Width, size.Height), 1);
        if ((double)size.LongSide / shortSide > MaxAspectRatio) throw SourceException.UnsuitableShape(size);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
