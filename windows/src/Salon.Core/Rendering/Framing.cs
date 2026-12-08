using System.Text.Json;
using System.Text.Json.Serialization;

namespace Salon.Core.Rendering;

/// <summary>Settings › Artwork › Show: how a work meets the screen. Raw values: whole, auto, fill.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<WorkFit>))]
public enum WorkFit
{
    /// <summary>Always on the mat, never cropped.</summary>
    [JsonStringEnumMemberName("whole")] Whole,
    /// <summary>Fill when that crops 12% or less, otherwise the mat.</summary>
    [JsonStringEnumMemberName("auto")] Auto,
    /// <summary>Always fill, cropping as little as possible (centred).</summary>
    [JsonStringEnumMemberName("fill")] Fill,
}

/// <summary>Settings › Artwork › Margin. <see cref="Flush"/> is stored as "none" (Swift's <c>.flush</c>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MatMargin>))]
public enum MatMargin
{
    /// <summary>No mat above or below: the work fills the visible height.</summary>
    [JsonStringEnumMemberName("none")] Flush,
    [JsonStringEnumMemberName("small")] Small,
    [JsonStringEnumMemberName("medium")] Medium,
    [JsonStringEnumMemberName("large")] Large,
}

public static class FramingExtensions
{
    public static string DisplayName(this WorkFit fit) => fit switch
    {
        WorkFit.Whole => "Whole work",
        WorkFit.Auto => "Auto",
        WorkFit.Fill => "Fill screen",
        _ => throw new ArgumentOutOfRangeException(nameof(fit)),
    };

    /// <summary>The work's height as a share of the visible screen height.</summary>
    public static double HeightShare(this MatMargin margin) => margin switch
    {
        MatMargin.Flush => 1.0,
        MatMargin.Small => 0.84,
        MatMargin.Medium => 0.76,
        MatMargin.Large => 0.66,
        _ => throw new ArgumentOutOfRangeException(nameof(margin)),
    };

    public static string DisplayName(this MatMargin margin) => margin switch
    {
        MatMargin.Flush => "None",
        MatMargin.Small => "Small",
        MatMargin.Medium => "Medium",
        MatMargin.Large => "Large",
        _ => throw new ArgumentOutOfRangeException(nameof(margin)),
    };
}

public enum MatStyleKind { Auto, Neutral, Custom }

/// <summary>Settings › Artwork › Mat colour. JSON matches Swift's enum coding:
/// <c>{"auto":{}}</c>, <c>{"neutral":{}}</c> or <c>{"custom":{"_0":{"blue":…,"green":…,"red":…}}}</c>.</summary>
[JsonConverter(typeof(MatStyleJsonConverter))]
public readonly record struct MatStyle
{
    public MatStyleKind Kind { get; }
    /// <summary>The colour, for <see cref="MatStyleKind.Custom"/>.</summary>
    public SRGBColor Color { get; }

    private MatStyle(MatStyleKind kind, SRGBColor color) { Kind = kind; Color = color; }

    public static MatStyle Auto { get; } = new(MatStyleKind.Auto, default);
    public static MatStyle Neutral { get; } = new(MatStyleKind.Neutral, default);
    public static MatStyle Custom(SRGBColor color) => new(MatStyleKind.Custom, color);
}

public sealed class MatStyleJsonConverter : JsonConverter<MatStyle>
{
    public override MatStyle Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Expected a mat style object.");
        foreach (var property in root.EnumerateObject())
        {
            switch (property.Name)
            {
                case "auto": return MatStyle.Auto;
                case "neutral": return MatStyle.Neutral;
                case "custom":
                    if (property.Value.ValueKind == JsonValueKind.Object && property.Value.TryGetProperty("_0", out var color))
                        return MatStyle.Custom(color.Deserialize<SRGBColor>(options));
                    throw new JsonException("Custom mat style without a colour.");
            }
        }
        throw new JsonException("Unknown mat style.");
    }

    public override void Write(Utf8JsonWriter writer, MatStyle value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        switch (value.Kind)
        {
            case MatStyleKind.Auto:
                writer.WritePropertyName("auto");
                writer.WriteStartObject();
                writer.WriteEndObject();
                break;
            case MatStyleKind.Neutral:
                writer.WritePropertyName("neutral");
                writer.WriteStartObject();
                writer.WriteEndObject();
                break;
            case MatStyleKind.Custom:
                writer.WritePropertyName("custom");
                writer.WriteStartObject();
                writer.WritePropertyName("_0");
                JsonSerializer.Serialize(writer, value.Color, options);
                writer.WriteEndObject();
                break;
        }
        writer.WriteEndObject();
    }
}
