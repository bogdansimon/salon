using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.UI.Dispatching;
using Salon.App.Services;
using Salon.Core.Models;
using Salon.Core.Rendering;
using Salon.Core.Scheduling;
using Salon.Core.Selection;
using Salon.Core.Sources;
using Salon.Core.Storage;
using Salon.Core.Support;
using SkiaSharp;
using LaunchAtLoginService = Salon.App.Services.LaunchAtLogin;

namespace Salon.App.Model;

/// <summary>The app's single source of truth: settings, history, health and the current work, plus every
/// user action. Views observe it (<see cref="INotifyPropertyChanged"/>); services do the platform work.
/// Port of <c>AppModel.swift</c>. Every member is used on the UI thread; background work is marshalled back
/// through the <see cref="DispatcherQueue"/> the model was created on.</summary>
public sealed partial class AppModel : INotifyPropertyChanged
{
    /// <summary>Live controls (margin, mat colour…) re-render the wallpaper after this pause.</summary>
    private static readonly TimeSpan RerenderDelay = TimeSpan.FromMilliseconds(350);

    // MARK: Plumbing

    private readonly AppPaths paths;
    private readonly DispatcherQueue dispatcher;
    private readonly AppState state;
    private readonly HashSet<string> shownIds;
    private readonly ArtworkPicker picker;
    private readonly ImageCache cache;
    private readonly WikipediaSummary wikipedia;
    private readonly WikipediaLinks wikipediaLinks;
    private readonly WallpaperService wallpaper;
    private readonly Scheduler scheduler;
    private readonly ISecretStore secrets = new SecretStore();
    private readonly ThemeWatcher theme;
    private readonly DispatcherQueueTimer rerenderTimer;
    private DisplayWatcher? displays;
    private HotKeyService? hotKey;
    private int consecutiveFailures;
    private bool isChanging;
    private bool isRerendering;
    private bool rerenderAgain;
    private bool started;
    /// <summary>The app theme last seen, so a taskbar-only theme change doesn't re-render.</summary>
    private bool renderedDark;

    private AppSettings settings;
    private IReadOnlyList<HistoryEntry> history;
    private IReadOnlyDictionary<SourceId, SourceHealth> health;
    private AppPhase phase = AppPhase.Idle;

    public AppModel(AppPaths paths, DispatcherQueue dispatcher, bool dryRun = false)
    {
        paths.CreateDirectories();
        this.paths = paths;
        this.dispatcher = dispatcher;
        var http = new SystemHttpClient();
        Sources = SourceRegistry.All(http, new FileCatalogStore(paths.Catalogs));
        cache = new ImageCache(paths.Images);
        picker = new ArtworkPicker(Sources, http, cache);
        wikipedia = new WikipediaSummary(http);
        wikipediaLinks = new WikipediaLinks(http);
        wallpaper = new WallpaperService(paths.Wallpapers, dryRun);
        scheduler = new Scheduler(dispatcher);
        scheduler.RetryChanged += (_, _) => Raise(nameof(RetryMinutes));
        theme = new ThemeWatcher(dispatcher);
        renderedDark = theme.IsDarkTheme;
        rerenderTimer = dispatcher.CreateTimer();
        rerenderTimer.IsRepeating = false;
        rerenderTimer.Interval = RerenderDelay;
        rerenderTimer.Tick += (_, _) =>
        {
            rerenderTimer.Stop();
            _ = RerenderCurrentAsync();
        };

        var storedHistory = new JsonFile<List<HistoryEntry>>(paths.History).Load() ?? [];
        settings = new JsonFile<AppSettings>(paths.Settings).Load() ?? new AppSettings();
        history = storedHistory;
        state = new JsonFile<AppState>(paths.State).Load() ?? new AppState();
        shownIds = new JsonFile<List<string>>(paths.Shown).Load()?.ToHashSet()
                   ?? storedHistory.Select(entry => entry.Artwork.Id).ToHashSet();
        var storedHealth = new JsonFile<Dictionary<string, SourceHealth>>(paths.Health).Load() ?? [];
        health = storedHealth.ToDictionary(pair => new SourceId(pair.Key), pair => pair.Value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Starts scheduling, the hot key and the watchers. Called once by the app after launch.</summary>
    public void Start()
    {
        if (started) return;
        started = true;
        _ = InitializeLaunchAtLoginAsync();
        ChangeNotifier.Install();
        RefreshCacheStats();
        // Download slow catalogues (Rijksmuseum ids, Wikidata list) ahead of the first pick.
        foreach (var source in Sources.Where(settings.IsEnabled))
        {
            _ = Task.Run(async () =>
            {
                try { await source.WarmUpAsync(); }
                catch (Exception error) when (error is not OutOfMemoryException) { Trace.TraceWarning($"Salon: warm-up of {source.Id} failed: {error.Message}"); }
            });
        }
        hotKey = new HotKeyService(dispatcher);
        hotKey.Pressed += (_, _) => Next();
        RegisterHotKey();
        scheduler.OnDue = Next;
        scheduler.Start(settings.ChangeSchedule, () => (state.LastChange, state.ChangeNotBefore));
        // Put the rendered files back if something else replaced them while Salon wasn't running
        // (the counterpart of the Mac's hangOnActiveSpace at launch).
        _ = wallpaper.ReapplyAsync(state.CurrentWallpaperFiles);
        displays = new DisplayWatcher(dispatcher);
        displays.Changed += (_, _) => ScheduleRerender();
        theme.Changed += OnThemeChanged;
    }

    /// <summary>Releases the hot key, timers, watchers and notifications. Called on quit.</summary>
    public void Shutdown()
    {
        rerenderTimer.Stop();
        scheduler.Dispose();
        hotKey?.Dispose();
        hotKey = null;
        displays?.Dispose();
        displays = null;
        theme.Dispose();
        ChangeNotifier.Uninstall();
    }

    // MARK: State

    /// <summary>Setting it is Swift's <c>didSet</c>: saves, re-registers the hot key, reschedules, re-renders
    /// (debounced 350 ms) and evicts the cache as needed.</summary>
    public AppSettings Settings
    {
        get => settings;
        set
        {
            if (value == settings) return;
            var old = settings;
            settings = value;
            SettingsChanged(old);
        }
    }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<HistoryEntry> History => history;

    public IReadOnlyDictionary<SourceId, SourceHealth> Health => health;

    public AppPhase Phase
    {
        get => phase;
        private set
        {
            if (value == phase) return;
            phase = value;
            Raise(nameof(Phase));
        }
    }

    public long CacheBytes { get; private set; }

    public int CacheCount { get; private set; }

    public IReadOnlyList<IArtSource> Sources { get; }

    // MARK: Derived

    /// <summary>The work on the primary monitor (the one the card shows).</summary>
    public HistoryEntry? Current =>
        (state.CurrentEntryIds.Count > 0 ? history.FirstOrDefault(entry => entry.Id == state.CurrentEntryIds[0]) : null)
        ?? (history.Count > 0 ? history[^1] : null);

    public int KeptCount => history.Count(entry => entry.IsKept);

    public bool IsPaused => settings.ChangeFrequency == ChangeFrequency.Never;

    /// <summary>When the next automatic change will happen; null while paused.</summary>
    public DateTimeOffset? NextChangeDate
    {
        get
        {
            var schedule = settings.ChangeSchedule;
            if (schedule.DueDate(state.LastChange, state.ChangeNotBefore) is not { } due) return null;
            var now = DateTimeOffset.Now;
            return due > now ? due : schedule.NextTime(now);
        }
    }

    /// <summary>Minutes until the automatic retry, for the error card.</summary>
    public int? RetryMinutes => scheduler.RetryMinutes;

    public DateTimeOffset? HistoryStart => history.Count > 0 ? history[0].ShownAt : null;

    /// <summary>The "No." the loading card shows.</summary>
    public int NextNumber => state.ShownCount + 1;

    /// <summary>Nothing hung yet: the card shows its Empty state.</summary>
    public bool IsFirstRun => Current is null;

    /// <summary>The system app theme, for the neutral mat and previews.</summary>
    public bool IsDarkTheme => theme.IsDarkTheme;

    /// <summary>The taskbar theme, for the tray icon variant (light taskbar → the icon with the dark glyph).</summary>
    public bool TaskbarUsesLightTheme => theme.TaskbarUsesLightTheme;

    public string CacheDirectory => cache.Directory;

    /// <summary>"Another app is using Ctrl+Alt+Win+N." when the shortcut couldn't be registered; otherwise null.</summary>
    public string? ShortcutError { get; private set; }

    public LaunchAtLoginState LaunchAtLogin { get; private set; } = LaunchAtLoginState.Unavailable;

    /// <summary>Raised after the image cache was cleared, so views can drop thumbnails they hold.</summary>
    public event EventHandler? CacheCleared;

    /// <summary>Raised (on the UI thread) when the theme changes; the tray swaps its icon.</summary>
    public event EventHandler? ThemeChanged;

    public IArtSource? Source(SourceId id) => Sources.FirstOrDefault(source => source.Id == id);

    public SourceHealthStatus HealthStatus(SourceId id) =>
        health.TryGetValue(id, out var entry) ? entry.Status : SourceHealthStatus.Unknown;

    /// <summary>The cached full-size image, or null.</summary>
    public string? ImageFile(HistoryEntry entry) => cache.CachedFile(entry.Artwork.Id);

    /// <summary>"Caravaggio – Salome….jpg": artist and title, with characters a file name can't hold replaced by "-".</summary>
    public string SuggestedFileName(HistoryEntry entry)
    {
        var name = string.Join(" – ", new[] { entry.Artwork.Artist, entry.Artwork.Title }.Where(part => part is not null));
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => c is '/' or ':' || invalid.Contains(c) ? '-' : c).ToArray()).Trim();
        if (cleaned.Length == 0) cleaned = "Artwork";
        var file = ImageFile(entry);
        var extension = file is null ? "" : Path.GetExtension(file).TrimStart('.');
        return cleaned + "." + (extension.Length > 0 ? extension : "jpg");
    }

    // MARK: Actions

    public void Next() => _ = ChangeAsync();

    /// <summary>Pause stops the automatic change; Resume goes back to the frequency used before.</summary>
    public void TogglePause() =>
        Settings = settings with { ChangeFrequency = IsPaused ? settings.ResumeFrequency : ChangeFrequency.Never };

    public void TryAgain()
    {
        if (phase.Kind != PhaseKind.Failed)
        {
            Next();
            return;
        }
        _ = ChangeAsync(preferred: phase.SourceId);
    }

    public void UseAnotherMuseum()
    {
        if (phase.Kind != PhaseKind.Failed)
        {
            Next();
            return;
        }
        var avoiding = new HashSet<SourceId>();
        if (phase.SourceId is { } id) avoiding.Add(id);
        _ = ChangeAsync(avoiding: avoiding);
    }

    public void ToggleKeep(HistoryEntry entry)
    {
        var index = IndexOf(entry.Id);
        if (index < 0) return;
        var updated = history.ToList();
        updated[index] = updated[index] with { KeptAt = updated[index].IsKept ? null : DateTimeOffset.Now };
        history = updated;
        Save();
        RaiseHistory();
    }

    /// <summary>Hangs a work from the collection again (all monitors).</summary>
    public async Task SetAsWallpaperAsync(HistoryEntry entry)
    {
        try
        {
            var file = (await picker.DownloadAsync(entry.Artwork)).ImageFile;
            state.CurrentWallpaperFiles = await wallpaper.ApplyAsync(file, entry.Palette ?? ArtworkPalette.Fallback, settings, theme.IsDarkTheme);
            state.CurrentEntryIds = [entry.Id];
            MarkChanged();
            Save();
            Raise(nameof(Current), nameof(IsFirstRun));
            RefreshCacheStats();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Phase = AppPhase.Failed(entry.Artwork.SourceId, Message(error));
        }
    }

    public void ClearCache()
    {
        cache.Clear(ProtectedImageIds);
        RefreshCacheStats();
        CacheCleared?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Forgets shown works except Saved and on-screen ones. Works still never repeat (shown.json stays).</summary>
    public void ClearHistory()
    {
        var onScreen = state.CurrentEntryIds.ToHashSet();
        history = history.Where(entry => entry.IsKept || onScreen.Contains(entry.Id)).ToList();
        Save();
        RaiseHistory();
    }

    public byte[] ExportKept(FavoritesExporter.Format format) => FavoritesExporter.Export(history, format);

    /// <summary>Opens the image cache folder in File Explorer.</summary>
    public void ShowCacheInExplorer()
    {
        try
        {
            Directory.CreateDirectory(cache.Directory);
            Process.Start(new ProcessStartInfo { FileName = cache.Directory, UseShellExecute = true });
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Trace.TraceWarning($"Salon: couldn’t open the cache folder: {error.Message}");
        }
    }

    public async Task SetLaunchAtLoginAsync(bool enabled)
    {
        SetLaunchAtLoginState(await LaunchAtLoginService.SetAsync(enabled));
    }

    /// <summary>Re-reads the startup task (the user can change it in Windows Settings or Task Manager).</summary>
    public async Task RefreshLaunchAtLoginAsync()
    {
        SetLaunchAtLoginState(await LaunchAtLoginService.StateAsync());
    }

    // MARK: API keys (Credential Locker only)

    public string? ApiKey(SourceId id) => secrets.Key(id);

    public void SetApiKey(string? key, SourceId id)
    {
        secrets.SetKey(key?.Trim(), id);
        if (health.ContainsKey(id))
        {
            var updated = new Dictionary<SourceId, SourceHealth>(health);
            updated.Remove(id);
            health = updated;
        }
        SaveHealth();
        Raise(nameof(Health));
    }

    /// <summary>The live preview in Settings › Artwork: the current work rendered with the current settings at
    /// width × height, PNG-encoded. Null when there is no current work or image.</summary>
    public async Task<byte[]?> RenderPreviewPngAsync(int width, int height)
    {
        if (width <= 0 || height <= 0) return null;
        if (Current is not { } entry || ImageFile(entry) is not { } file) return null;
        var current = settings;
        var palette = entry.Palette ?? ArtworkPalette.Fallback;
        var dark = theme.IsDarkTheme;
        return await Task.Run<byte[]?>(() =>
        {
            using var source = ImageInspector.Decode(file, Math.Max(900, Math.Max(width, height)));
            if (source is null) return null;
            using var rendered = WallpaperService.RenderPreview(source, new PixelSize(width, height), palette, current, dark);
            if (rendered is null) return null;
            using var data = rendered.Encode(SKEncodedImageFormat.Png, 100);
            return data?.ToArray();
        });
    }

    // MARK: Changing the wallpaper

    private async Task ChangeAsync(SourceId? preferred = null, IReadOnlySet<SourceId>? avoiding = null)
    {
        if (isChanging) return;
        isChanging = true;
        try
        {
            Phase = AppPhase.Loading(null);

            // One work on every monitor, so the card always describes what's on screen.
            PickedArtwork picked;
            try
            {
                picked = await picker.PickAsync(
                    PickRequest(preferred, avoiding ?? new HashSet<SourceId>()),
                    onStart: id => OnUiAsync(() => ShowLoading(id)),
                    report: (id, healthEvent) => OnUiAsync(() => Record(id, healthEvent)));
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Fail(error, preferred);
                return;
            }

            var palette = await Task.Run(() => PaletteOf(picked.ImageFile));
            // Links first: a work it matches gains a Wikidata id, which the summary can use.
            var artwork = await EnrichAsync(picked.Artwork);
            state.ShownCount += 1;
            var entries = new List<HistoryEntry>
            {
                new() { Artwork = artwork, ShownAt = DateTimeOffset.Now, Number = state.ShownCount, Palette = palette },
            };

            try
            {
                state.CurrentWallpaperFiles = await wallpaper.ApplyAsync(picked.ImageFile, palette, settings, theme.IsDarkTheme);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Fail(error, null);
                return;
            }

            history = history.Concat(entries).ToList();
            shownIds.UnionWith(entries.Select(entry => entry.Artwork.Id));
            state.CurrentEntryIds = entries.Select(entry => entry.Id).ToList();
            MarkChanged();
            consecutiveFailures = 0;
            scheduler.CancelRetry();
            Phase = AppPhase.Idle;
            Save();
            RaiseHistory();
            Raise(nameof(NextNumber));
            if (settings.NotifyOnChange) ChangeNotifier.Post(entries[0].Artwork);
            cache.Evict(CacheLimitBytes, ProtectedImageIds);
            RefreshCacheStats();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Nothing above should throw; never leave the card spinning if something does.
            Fail(error, null);
        }
        finally
        {
            isChanging = false;
        }
    }

    private async Task<Artwork> EnrichAsync(Artwork artwork)
    {
        var result = artwork;
        try { result = await wikipediaLinks.EnrichAsync(result); }
        catch (Exception error) when (error is not OutOfMemoryException) { Trace.TraceWarning($"Salon: Wikipedia links failed: {error.Message}"); }
        try { result = await wikipedia.EnrichAsync(result); }
        catch (Exception error) when (error is not OutOfMemoryException) { Trace.TraceWarning($"Salon: Wikipedia summary failed: {error.Message}"); }
        return result;
    }

    private ArtworkPicker.Request PickRequest(SourceId? preferred, IReadOnlySet<SourceId> avoiding)
    {
        var enabled = Sources.Where(settings.IsEnabled).Select(source => source.Id).ToHashSet();
        var keys = new Dictionary<SourceId, string>();
        foreach (var source in Sources.Where(source => source.Info.RequiresApiKey))
            if (ApiKey(source.Id) is { } key) keys[source.Id] = key;
        return new ArtworkPicker.Request
        {
            ObjectTypes = settings.ObjectTypes,
            HighlightsOnly = settings.HighlightsOnly,
            EnabledSources = enabled,
            ExcludedIds = new HashSet<string>(shownIds),
            ApiKeys = keys,
            PreferredSource = preferred,
            AvoidedSources = avoiding,
            FailingSources = health.Where(pair => pair.Value.Status == SourceHealthStatus.Failing).Select(pair => pair.Key).ToHashSet(),
        };
    }

    private void ShowLoading(SourceId id) => Phase = AppPhase.Loading(Source(id)?.Info.ShortName);

    private void Fail(Exception error, SourceId? source)
    {
        consecutiveFailures += 1;
        scheduler.ScheduleRetry(consecutiveFailures);
        var failing = source ?? MostRecentlyFailing();
        Phase = AppPhase.Failed(failing, Message(error));
    }

    /// <summary>The source with failures whose last attempt is the most recent.</summary>
    private SourceId? MostRecentlyFailing()
    {
        SourceId? best = null;
        var bestAttempt = DateTimeOffset.MinValue;
        foreach (var (id, entry) in health)
        {
            if (entry.ConsecutiveFailures <= 0) continue;
            var attempt = entry.LastAttempt ?? DateTimeOffset.MinValue;
            if (best is null || attempt >= bestAttempt)
            {
                best = id;
                bestAttempt = attempt;
            }
        }
        return best;
    }

    private void Record(SourceId id, HealthEvent healthEvent)
    {
        // A copy: SourceHealth is a mutable record, and the dictionary is published to views.
        var entry = health.TryGetValue(id, out var existing) ? existing with { } : new SourceHealth();
        switch (healthEvent)
        {
            case HealthEvent.Success success:
                entry.RecordSuccess(success.Latency);
                break;
            case HealthEvent.Failure failure:
                entry.RecordFailure(failure.Error, failure.Latency);
                break;
        }
        health = new Dictionary<SourceId, SourceHealth>(health) { [id] = entry };
        SaveHealth();
        Raise(nameof(Health));
    }

    // MARK: Settings take effect immediately

    private void SettingsChanged(AppSettings old)
    {
        new JsonFile<AppSettings>(paths.Settings).Save(settings);
        Raise(nameof(Settings), nameof(IsPaused), nameof(NextChangeDate));
        if (!Equals(settings.NextShortcut, old.NextShortcut)) RegisterHotKey();
        if (settings.ChangeFrequency == ChangeFrequency.Never && old.ChangeFrequency != ChangeFrequency.Never)
        {
            Settings = settings with { ResumeFrequency = old.ChangeFrequency }; // re-enters SettingsChanged once
        }
        if (settings.ChangeTime != old.ChangeTime || settings.ChangeFrequency != old.ChangeFrequency) ScheduleEdited();
        // Windows asks no permission for notifications; registration happened at start.
        if (settings.NotifyOnChange && !old.NotifyOnChange) ChangeNotifier.Install();
        if (settings.MatStyle != old.MatStyle || settings.MatMargin != old.MatMargin || settings.WorkFit != old.WorkFit
            || settings.AvoidDock != old.AvoidDock || settings.AvoidMenuBar != old.AvoidMenuBar)
        {
            ScheduleRerender();
        }
        if (settings.CacheLimitMB < old.CacheLimitMB)
        {
            cache.Evict(CacheLimitBytes, ProtectedImageIds);
            RefreshCacheStats();
        }
    }

    private void RegisterHotKey()
    {
        if (hotKey is null) return;
        var error = hotKey.Register(settings.NextShortcut);
        if (error == ShortcutError) return;
        ShortcutError = error;
        Raise(nameof(ShortcutError));
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        var darkChanged = theme.IsDarkTheme != renderedDark;
        renderedDark = theme.IsDarkTheme;
        Raise(nameof(IsDarkTheme), nameof(TaskbarUsesLightTheme));
        ThemeChanged?.Invoke(this, EventArgs.Empty);
        // Only the neutral mat depends on the theme.
        if (darkChanged && settings.MatStyle.Kind == MatStyleKind.Neutral) ScheduleRerender();
    }

    /// <summary>Re-renders what's on screen with the current settings (debounced for live controls,
    /// display changes and theme changes).</summary>
    private void ScheduleRerender()
    {
        rerenderTimer.Stop();
        rerenderTimer.Start();
    }

    private async Task RerenderCurrentAsync()
    {
        if (isRerendering)
        {
            rerenderAgain = true;
            return;
        }
        var match = state.CurrentEntryIds
            .Select(id => history.FirstOrDefault(entry => entry.Id == id))
            .OfType<HistoryEntry>()
            .Select(entry => (Entry: entry, File: cache.CachedFile(entry.Artwork.Id)))
            .FirstOrDefault(pair => pair.File is not null);
        if (match.File is not { } file || isChanging) return;

        isRerendering = true;
        try
        {
            state.CurrentWallpaperFiles = await wallpaper.ApplyAsync(file, match.Entry.Palette ?? ArtworkPalette.Fallback, settings, theme.IsDarkTheme);
            SaveState();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Trace.TraceWarning($"Salon: re-render failed: {error.Message}");
        }
        finally
        {
            isRerendering = false;
        }
        if (rerenderAgain)
        {
            rerenderAgain = false;
            await RerenderCurrentAsync();
        }
    }

    // MARK: Persistence

    private long CacheLimitBytes => (long)settings.CacheLimitMB * 1_048_576;

    /// <summary>Saved and on-screen works keep their images through eviction and Clear Cache.</summary>
    private HashSet<string> ProtectedImageIds
    {
        get
        {
            var onScreen = state.CurrentEntryIds.ToHashSet();
            return history.Where(entry => entry.IsKept || onScreen.Contains(entry.Id)).Select(entry => entry.Artwork.Id).ToHashSet();
        }
    }

    private void RefreshCacheStats()
    {
        CacheBytes = cache.TotalBytes;
        CacheCount = cache.FileCount;
        Raise(nameof(CacheBytes), nameof(CacheCount));
    }

    /// <summary>Every change, automatic or by hand, restarts the count to the next one.</summary>
    private void MarkChanged()
    {
        state.LastChange = DateTimeOffset.Now;
        state.ChangeNotBefore = null;
        scheduler.ScheduleNext();
        Raise(nameof(NextChangeDate));
    }

    /// <summary>A new frequency or time never changes the painting at once: if the new schedule is already
    /// overdue (e.g. resuming after a pause), wait for the next change time.</summary>
    private void ScheduleEdited()
    {
        var schedule = settings.ChangeSchedule;
        var now = DateTimeOffset.Now;
        state.ChangeNotBefore = state.LastChange is { } lastChange && schedule.IsChangeDue(lastChange, now)
            ? schedule.NextTime(now)
            : null;
        SaveState();
        scheduler.Update(schedule);
        Raise(nameof(NextChangeDate));
    }

    private void Save()
    {
        new JsonFile<List<HistoryEntry>>(paths.History).Save(history.ToList());
        new JsonFile<List<string>>(paths.Shown).Save(shownIds.Order(StringComparer.Ordinal).ToList());
        SaveState();
    }

    private void SaveState() => new JsonFile<AppState>(paths.State).Save(state);

    private void SaveHealth()
    {
        var sorted = new SortedDictionary<string, SourceHealth>(StringComparer.Ordinal);
        foreach (var (id, entry) in health) sorted[id.RawValue] = entry;
        new JsonFile<SortedDictionary<string, SourceHealth>>(paths.Health).Save(sorted);
    }

    private async Task InitializeLaunchAtLoginAsync()
    {
        try
        {
            await LaunchAtLoginService.ApplyDefaultOnceAsync(Path.Combine(paths.Root, "app.json"));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Trace.TraceWarning($"Salon: couldn’t apply the launch-at-login default: {error.Message}");
        }
        await RefreshLaunchAtLoginAsync();
    }

    private void SetLaunchAtLoginState(LaunchAtLoginState value)
    {
        if (value == LaunchAtLogin) return;
        LaunchAtLogin = value;
        Raise(nameof(LaunchAtLogin));
    }

    private static ArtworkPalette PaletteOf(string file)
    {
        try
        {
            using var image = ImageInspector.Decode(file, 256);
            return image is null ? ArtworkPalette.Fallback : PaletteRules.Palette(image);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return ArtworkPalette.Fallback;
        }
    }

    /// <summary>The card's error line. Timeouts and a missing connection get plain words.</summary>
    internal static string Message(Exception error)
    {
        switch (error)
        {
            case TimeoutException:
            case TaskCanceledException { InnerException: TimeoutException }:
                return "The request timed out.";
            case HttpRequestException http when IsOffline(http):
                return "You’re offline.";
            default:
                return error.Message;
        }
    }

    /// <summary>Swift's <c>.notConnectedToInternet</c> / <c>.networkConnectionLost</c>: no network at all,
    /// or the network went away under the request.</summary>
    private static bool IsOffline(HttpRequestException error)
    {
        if (!NetworkInterface.GetIsNetworkAvailable()) return true;
        return error.InnerException is SocketException socket
               && socket.SocketErrorCode is SocketError.NetworkDown or SocketError.NetworkUnreachable or SocketError.NetworkReset;
    }

    // MARK: Threading and change notification

    private int IndexOf(Guid id)
    {
        for (var i = 0; i < history.Count; i++)
            if (history[i].Id == id) return i;
        return -1;
    }

    /// <summary>Runs <paramref name="action"/> on the UI thread and completes when it has run (Swift's hop to the main actor).</summary>
    private Task OnUiAsync(Action action)
    {
        if (dispatcher.HasThreadAccess)
        {
            action();
            return Task.CompletedTask;
        }
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queued = dispatcher.TryEnqueue(() =>
        {
            try
            {
                action();
                done.SetResult();
            }
            catch (Exception error)
            {
                done.SetException(error);
            }
        });
        if (!queued) done.SetResult();
        return done.Task;
    }

    private void RaiseHistory() =>
        Raise(nameof(History), nameof(Current), nameof(KeptCount), nameof(HistoryStart), nameof(IsFirstRun));

    private void Raise(params string[] names)
    {
        var handler = PropertyChanged;
        if (handler is null) return;
        if (!dispatcher.HasThreadAccess)
        {
            dispatcher.TryEnqueue(() => Raise(names));
            return;
        }
        foreach (var name in names) handler(this, new PropertyChangedEventArgs(name));
    }
}
