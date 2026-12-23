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

    public static string ToolName(AnnotationKind kind) => kind switch
    {
        AnnotationKind.Rectangle => "rectangle",
        AnnotationKind.Ellipse => "ellipse",
        AnnotationKind.Line => "line",
        AnnotationKind.Arrow => "arrow",
        AnnotationKind.Pen => "pencil",
        AnnotationKind.Marker => "marker",
        AnnotationKind.Mosaic => "mosaic",
        AnnotationKind.Blur => "blur",
        AnnotationKind.Text => "text",
        AnnotationKind.Eraser => "eraser",
        AnnotationKind.Number => "number",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static AnnotationKind? ToolOf(string? name) => name switch
    {
        "rectangle" => AnnotationKind.Rectangle,
        "ellipse" => AnnotationKind.Ellipse,
        "line" => AnnotationKind.Line,
        "arrow" => AnnotationKind.Arrow,
        "pencil" => AnnotationKind.Pen,
        "marker" => AnnotationKind.Marker,
        "mosaic" => AnnotationKind.Mosaic,
        "blur" => AnnotationKind.Blur,
        "text" => AnnotationKind.Text,
        "eraser" => AnnotationKind.Eraser,
        "number" => AnnotationKind.Number,
        _ => null,
    };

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
                ["style"] = WriteStyle(new ToolStyle
                {
                    Color = a.Color, Opacity = a.Opacity, LineWidth = a.StrokeWidth, FontSize = a.FontSize, Strength = a.Strength,
                    Line = a.Line, Filled = a.Filled, CornerRadius = a.CornerRadius, Form = AnnotationGeometry.Normalize(a.Kind, a.Form),
                    Bold = a.Bold, Italic = a.Italic, Outline = a.Outline, FontName = a.FontName,
                }),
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
        // A later version may mean something else by the same words (spec 02 §2.8).
        if (parsed is not JsonObject file || (Json.Float(file["version"]) ?? CurrentVersion) != CurrentVersion || file["annotations"] is not JsonArray list) return null;

        var result = new List<Annotation>();
        foreach (var node in list)
        {
            if (node is not JsonObject item || ToolOf(Json.String(item["tool"])) is not { } kind) continue;
            if (item["points"] is not JsonArray pointList) continue;
            var points = new List<PointF2>();
            foreach (var point in pointList)
                if (point is JsonArray { Count: >= 2 } pair && Json.Float(pair[0]) is { } x && Json.Float(pair[1]) is { } y)
                {
                    float px = x + origin.X, py = y + origin.Y;
                    if (float.IsFinite(px) && float.IsFinite(py)) points.Add(new PointF2(px, py));
                }
            var style = ReadStyle(item["style"] as JsonObject, ToolStyle.Default(kind));
            var form = AnnotationGeometry.Normalize(kind, style.Form);
            bool twoCorners = AnnotationGeometry.HasForms(kind) ? !AnnotationGeometry.IsStroke(kind, form) : AnnotationGeometry.IsBox(kind);
            if (points.Count == 0 || (twoCorners || kind is AnnotationKind.Line or AnnotationKind.Arrow) && points.Count < 2) continue;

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
                Form = form,
                Bold = style.Bold,
                Italic = style.Italic,
                Outline = style.Outline,
                FontName = style.FontName,
                Text = Json.String(item["text"]),
            };
            if (Json.String(item["id"]) is { Length: > 0 } id) annotation = annotation with { Uuid = id };
            result.Add(annotation);
        }
        return result;
    }

    internal static JsonObject WriteStyle(ToolStyle s)
    {
        var style = new JsonObject
        {
            ["color"] = new JsonObject { ["red"] = (int)((s.Color >> 16) & 0xFF), ["green"] = (int)((s.Color >> 8) & 0xFF), ["blue"] = (int)(s.Color & 0xFF) },
            ["opacity"] = Number(s.Opacity),
            ["lineWidth"] = Number(s.LineWidth),
            // The first five keys are always there: a reader may insist on them.
            ["fontSize"] = Number(s.FontSize > 0 ? s.FontSize : ToolStyle.DefaultFontSize),
            ["strength"] = Number(s.Strength > 0 ? s.Strength : ToolStyle.DefaultStrength),
        };
        // The additions of spec 02 §2.8, each left out at its default.
        if (s.Line != LineStyle.Solid) style["lineStyle"] = s.Line == LineStyle.Dashed ? "dashed" : "dotted";
        if (s.Filled) style["filled"] = true;
        if (s.CornerRadius > 0) style["cornerRadius"] = Number(s.CornerRadius);
        if (s.Form != AnnotationForm.Auto) style["mode"] = s.Form == AnnotationForm.Stroke ? "brush" : "rectangle";
        if (s.Bold) style["bold"] = true;
        if (s.Italic) style["italic"] = true;
        if (s.Outline) style["outline"] = true;
        if (!string.IsNullOrWhiteSpace(s.FontName)) style["fontName"] = s.FontName;
        return style;
    }

    internal static ToolStyle ReadStyle(JsonObject? style, ToolStyle standard)
    {
        if (style is null) return standard;
        uint color = standard.Color;
        if (style["color"] is JsonObject c && Json.Float(c["red"]) is { } r && Json.Float(c["green"]) is { } g && Json.Float(c["blue"]) is { } b)
            color = ((uint)Math.Clamp(r, 0, 255) << 16) | ((uint)Math.Clamp(g, 0, 255) << 8) | (uint)Math.Clamp(b, 0, 255);
        return new ToolStyle
        {
            Color = color,
            Opacity = Math.Clamp(Json.Float(style["opacity"]) ?? standard.Opacity, 0f, 1f),
            LineWidth = MathF.Max(0.5f, Json.Float(style["lineWidth"]) ?? standard.LineWidth),
            FontSize = MathF.Max(1f, Json.Float(style["fontSize"]) ?? standard.FontSize),
            Strength = MathF.Max(1f, Json.Float(style["strength"]) ?? standard.Strength),
            Line = Json.String(style["lineStyle"]) switch { "dashed" => LineStyle.Dashed, "dotted" => LineStyle.Dotted, _ => LineStyle.Solid },
            Filled = Json.True(style["filled"]),
            CornerRadius = MathF.Max(0f, Json.Float(style["cornerRadius"]) ?? 0f),
            Form = Json.String(style["mode"]) switch { "brush" => AnnotationForm.Stroke, "rectangle" => AnnotationForm.Box, _ => AnnotationForm.Auto },
            Bold = Json.True(style["bold"]),
            Italic = Json.True(style["italic"]),
            Outline = Json.True(style["outline"]),
            FontName = Json.String(style["fontName"]) is { } font && font.Trim().Length > 0 ? font.Trim() : null,
        };
    }

    // Two decimals are plenty for a pixel position and keep the text short.
    private static JsonValue Number(float value) => JsonValue.Create(float.IsFinite(value) ? Math.Round((double)value, 2) : 0.0);
}

/// <summary>What a tool draws with: the <c>style</c> object of spec 02 §2.8.</summary>
public sealed record ToolStyle
{
    public const uint DefaultColor = 0xE53935;
    public const float DefaultFontSize = 18f, DefaultStrength = 12f;
    public const float MinLineWidth = 1f, MaxLineWidth = 40f, MinFontSize = 8f, MaxFontSize = 96f;
    public const float MinStrength = 2f, MaxStrength = 60f, MinOpacity = 0.05f;

    public uint Color { get; init; } = DefaultColor;
    public float Opacity { get; init; } = 1f;
    public float LineWidth { get; init; } = 3f;
    public float FontSize { get; init; } = DefaultFontSize;
    public float Strength { get; init; } = DefaultStrength;
    public LineStyle Line { get; init; }
    public bool Filled { get; init; }
    public float CornerRadius { get; init; }
    /// <summary>Marker, eraser, mosaic, blur: brush or rectangle, when it is not the tool's usual one.</summary>
    public AnnotationForm Form { get; init; }
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Outline { get; init; }
    /// <summary>Text: the font family; null for the standard one.</summary>
    public string? FontName { get; init; }

    /// <summary>What a tool starts with before the user changes anything (spec 02 §2.7).</summary>
    public static ToolStyle Default(AnnotationKind kind) => kind switch
    {
        AnnotationKind.Marker => new ToolStyle { Color = 0xFDD835, Opacity = 0.4f, LineWidth = 16f },
        // The width counts in brush mode only.
        AnnotationKind.Eraser or AnnotationKind.Mosaic or AnnotationKind.Blur => new ToolStyle { LineWidth = 16f },
        _ => new ToolStyle(),
    };

    /// <summary>What the size on the toolbar means for a tool in this style (spec 02 §2.7).</summary>
    public static SizeKind SizeOf(AnnotationKind kind, AnnotationForm form) => kind switch
    {
        AnnotationKind.Text => SizeKind.FontSize,
        // A rectangle of mosaic or blur has no line: its size is the strength.
        AnnotationKind.Mosaic or AnnotationKind.Blur when !AnnotationGeometry.IsStroke(kind, form) => SizeKind.Strength,
        _ => SizeKind.LineWidth,
    };

    /// <summary>The value of the size the wheel and the size keys change.</summary>
    public float Size(AnnotationKind kind) => SizeOf(kind, Form) switch
    {
        SizeKind.FontSize => FontSize,
        SizeKind.Strength => Strength,
        _ => LineWidth,
    };

    /// <summary>The size the wheel and the size keys change: the font size for text, the strength for a rectangle of mosaic or blur, else the stroke width.</summary>
    public ToolStyle WithSizeStep(AnnotationKind kind, int steps) => SizeOf(kind, Form) switch
    {
        SizeKind.FontSize => this with { FontSize = Math.Clamp(FontSize + steps, MinFontSize, MaxFontSize) },
        SizeKind.Strength => WithStrengthStep(steps),
        _ => this with { LineWidth = Math.Clamp(LineWidth + steps, MinLineWidth, MaxLineWidth) },
    };

    public ToolStyle WithStrengthStep(int steps) => this with { Strength = Math.Clamp(Strength + steps, MinStrength, MaxStrength) };

    // What the sizes are in physical pixels on a screen with this scale factor.
    public float LinePx(float scale) => MathF.Max(1f, MathF.Round(LineWidth * scale));

    /// <summary>The side of a mosaic block, or twice the blur radius.</summary>
    public float StrengthPx(float scale) => MathF.Max(2f, MathF.Round(Strength * scale));

    public int FontPx(float scale) => Dip.Px(FontSize, scale);

    /// <summary>Opacity moves in steps of 5 % and never reaches nothing at all.</summary>
    public ToolStyle WithOpacity(float opacity) => this with { Opacity = float.IsFinite(opacity) ? Math.Clamp(MathF.Round(opacity * 20f) / 20f, MinOpacity, 1f) : Opacity };
}

/// <summary>Which number the size control of the toolbar stands for.</summary>
public enum SizeKind
{
    LineWidth,
    FontSize,
    Strength,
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
        set
        {
            if (this[kind] == value) return;
            _styles[kind] = value;
            Changed = true;
        }
    }

    /// <summary>Whether a style is different from what was read or last written.</summary>
    public bool Changed { get; set; }

    public string ToJson()
    {
        var styles = new JsonObject();
        foreach (var kind in Enum.GetValues<AnnotationKind>())
        {
            if (!_styles.TryGetValue(kind, out var s) || s == ToolStyle.Default(kind)) continue;
            styles[AnnotationJson.ToolName(kind)] = AnnotationJson.WriteStyle(s);
        }
        return new JsonObject { ["version"] = 1, ["styles"] = styles }.ToJsonString(Json.WriteOptions);
    }

    /// <summary>Reads what <see cref="ToJson"/> wrote. Anything unreadable just leaves the defaults.</summary>
    public static ToolStyles FromJson(string json)
    {
        var result = new ToolStyles();
        try
        {
            if (JsonNode.Parse(json, documentOptions: Json.ReadOptions) is JsonObject file && file["styles"] is JsonObject styles)
                foreach (var (name, value) in styles)
                    if (AnnotationJson.ToolOf(name) is { } kind && value is JsonObject style)
                        result[kind] = AnnotationJson.ReadStyle(style, ToolStyle.Default(kind));
        }
        catch (JsonException)
        {
        }
        result.Changed = false;
        return result;
    }
}
