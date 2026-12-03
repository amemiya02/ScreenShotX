using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.Dxgi.Common;

namespace ScreenShotX.App.Capture;

/// <summary>Buttons of the annotation toolbar, in display order (spec 02 §2.6).</summary>
internal enum ToolbarButton
{
    Rectangle,
    Ellipse,
    Line,
    Arrow,
    Pen,
    Marker,
    Mosaic,
    Blur,
    Text,
    Undo,
    Redo,
    Cancel,
    Pin,
    Save,
    Copy,
}

/// <summary>
/// Annotation state of one capture: the document, the selected tool and its settings, and the
/// shape currently being drawn. Knows nothing about windows.
///
/// The toolbar's size, the palette and the default colour and width are provisional: the spec
/// does not give them yet (02 §2.6 is still to be observed).
/// </summary>
internal sealed class AnnotationEditor
{
    public static readonly ToolbarButton[] Buttons = Enum.GetValues<ToolbarButton>();

    public static readonly uint[] Palette =
        [0xE53935, 0xFB8C00, 0xFDD835, 0x43A047, 0x1E88E5, 0x8E24AA, 0x000000, 0xFFFFFF];

    public const float ButtonDip = 30f;
    public const float PaddingDip = 4f;
    public const float GapDip = 8f;
    public const float MinStrokeDip = 1f, MaxStrokeDip = 40f;
    public const float FontDip = 18f;
    public const float MosaicBlockDip = 10f;
    public const float BlurRadiusDip = 6f;
    /// <summary>The marker is this many times as wide as the other tools, and see-through.</summary>
    public const float MarkerWidthFactor = 5f, MarkerOpacity = 0.4f;

    private byte[]? _mosaic, _blur;

    public AnnotationDocument Document { get; } = new();

    /// <summary>The selected tool; null when not annotating.</summary>
    public AnnotationKind? Tool { get; set; }

    public uint Color { get; set; } = Palette[0];
    public float StrokeDip { get; set; } = 3f;

    /// <summary>The shape being dragged out; not part of the document until the button is released.</summary>
    public Annotation? Draft { get; private set; }

    public bool HasContent => Document.Items.Count > 0;

    public IEnumerable<Annotation> Visible => Draft is null ? Document.Items : Document.Items.Append(Draft);

    /// <summary>Whether a mosaic or blur annotation is around that needs the processed copy of the picture.</summary>
    public bool Needs(AnnotationKind kind) => Visible.Any(a => a.Kind == kind);

    /// <summary>The frame changed: the processed copies are of the old picture.</summary>
    public void ForgetSources() => _mosaic = _blur = null;

    public ToolbarLayout Layout(RectI selection, MonitorInfo monitor)
    {
        float s = monitor.Scale;
        return ToolbarLayout.Compute(selection, monitor.Bounds, Buttons.Length, Tool is null ? 0 : Palette.Length,
            OverlayStyle.Px(ButtonDip, s), OverlayStyle.Px(PaddingDip, s), OverlayStyle.Px(GapDip, s));
    }

    public static AnnotationKind? ToolOf(ToolbarButton button) => button switch
    {
        ToolbarButton.Rectangle => AnnotationKind.Rectangle,
        ToolbarButton.Ellipse => AnnotationKind.Ellipse,
        ToolbarButton.Line => AnnotationKind.Line,
        ToolbarButton.Arrow => AnnotationKind.Arrow,
        ToolbarButton.Pen => AnnotationKind.Pen,
        ToolbarButton.Mosaic => AnnotationKind.Mosaic,
        ToolbarButton.Marker => AnnotationKind.Marker,
        ToolbarButton.Blur => AnnotationKind.Blur,
        ToolbarButton.Text => AnnotationKind.Text,
        _ => null,
    };

    public void BeginDraft(PointI p, float scale)
    {
        if (Tool is not { } tool || tool == AnnotationKind.Text) return;
        var start = new PointF2(p.X, p.Y);
        Draft = new Annotation
        {
            Id = 0,
            Kind = tool,
            Points = IsFreehand(tool) ? [start] : [start, start],
            Color = Color,
            Opacity = tool == AnnotationKind.Marker ? MarkerOpacity : 1f,
            StrokeWidth = MathF.Max(1f, MathF.Round(StrokeDip * scale * (tool == AnnotationKind.Marker ? MarkerWidthFactor : 1f))),
        };
    }

    public void UpdateDraft(PointI p, bool constrain)
    {
        if (Draft is not { } draft) return;
        var point = new PointF2(p.X, p.Y);
        if (IsFreehand(draft.Kind))
        {
            if (draft.Points[^1] != point) Draft = draft with { Points = [.. draft.Points, point] };
            return;
        }
        if (constrain) point = AnnotationGeometry.Constrain(draft.Kind, draft.Points[0], point);
        Draft = draft with { Points = [draft.Points[0], point] };
    }

    /// <summary>Adds the finished shape to the document. A shape with no extent is dropped.</summary>
    public void CommitDraft()
    {
        if (Draft is not { } draft) return;
        Draft = null;
        if (!IsFreehand(draft.Kind) && draft.Points[0] == draft.Points[1]) return;
        Document.Add(draft);
    }

    public void CancelDraft() => Draft = null;

    private static bool IsFreehand(AnnotationKind kind) => kind is AnnotationKind.Pen or AnnotationKind.Marker;

    public void AddText(string text, PointI topLeft, float fontPx)
    {
        // An empty text box produces no annotation (spec 02 §2.4).
        if (string.IsNullOrWhiteSpace(text)) return;
        Document.Add(new Annotation
        {
            Id = 0,
            Kind = AnnotationKind.Text,
            Points = [new PointF2(topLeft.X, topLeft.Y)],
            Color = Color,
            Text = text.Replace("\r\n", "\n"),
            FontSize = fontPx,
        });
    }

    /// <summary>
    /// The pixelated or blurred copy of the whole frozen frame, made the first time such an
    /// annotation is drawn and shared by the screen and the final image so both show the same.
    /// </summary>
    public byte[] Source(AnnotationKind kind, Frame frame, float scale)
    {
        if (kind == AnnotationKind.Blur)
            return _blur ??= ImageOps.Blur(frame.CopyOpaque(frame.Bounds), frame.Width, frame.Height, OverlayStyle.Px(BlurRadiusDip, scale));
        return _mosaic ??= ImageOps.Pixelate(frame.CopyOpaque(frame.Bounds), frame.Width, frame.Height, OverlayStyle.Px(MosaicBlockDip, scale));
    }

    public static readonly AnnotationKind[] SourceKinds = [AnnotationKind.Mosaic, AnnotationKind.Blur];

    /// <summary>The selected part of the frame with the annotations drawn into it, as top-down opaque BGRA.</summary>
    public unsafe byte[] Compose(Frame frame, RectI selection, float scale)
    {
        using var canvas = Frame.Create(selection);
        PInvoke.BitBlt(canvas.DC, 0, 0, selection.Width, selection.Height, frame.DC,
            selection.Left - frame.Bounds.Left, selection.Top - frame.Bounds.Top, ROP_CODE.SRCCOPY);

        var props = new D2D1_RENDER_TARGET_PROPERTIES
        {
            type = D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_DEFAULT,
            pixelFormat = new D2D1_PIXEL_FORMAT { format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_IGNORE },
            dpiX = 96,
            dpiY = 96,
        };
        ID2D1DCRenderTarget* target;
        Graphics.D2D->CreateDCRenderTarget(&props, &target);
        try
        {
            var area = new RECT { right = selection.Width, bottom = selection.Height };
            target->BindDC(canvas.DC, &area);
            target->BeginDraw();
            using (var renderer = new AnnotationRenderer((ID2D1RenderTarget*)target) { Origin = new PointI(selection.Left, selection.Top) })
            {
                foreach (var kind in SourceKinds)
                    if (Needs(kind)) renderer.SetSource(kind, Source(kind, frame, scale), frame.Bounds, selection);
                renderer.Draw(Document.Items, selection);
            }
            var hr = target->EndDraw();
            if (hr.Failed) Log.Warn($"Drawing annotations into the image failed 0x{hr.Value:X8}");
        }
        finally
        {
            target->Release();
        }
        PInvoke.GdiFlush();
        return canvas.CopyOpaque(selection);
    }
}
