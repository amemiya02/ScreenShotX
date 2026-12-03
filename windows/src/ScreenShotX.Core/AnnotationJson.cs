using System.Text.Json;
using System.Text.Json.Nodes;

namespace ScreenShotX.Core;

/// <summary>
/// The stored form of annotations (spec 02 §2.8), shared with the other platform: change the
/// spec first. Points are measured from the top-left corner of the picture the annotations
/// belong to, so the caller says where that corner is in the coordinates it works in.
///
/// Reading is lenient the way the settings are: an annotation with a tool this build does not
/// know, or without usable points, is skipped; the others are kept.
/// </summary>
public static class AnnotationJson
{
    public const int CurrentVersion = 1;

    private static readonly (AnnotationKind Kind, string Name)[] Tools =
    [
        (AnnotationKind.Rectangle, "rectangle"), (AnnotationKind.Ellipse, "ellipse"), (AnnotationKind.Line, "line"),
        (AnnotationKind.Arrow, "arrow"), (AnnotationKind.Pen, "pencil"), (AnnotationKind.Marker, "marker"),
        (AnnotationKind.Mosaic, "mosaic"), (AnnotationKind.Blur, "blur"), (AnnotationKind.Text, "text"),
        (AnnotationKind.Eraser, "eraser"), (AnnotationKind.Number, "number"),
    ];

    public static string ToolName(AnnotationKind kind) => Tools.First(t => t.Kind == kind).Name;

    public static AnnotationKind? ToolOf(string? name)
    {
        foreach (var (kind, toolName) in Tools)
            if (toolName == name) return kind;
        return null;
    }

    /// <param name="annotations">The annotations, in drawing order.</param>
    /// <param name="origin">Top-left corner of the picture, in the annotations' coordinates.</param>
    public static string Write(IEnumerable<Annotation> annotations, PointF2 origin)
    {
        var list = new JsonArray();
        foreach (var a in annotations)
        {
            var points = new JsonArray();
            foreach (var p in a.Points) points.Add((JsonNode)new JsonArray(Number(p.X - origin.X), Number(p.Y - origin.Y)));
            var item = new JsonObject
            {
                ["id"] = a.Uuid,
                ["tool"] = ToolName(a.Kind),
                ["style"] = WriteStyle(a.Color, a.Opacity, a.StrokeWidth, a.FontSize, a.Strength, a.Line, a.Filled, a.CornerRadius),
                ["points"] = points,
            };
            if (a.Text is not null) item["text"] = a.Text;
            list.Add((JsonNode)item);
        }
        return new JsonObject { ["version"] = CurrentVersion, ["annotations"] = list }.ToJsonString();
    }

    /// <summary>The annotations of a stored document, or null when the text is not such a document at all.</summary>
    public static List<Annotation>? Read(string json, PointF2 origin)
    {
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
        if (parsed is not JsonObject file || file["annotations"] is not JsonArray list) return null;

        var result = new List<Annotation>();
        foreach (var node in list)
        {
            if (node is not JsonObject item || ToolOf(Text(item["tool"])) is not { } kind) continue;
            if (item["points"] is not JsonArray pointList) continue;
            var points = new List<PointF2>();
            foreach (var point in pointList)
                if (point is JsonArray { Count: >= 2 } pair && Float(pair[0]) is { } x && Float(pair[1]) is { } y)
                    points.Add(new PointF2(x + origin.X, y + origin.Y));
            if (points.Count == 0 || (AnnotationGeometry.IsBox(kind) || kind is AnnotationKind.Line or AnnotationKind.Arrow) && points.Count < 2) continue;

            var style = ReadStyle(item["style"] as JsonObject, ToolStyle.Default(kind));
            var annotation = new Annotation
            {
                Id = 0,
                Kind = kind,
                Points = points,
                Color = style.Color,
                Opacity = style.Opacity,
                StrokeWidth = style.LineWidth,
                FontSize = style.FontSize,
                Strength = style.Strength,
                Line = style.Line,
                Filled = style.Filled,
                CornerRadius = style.CornerRadius,
                Text = Text(item["text"]),
            };
            if (Text(item["id"]) is { Length: > 0 } id) annotation = annotation with { Uuid = id };
            result.Add(annotation);
        }
        return result;
    }

    internal static JsonObject WriteStyle(uint color, float opacity, float lineWidth, float fontSize, float strength,
        LineStyle line, bool filled, float cornerRadius)
    {
        var style = new JsonObject
        {
            ["color"] = new JsonObject { ["red"] = (int)((color >> 16) & 0xFF), ["green"] = (int)((color >> 8) & 0xFF), ["blue"] = (int)(color & 0xFF) },
            ["opacity"] = Number(opacity),
            ["lineWidth"] = Number(lineWidth),
            // The first five keys are always there: a reader may insist on them.
            ["fontSize"] = Number(fontSize > 0 ? fontSize : ToolStyle.DefaultFontSize),
            ["strength"] = Number(strength > 0 ? strength : ToolStyle.DefaultStrength),
        };
        if (line != LineStyle.Solid) style["lineStyle"] = line == LineStyle.Dashed ? "dashed" : "dotted";
        if (filled) style["filled"] = true;
        if (cornerRadius > 0) style["cornerRadius"] = Number(cornerRadius);
        return style;
    }

    internal static ToolStyle ReadStyle(JsonObject? style, ToolStyle standard)
    {
        if (style is null) return standard;
        uint color = standard.Color;
        if (style["color"] is JsonObject c && Float(c["red"]) is { } r && Float(c["green"]) is { } g && Float(c["blue"]) is { } b)
            color = ((uint)Math.Clamp(r, 0, 255) << 16) | ((uint)Math.Clamp(g, 0, 255) << 8) | (uint)Math.Clamp(b, 0, 255);
        return new ToolStyle
        {
            Color = color,
            Opacity = Math.Clamp(Float(style["opacity"]) ?? standard.Opacity, 0f, 1f),
            LineWidth = MathF.Max(0.5f, Float(style["lineWidth"]) ?? standard.LineWidth),
            FontSize = MathF.Max(1f, Float(style["fontSize"]) ?? standard.FontSize),
            Strength = MathF.Max(1f, Float(style["strength"]) ?? standard.Strength),
            Line = Text(style["lineStyle"]) switch { "dashed" => LineStyle.Dashed, "dotted" => LineStyle.Dotted, _ => LineStyle.Solid },
            Filled = style["filled"] is JsonValue f && f.GetValueKind() == JsonValueKind.True,
            CornerRadius = MathF.Max(0f, Float(style["cornerRadius"]) ?? 0f),
        };
    }

    // Two decimals are plenty for a pixel position and keep the text short.
    private static JsonNode Number(float value) => JsonValue.Create(Math.Round((double)value, 2));

    private static float? Float(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.GetValue<double>() is var d && double.IsFinite(d) ? (float)d : null;

    private static string? Text(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;
}

/// <summary>What a tool draws with: the <c>style</c> object of spec 02 §2.8.</summary>
public sealed record ToolStyle
{
    public const uint DefaultColor = 0xE53935;
    public const float DefaultFontSize = 18f, DefaultStrength = 12f;
    public const float MinLineWidth = 1f, MaxLineWidth = 40f, MinFontSize = 8f, MaxFontSize = 96f;

    public uint Color { get; init; } = DefaultColor;
    public float Opacity { get; init; } = 1f;
    public float LineWidth { get; init; } = 3f;
    public float FontSize { get; init; } = DefaultFontSize;
    public float Strength { get; init; } = DefaultStrength;
    public LineStyle Line { get; init; }
    public bool Filled { get; init; }
    public float CornerRadius { get; init; }

    /// <summary>What a tool starts with before the user changes anything (spec 02 §2.7).</summary>
    public static ToolStyle Default(AnnotationKind kind) => kind switch
    {
        AnnotationKind.Marker => new ToolStyle { Color = 0xFDD835, Opacity = 0.4f, LineWidth = 16f },
        AnnotationKind.Eraser => new ToolStyle { LineWidth = 16f },
        _ => new ToolStyle(),
    };

    /// <summary>The size the wheel and the size keys change: the font size for text, else the stroke width.</summary>
    public ToolStyle WithSizeStep(AnnotationKind kind, int steps) => kind == AnnotationKind.Text
        ? this with { FontSize = Math.Clamp(FontSize + steps, MinFontSize, MaxFontSize) }
        : this with { LineWidth = Math.Clamp(LineWidth + steps, MinLineWidth, MaxLineWidth) };
}

/// <summary>
/// The style last used with each tool, kept across restarts (spec 02 §2.5, §2.7). Sizes are in
/// logical units (multiplied by the screen's scale factor when something is drawn).
/// </summary>
public sealed class ToolStyles
{
    private readonly Dictionary<AnnotationKind, ToolStyle> _styles = new();

    public ToolStyle this[AnnotationKind kind]
    {
        get => _styles.TryGetValue(kind, out var style) ? style : ToolStyle.Default(kind);
        set => _styles[kind] = value;
    }

    public string ToJson()
    {
        var styles = new JsonObject();
        foreach (var kind in Enum.GetValues<AnnotationKind>())
        {
            if (!_styles.TryGetValue(kind, out var s) || s == ToolStyle.Default(kind)) continue;
            styles[AnnotationJson.ToolName(kind)] = AnnotationJson.WriteStyle(s.Color, s.Opacity, s.LineWidth, s.FontSize, s.Strength, s.Line, s.Filled, s.CornerRadius);
        }
        return new JsonObject { ["version"] = 1, ["styles"] = styles }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Reads what <see cref="ToJson"/> wrote. Anything unreadable just leaves the defaults.</summary>
    public static ToolStyles FromJson(string json)
    {
        var result = new ToolStyles();
        try
        {
            if (JsonNode.Parse(json) is JsonObject file && file["styles"] is JsonObject styles)
                foreach (var (name, value) in styles)
                    if (AnnotationJson.ToolOf(name) is { } kind && value is JsonObject style)
                        result[kind] = AnnotationJson.ReadStyle(style, ToolStyle.Default(kind));
        }
        catch (JsonException)
        {
        }
        return result;
    }
}
