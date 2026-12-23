using System.Runtime.InteropServices;
using ScreenShotX.App.Capture;
using ScreenShotX.Core;

namespace ScreenShotX.App.Tests;

/// <summary>The picture a capture hands out: the frozen screen with the annotations in it (spec 02 §2.7).</summary>
[Collection("Capture")]
public sealed class CapturePictureTests : IDisposable
{
    // A desktop whose main screen is not its top-left one.
    private static readonly RectI Desktop = new(-300, -200, 640, 420), Selection = new(-251, -153, 500, 330);

    private readonly Frame _frame = Frame.Create(Desktop);

    public CapturePictureTests() => new Random(7).NextBytes(Pixels);

    private unsafe Span<byte> Pixels => new(_frame.Pixels, _frame.Stride * _frame.Height);

    public void Dispose() => _frame.Dispose();

    private static Annotation Make(AnnotationKind kind, AnnotationForm form, params PointF2[] points) =>
        new() { Id = 0, Kind = kind, Form = form, Points = points, Strength = 14, StrokeWidth = 20, Color = 0xE53935 };

    private byte[] Compose(params Annotation[] annotations) => CapturePicture.Compose(_frame, Selection, annotations);

    private static uint At(ReadOnlySpan<byte> picture, RectI area, int x, int y) =>
        MemoryMarshal.Read<uint>(picture[(((y - area.Y) * area.Width + x - area.X) * 4)..]) | 0xFF000000;

    [Fact]
    public void Mosaic_blur_and_eraser_show_the_screen_as_it_is_when_reworked_whole()
    {
        byte[] coarse = ImageOps.Pixelate(Pixels, Desktop.Width, Desktop.Height, 14), blurred = ImageOps.Blur(Pixels, Desktop.Width, Desktop.Height, 7);
        var plain = _frame.CopyOpaque(Desktop);
        // Boxes that are cut by the selection, touch, and lie across the middle of the desktop.
        RectI mosaic = new(-270, -100, 133, 90), blur = new(-20, -31, 141, 77), clear = new(-200, -60, 31, 32), second = new(150, 60, 200, 200);
        PointF2[] Box(RectI r) => [new(r.Left, r.Top), new(r.Right, r.Bottom)];
        byte[] picture = Compose(
            Make(AnnotationKind.Mosaic, AnnotationForm.Auto, Box(mosaic)), Make(AnnotationKind.Blur, AnnotationForm.Auto, Box(blur)),
            Make(AnnotationKind.Mosaic, AnnotationForm.Auto, Box(second)),
            // A straight brush stroke, 20 wide, from the middle of its first pixel row to the last.
            Make(AnnotationKind.Mosaic, AnnotationForm.Stroke, new(-100, 100), new(100, 100)),
            Make(AnnotationKind.Eraser, AnnotationForm.Box, Box(clear)));
        for (int y = Selection.Top; y < Selection.Bottom; y++)
        for (int x = Selection.Left; x < Selection.Right; x++)
        {
            var p = new PointI(x, y);
            var from = clear.Contains(p) ? plain : blur.Contains(p) ? blurred : mosaic.Contains(p) || second.Contains(p) ? coarse : plain;
            if (x is >= -115 and <= 115 && y is >= 88 and <= 112)
            {
                // The edge of a brush is soft; its middle is not.
                if (x is < -100 or > 100 || y is < 92 or > 107) continue;
                from = coarse;
            }
            if (At(picture, Selection, x, y) != At(from, Desktop, x, y)) Assert.Fail($"({x}, {y}) is {At(picture, Selection, x, y):X8} instead of {At(from, Desktop, x, y):X8}");
        }
    }

    [Fact]
    public void A_picture_whose_annotations_could_not_be_drawn_is_drawn_again()
    {
        var hidden = Make(AnnotationKind.Mosaic, AnnotationForm.Auto, new(-200, -100), new(200, 100));
        byte[] expected = Compose(hidden);
        CapturePicture.FailDraws = 1;
        byte[] picture = Compose(hidden);
        Assert.Equal(0, CapturePicture.FailDraws);
        Assert.Equal(expected, picture);
    }

    [Fact]
    public void Without_its_annotations_no_picture_is_handed_out()
    {
        CapturePicture.FailDraws = 2;
        Assert.ThrowsAny<Exception>(() => Compose(Make(AnnotationKind.Mosaic, AnnotationForm.Auto, new(-200, -100), new(200, 100))));
        Assert.Equal(0, CapturePicture.FailDraws);
    }
}
