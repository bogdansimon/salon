using System.Text.Json;
using System.Text.Json.Serialization;
using Salon.Core.Models;
using Salon.Core.Rendering;
using Salon.Core.Scheduling;
using Salon.Core.Sources;
using Salon.Core.Support;

namespace Salon.Core.Storage;

/// <summary>Every user setting, in one typed model, saved to settings.json.
/// API keys are never stored here; they live in the OS secret store only.
/// Unknown or missing keys fall back to defaults, so old files keep loading.
/// Port of <c>SalonCore/Storage/AppSettings.swift</c>; a value type like the Swift struct (change it with <c>with</c>).</summary>
[JsonConverter(typeof(AppSettingsJsonConverter))]
public sealed record AppSettings
{
    // General
    public ChangeFrequency ChangeFrequency { get; init; } = ChangeFrequency.Daily;
    /// <summary>What Resume goes back to after a pause.</summary>
    public ChangeFrequency ResumeFrequency { get; init; } = ChangeFrequency.Daily;
    public TimeOfDay ChangeTime { get; init; } = new(9, 0);
    public bool NotifyOnChange { get; init; }
    public GlobalShortcut? NextShortcut { get; init; } = GlobalShortcut.DefaultNext;

    // Artwork
    public IReadOnlySet<ObjectType> ObjectTypes { get; init; } = new HashSet<ObjectType> { ObjectType.Painting };
    public bool HighlightsOnly { get; init; } = true;
    public MatStyle MatStyle { get; init; } = MatStyle.Auto;
    public MatMargin MatMargin { get; init; } = MatMargin.Flush;
    /// <summary>Keep the work above the Dock / taskbar instead of letting it sit over the work.</summary>
    public bool AvoidDock { get; init; } = true;
    /// <summary>Keep the work below the menu bar instead of letting the menu bar sit over its top.</summary>
    public bool AvoidMenuBar { get; init; } = true;
    public WorkFit WorkFit { get; init; } = WorkFit.Auto;

    // Sources: absent means "use the source's default".
    public IReadOnlyDictionary<SourceId, bool> SourceEnabled { get; init; } = new Dictionary<SourceId, bool>();

    // Storage
    public int CacheLimitMB { get; init; } = 1024;

    /// <summary>The settings the wallpaper is drawn with. With "Fill screen" the mat options
    /// are hidden, so a work too small to fill falls back to the default mat.</summary>
    public AppSettings ForRendering
    {
        get
        {
            if (WorkFit != WorkFit.Fill) return this;
            var defaults = new AppSettings();
            return this with
            {
                MatStyle = defaults.MatStyle,
                MatMargin = defaults.MatMargin,
                AvoidDock = defaults.AvoidDock,
                AvoidMenuBar = defaults.AvoidMenuBar,
            };
        }
    }

    /// <summary>The schedule in the system's local time zone.</summary>
    public ChangeSchedule ChangeSchedule => new(ChangeFrequency, ChangeTime);

    public bool IsEnabled(IArtSource source) =>
        SourceEnabled.TryGetValue(source.Id, out var enabled) ? enabled : source.Info.EnabledByDefault;

    // Value equality like Swift's Equatable: sets and dictionaries compare by content.
    public bool Equals(AppSettings? other) =>
        other is not null
        && ChangeFrequency == other.ChangeFrequency && ResumeFrequency == other.ResumeFrequency
        && ChangeTime == other.ChangeTime && NotifyOnChange == other.NotifyOnChange
        && Equals(NextShortcut, other.NextShortcut)
        && ObjectTypes.SetEquals(other.ObjectTypes) && HighlightsOnly == other.HighlightsOnly
        && MatStyle == other.MatStyle && MatMargin == other.MatMargin
        && AvoidDock == other.AvoidDock && AvoidMenuBar == other.AvoidMenuBar && WorkFit == other.WorkFit
        && SourceEnabled.Count == other.SourceEnabled.Count
        && SourceEnabled.All(kv => other.SourceEnabled.TryGetValue(kv.Key, out var v) && v == kv.Value)
        && CacheLimitMB == other.CacheLimitMB;

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ChangeFrequency);
        hash.Add(ResumeFrequency);
        hash.Add(ChangeTime);
        hash.Add(NotifyOnChange);
        hash.Add(NextShortcut);
        hash.Add(ObjectTypes.Count);
        hash.Add(HighlightsOnly);
        hash.Add(MatStyle);
        hash.Add(MatMargin);
        hash.Add(AvoidDock);
        hash.Add(AvoidMenuBar);
        hash.Add(WorkFit);
        hash.Add(SourceEnabled.Count);
        hash.Add(CacheLimitMB);
        return hash.ToHashCode();
    }
}

/// <summary>A time of day. JSON: <c>{"hour":9,"minute":0}</c>.</summary>
public readonly record struct TimeOfDay(
    [property: JsonPropertyName("hour")] int Hour,
    [property: JsonPropertyName("minute")] int Minute);

/// <summary>The modifier bits stored in settings.json: command 1, option 2, control 4, shift 8.
/// On Windows <see cref="Command"/> is the Win key and <see cref="Option"/> is Alt.</summary>
[Flags]
public enum ShortcutModifiers
{
    None = 0,
    Command = 1 << 0,
    Option = 1 << 1,
    Control = 1 << 2,
    Shift = 1 << 3,
}

/// <summary>A global shortcut as the platform's virtual key code plus modifier flags.
/// JSON: <c>{"key":"N","keyCode":78,"modifiers":7}</c>; <see cref="KeyCode"/> is a Windows virtual-key code here
/// (a Carbon key code on macOS).</summary>
public sealed record GlobalShortcut(
    [property: JsonPropertyName("keyCode")] int KeyCode,
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("modifiers")] ShortcutModifiers Modifiers)
{
    /// <summary>Ctrl+Alt+Win+N (0x4E is VK_N). The Windows counterpart of the Mac's ⌃⌥⌘N;
    /// Ctrl+Alt alone is avoided because it equals AltGr on many keyboard layouts.</summary>
    public static GlobalShortcut DefaultNext { get; } =
        new(0x4E, "N", ShortcutModifiers.Control | ShortcutModifiers.Option | ShortcutModifiers.Command);

    /// <summary>"Ctrl+Alt+Win+N": Ctrl, Alt, Shift, Win (only those present), then the key.</summary>
    [JsonIgnore]
    public string DisplayString
    {
        get
        {
            var parts = new List<string>(5);
            if (Modifiers.HasFlag(ShortcutModifiers.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(ShortcutModifiers.Option)) parts.Add("Alt");
            if (Modifiers.HasFlag(ShortcutModifiers.Shift)) parts.Add("Shift");
            if (Modifiers.HasFlag(ShortcutModifiers.Command)) parts.Add("Win");
            parts.Add(Key.ToUpperInvariant());
            return string.Join("+", parts);
        }
    }
}

/// <summary>Swift's forgiving <c>AppSettings.init(from:)</c> and its <c>encode(to:)</c>.
/// Every key falls back to its default on its own when it is missing, null or unreadable; unknown keys are ignored.
/// Values are matched as strictly as Swift's <c>JSONDecoder</c> does (case-sensitive raw values, no numbers for enums,
/// no numbers for bools, every field of a nested struct required).</summary>
public sealed class AppSettingsJsonConverter : JsonConverter<AppSettings>
{
    public override AppSettings Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        return FromElement(doc.RootElement);
    }

    /// <summary>Decodes a settings document; throws <see cref="JsonException"/> only when it is not a JSON object.</summary>
    public static AppSettings FromElement(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("settings.json must be an object.");
        var d = new AppSettings();

        var resume = Read(root, "resumeFrequency", Frequency) ?? d.ResumeFrequency;
        if (resume == ChangeFrequency.Never) resume = d.ResumeFrequency;
        // Older files had an "Always use mat" switch; on means "Whole work".
        var legacyAlwaysMat = Read(root, "alwaysUseMat", Bool) ?? false;
        var objectTypes = ReadObject(root, "objectTypes", ObjectTypes) ?? d.ObjectTypes;
        if (objectTypes.Count == 0) objectTypes = d.ObjectTypes;

        return new AppSettings
        {
            ChangeFrequency = Read(root, "changeFrequency", Frequency) ?? d.ChangeFrequency,
            ResumeFrequency = resume,
            ChangeTime = Read(root, "changeTime", Time) ?? d.ChangeTime,
            NotifyOnChange = Read(root, "notifyOnChange", Bool) ?? d.NotifyOnChange,
            // A present key that is null or unreadable means "no shortcut"; only an absent key means the default.
            NextShortcut = root.TryGetProperty("nextShortcut", out var shortcut) ? Shortcut(shortcut) : d.NextShortcut,
            ObjectTypes = objectTypes,
            HighlightsOnly = Read(root, "highlightsOnly", Bool) ?? d.HighlightsOnly,
            MatStyle = Read(root, "matStyle", Mat) ?? d.MatStyle,
            MatMargin = Read(root, "matMargin", Margin) ?? d.MatMargin,
            AvoidDock = Read(root, "avoidDock", Bool) ?? d.AvoidDock,
            AvoidMenuBar = Read(root, "avoidMenuBar", Bool) ?? d.AvoidMenuBar,
            WorkFit = Read(root, "workFit", Fit) ?? (legacyAlwaysMat ? WorkFit.Whole : d.WorkFit),
            SourceEnabled = ReadObject(root, "sourceEnabled", Enabled) ?? d.SourceEnabled,
            CacheLimitMB = Read(root, "cacheLimitMB", Int) ?? d.CacheLimitMB,
        };
    }

    public override void Write(Utf8JsonWriter writer, AppSettings value, JsonSerializerOptions options)
    {
        // Every key, in sorted order (Swift's .sortedKeys); nested values use the shared Salon conventions.
        var nested = SalonJson.Options;
        writer.WriteStartObject();
        writer.WriteBoolean("avoidDock", value.AvoidDock);
        writer.WriteBoolean("avoidMenuBar", value.AvoidMenuBar);
        writer.WriteNumber("cacheLimitMB", value.CacheLimitMB);
        writer.WriteString("changeFrequency", value.ChangeFrequency.RawValue());
        writer.WritePropertyName("changeTime");
        JsonSerializer.Serialize(writer, value.ChangeTime, nested);
        writer.WriteBoolean("highlightsOnly", value.HighlightsOnly);
        writer.WriteString("matMargin", MarginRaw(value.MatMargin));
        writer.WritePropertyName("matStyle");
        JsonSerializer.Serialize(writer, value.MatStyle, nested);
        writer.WritePropertyName("nextShortcut");
        if (value.NextShortcut is { } shortcut) JsonSerializer.Serialize(writer, shortcut, nested);
        else writer.WriteNullValue();
        writer.WriteBoolean("notifyOnChange", value.NotifyOnChange);
        writer.WriteStartArray("objectTypes");
        foreach (var raw in value.ObjectTypes.Select(t => t.RawValue()).Order(StringComparer.Ordinal)) writer.WriteStringValue(raw);
        writer.WriteEndArray();
        writer.WriteString("resumeFrequency", value.ResumeFrequency.RawValue());
        writer.WriteStartObject("sourceEnabled");
        foreach (var (id, enabled) in value.SourceEnabled.OrderBy(kv => kv.Key.RawValue, StringComparer.Ordinal))
            writer.WriteBoolean(id.RawValue, enabled);
        writer.WriteEndObject();
        writer.WriteString("workFit", FitRaw(value.WorkFit));
        writer.WriteEndObject();
    }

    // Each reader returns null when the value can't be decoded as Swift would decode it.

    private static T? Read<T>(JsonElement root, string key, Func<JsonElement, T?> parse) where T : struct =>
        root.TryGetProperty(key, out var value) ? parse(value) : null;

    private static T? ReadObject<T>(JsonElement root, string key, Func<JsonElement, T?> parse) where T : class =>
        root.TryGetProperty(key, out var value) ? parse(value) : null;

    private static bool? Bool(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };

    private static int? Int(JsonElement e) => e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var v) ? v : null;

    private static double? Double(JsonElement e) => e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out var v) ? v : null;

    private static string? String(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    private static ChangeFrequency? Frequency(JsonElement e) => ChangeFrequencyExtensions.FromRawValue(String(e));

    private static TimeOfDay? Time(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        if (!e.TryGetProperty("hour", out var h) || Int(h) is not { } hour) return null;
        if (!e.TryGetProperty("minute", out var m) || Int(m) is not { } minute) return null;
        return new TimeOfDay(hour, minute);
    }

    private static GlobalShortcut? Shortcut(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        if (!e.TryGetProperty("keyCode", out var c) || Int(c) is not { } keyCode) return null;
        if (!e.TryGetProperty("key", out var k) || String(k) is not { } key) return null;
        if (!e.TryGetProperty("modifiers", out var m) || Int(m) is not { } modifiers) return null;
        return new GlobalShortcut(keyCode, key, (ShortcutModifiers)modifiers);
    }

    private static IReadOnlySet<ObjectType>? ObjectTypes(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Array) return null;
        var set = new HashSet<ObjectType>();
        foreach (var item in e.EnumerateArray())
        {
            if (ObjectTypeExtensions.FromRawValue(String(item)) is not { } type) return null;
            set.Add(type);
        }
        return set;
    }

    /// <summary>Swift's synthesised enum coding: exactly one known case key, whose value is an object;
    /// <c>custom</c> needs <c>_0</c> with all three colour components.</summary>
    private static MatStyle? Mat(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        var cases = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in e.EnumerateObject())
            if (property.Name is "auto" or "neutral" or "custom") cases[property.Name] = property.Value;
        if (cases.Count != 1) return null;
        var (name, value) = cases.First();
        if (value.ValueKind != JsonValueKind.Object) return null;
        switch (name)
        {
            case "auto": return MatStyle.Auto;
            case "neutral": return MatStyle.Neutral;
            default:
                if (!value.TryGetProperty("_0", out var color) || color.ValueKind != JsonValueKind.Object) return null;
                if (!color.TryGetProperty("red", out var r) || Double(r) is not { } red) return null;
                if (!color.TryGetProperty("green", out var g) || Double(g) is not { } green) return null;
                if (!color.TryGetProperty("blue", out var b) || Double(b) is not { } blue) return null;
                return MatStyle.Custom(new SRGBColor(red, green, blue));
        }
    }

    private static MatMargin? Margin(JsonElement e) => String(e) switch
    {
        "none" => MatMargin.Flush,
        "small" => MatMargin.Small,
        "medium" => MatMargin.Medium,
        "large" => MatMargin.Large,
        _ => null,
    };

    private static WorkFit? Fit(JsonElement e) => String(e) switch
    {
        "whole" => WorkFit.Whole,
        "auto" => WorkFit.Auto,
        "fill" => WorkFit.Fill,
        _ => null,
    };

    private static IReadOnlyDictionary<SourceId, bool>? Enabled(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        var map = new Dictionary<SourceId, bool>();
        foreach (var property in e.EnumerateObject())
        {
            if (Bool(property.Value) is not { } enabled) return null;
            map[new SourceId(property.Name)] = enabled;
        }
        return map;
    }

    private static string MarginRaw(MatMargin margin) => margin switch
    {
        MatMargin.Flush => "none",
        MatMargin.Small => "small",
        MatMargin.Medium => "medium",
        MatMargin.Large => "large",
        _ => throw new ArgumentOutOfRangeException(nameof(margin)),
    };

    private static string FitRaw(WorkFit fit) => fit switch
    {
        WorkFit.Whole => "whole",
        WorkFit.Auto => "auto",
        WorkFit.Fill => "fill",
        _ => throw new ArgumentOutOfRangeException(nameof(fit)),
    };
}
