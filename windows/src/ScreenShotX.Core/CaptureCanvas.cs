namespace ScreenShotX.Core;

/// <summary>What a press of the left button on the capture screen asks the program to do.</summary>
public enum PressKind
{
    /// <summary>Nothing more: the press was dealt with here, or was on nothing.</summary>
    None,
    /// <summary>A button of the toolbar.</summary>
    Button,
    /// <summary>A cell of the toolbar's second row.</summary>
    Option,
    /// <summary>The label with the selection's size.</summary>
    SizeLabel,
    /// <summary>The text tool was used on an empty spot: typing starts there.</summary>
    NewText,
    /// <summary>A text annotation is to be typed again.</summary>
    Retype,
    /// <summary>A double click inside the selection.</summary>
    DoubleClick,
}

public readonly record struct PressResult(PressKind Kind, ToolbarButton Button = default, ToolOption Option = default, Annotation? Text = null);

/// <summary>
/// The mouse on the capture screen: what a press takes hold of, what follows the pointer, and
/// how it ends (spec 01 §1.2 to §1.4, 02 §2.2). Belongs to one capture and knows nothing about windows.
/// </summary>
/// <param name="gesture">What the left button holds; the editor uses the same one.</param>
public sealed class CaptureCanvas(SelectionModel model, PointerGesture gesture)
{
    // The pointer hardly ever stands still during a click.
    private const float ClickSlopDip = 2f;

    // The document before and after the last press, when that was a click on the picture; null when it was anything else.
    private (AnnotationState Before, AnnotationState After)? _click;
    private AnnotationState _before = AnnotationState.Empty;
    private PointI _pressed;
    private bool _dragged;

    public SelectionModel Model => model;

    public PointerGesture Gesture => gesture;

    public required AnnotationEditor Editor { get; set; }

    /// <summary>The selection cannot be moved, resized or chosen again: a pin being annotated, the whiteboard.</summary>
    public bool FixedRegion { get; init; }

    public bool Whiteboard { get; init; }

    /// <summary>The left button went down.</summary>
    /// <param name="second">The system says this is the second press of a double click.</param>
    /// <param name="toolbar">Where the toolbar is; null while it is not shown.</param>
    /// <param name="sizeLabel">Where the size label is, if a click on it would do something.</param>
    /// <param name="grabRadius">How near the pointer must be to an edge of the selection to take it.</param>
    /// <param name="spent">The press has done its work already: it ended the typing of a text.</param>
    public PressResult Press(PointI p, PointerKeys keys = PointerKeys.None, bool second = false, ToolbarLayout? toolbar = null, RectI? sizeLabel = null, int grabRadius = 6, bool spent = false)
    {
        // The button cannot go down while it is down: what it held was never let go of.
        Gesture.End(keep: true);
        var first = _click;
        _click = null;
        _before = Editor.Document.State;
        _pressed = p;
        _dragged = false;

        // After a click on a button, or after a drag, a quick second press is just another press.
        // The toolbar may have come up under the pointer only after the first click.
        if (second && first is { } click && DoubleClick(p, click.Before, click.After) is { } done) return done;
        if (toolbar is not null && toolbar.Bar.Contains(p)) return spent ? default : PressToolbar(p, toolbar);

        var result = spent ? default : PressPicture(p, keys, sizeLabel, grabRadius);
        if (result.Kind == PressKind.None && !Gesture.IsHeld) _click = (_before, Editor.Document.State);
        return result;
    }

    /// <summary>What the second press of a double click does; null when it is a press like any other.</summary>
    private PressResult? DoubleClick(PointI p, AnnotationState before, AnnotationState after)
    {
        // It ends a polyline, whose last point its first click has placed.
        if (Editor.InPolyline && (Editor.FinishPolyline() || Whiteboard)) return default(PressResult);
        if (Model.Selection is not { } selection || !selection.Contains(p)) return null;
        if (Editor.Tool == AnnotationKind.Text && Editor.BeginRetype(p) is { } text) return new PressResult(PressKind.Retype, Text: text);
        // On the whiteboard, where everything is drawing, it must not end the drawing.
        if (Whiteboard) return null;
        // What the first click drew was not meant (spec 02 §2.2, mis-click protection).
        Editor.TakeBack(before, after);
        return new PressResult(PressKind.DoubleClick);
    }

    private PressResult PressToolbar(PointI p, ToolbarLayout toolbar)
    {
        if (toolbar.ButtonAt(p) is >= 0 and var button) return new PressResult(PressKind.Button, Button: AnnotationEditor.Buttons[button]);
        if (toolbar.SwatchAt(p) is >= 0 and var swatch) Editor.SetColor(AnnotationEditor.Palette[swatch]);
        if (toolbar.OptionAt(p) is >= 0 and var option)
        {
            if (Editor.Options[option] != ToolOption.Opacity) return new PressResult(PressKind.Option, Option: Editor.Options[option]);
            Editor.BeginOpacity(p, toolbar.Options[option]);
        }
        return default;
    }

    private PressResult PressPicture(PointI p, PointerKeys keys, RectI? sizeLabel, int grabRadius)
    {
        var selection = Model.Selection;
        // With Ctrl held, a press takes hold of the annotation under the pointer whatever made
        // it, strokes and polylines included (spec 02 §2.2).
        if (keys.HasFlag(PointerKeys.Ctrl) && !Editor.InPolyline && selection is { } within && within.Contains(p) && Editor.BeginEdit(p, any: true)) return default;
        if (sizeLabel is { } label && label.Contains(p)) return new PressResult(PressKind.SizeLabel);

        // With a tool selected, a press inside the selection draws, or picks up an annotation
        // made with that tool, instead of moving the selection; its edges and corners still resize.
        if (Editor.Tool is { } tool && selection is { } area && (FixedRegion ? area.Contains(p) : Model.HitTest(p, grabRadius) == HitZone.Inside))
        {
            if (Editor.InPolyline) Editor.AddPolylinePoint(p, keys);
            else if (Editor.BeginEdit(p)) return default;
            else if (tool == AnnotationKind.Text)
            {
                Editor.Deselect();
                return new PressResult(PressKind.NewText);
            }
            else if (tool == AnnotationKind.Number) Editor.PlaceNumber(p);
            else Editor.BeginDraft(p);
            return default;
        }
        if (!FixedRegion && Model.BeginDrag(p, grabRadius))
            Gesture.Begin((to, held) => Model.DragTo(to, held.HasFlag(PointerKeys.Space), held.HasFlag(PointerKeys.Shift)),
                keep =>
                {
                    if (keep) Model.EndDrag();
                    else Model.CancelDrag();
                });
        return default;
    }

    /// <summary>The pointer moved. Returns whether anything followed it.</summary>
    public bool Move(PointI p, PointerKeys keys = PointerKeys.None)
    {
        // The opacity can be dragged while a polyline waits for its next point.
        if (Editor.InPolyline && !Gesture.IsHeld)
        {
            Editor.MovePolyline(p, keys);
            return true;
        }
        if (!Gesture.IsHeld) return false;
        float slop = MathF.Ceiling(ClickSlopDip * Editor.ScaleAt(p));
        _dragged |= Math.Abs((long)p.X - _pressed.X) > slop || Math.Abs((long)p.Y - _pressed.Y) > slop;
        Gesture.Move(p, keys);
        return true;
    }

    /// <summary>The left button was let go. Returns what had been done to the selection.</summary>
    public DragKind Release(PointI p, PointerKeys keys = PointerKeys.None)
    {
        if (!Gesture.IsHeld) return DragKind.None;
        Move(p, keys);
        var drag = Model.Drag;
        // A click takes the highlighted window (spec 01 §1.4), not the few pixels the hand has shaken.
        Gesture.End(keep: drag != DragKind.Create || _dragged || Model.Hover is null);
        if (!_dragged) _click = (_before, Editor.Document.State);
        if (drag == DragKind.Create) Model.AdoptHover();
        return drag;
    }

    /// <summary>
    /// Another button went down. While something is held that only ends the drag: what was drawn
    /// or changed stays, the selection goes back to what it was. Returns whether it did.
    /// </summary>
    public bool Interrupt()
    {
        _click = null;
        if (!Gesture.IsHeld) return false;
        if (Model.Drag != DragKind.None) Gesture.End(keep: false);
        else Editor.FinishPending();
        return true;
    }

    /// <summary>The drag cannot go on, or is not wanted: nothing of it stays.</summary>
    public void Cancel()
    {
        _click = null;
        Gesture.End(keep: false);
    }
}
