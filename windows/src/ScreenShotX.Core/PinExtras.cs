using System.Runtime.Intrinsics;

namespace ScreenShotX.Core;

/// <summary>What the paste key can make a pin from, in the order it is tried (spec 03 §3.2, §3.9).</summary>
public enum ClipboardPick
{
    Image,
    Color,
    Html,
    Text,
    Files,
}

/// <summary>Which clipboard content becomes a pin, given the settings (spec 03 §3.2, §3.9).</summary>
public static class ClipboardRules
{
    /// <summary>
    /// The kinds of content to try, best first; the first that yields a picture is pinned. A
    /// picture and a colour value are always pinned. Text, with or without formatting, only
    /// while <c>textToImage</c> is on; formatting is skipped with <c>pinIgnoreHtml</c>.
    /// </summary>
    public static List<ClipboardPick> Order(bool hasImage, bool textIsColor, bool hasHtml, bool hasText, bool hasFiles, Settings settings)
    {
        var order = new List<ClipboardPick>();
        if (hasImage) order.Add(ClipboardPick.Image);
        if (textIsColor) order.Add(ClipboardPick.Color);
        if (settings.TextToImage)
        {
            if (hasHtml && !settings.PinIgnoreHtml) order.Add(ClipboardPick.Html);
            if (hasText) order.Add(ClipboardPick.Text);
        }
        if (hasFiles) order.Add(ClipboardPick.Files);
        return order;
    }

    /// <summary>
    /// Whether the path of a copied file may be pinned as text: of a file that is not an image,
    /// and of an image file whose picture is on screen already (spec 03 §3.2).
    /// </summary>
    public static bool PinsFilePaths(Settings settings) => settings.TextToImage && !settings.NeverPinFilePaths;
}

/// <summary>
/// How a pin's image file is turned and mirrored when it is shown (spec 03 §3.10): clockwise
/// quarter turns first, then a mirror image left to right. A flip top to bottom is the same as
/// a flip left to right plus half a turn, so two values describe every case.
/// </summary>
public readonly record struct PinOrientation(int QuarterTurns, bool FlippedHorizontally)
{
    public bool IsIdentity => Wrap(QuarterTurns) == 0 && !FlippedHorizontally;

    /// <summary>The three fields of the manifest as one orientation.</summary>
    public static PinOrientation From(int quarterTurns, bool flippedHorizontally, bool flippedVertically) =>
        new(Wrap(quarterTurns + (flippedVertically ? 2 : 0)), flippedHorizontally ^ flippedVertically);

    // Turning a mirrored picture clockwise is the same as mirroring one that was turned the other way.
    public PinOrientation RotatedClockwise() => new(Wrap(QuarterTurns + (FlippedHorizontally ? -1 : 1)), FlippedHorizontally);

    public PinOrientation RotatedCounterClockwise() => new(Wrap(QuarterTurns + (FlippedHorizontally ? 1 : -1)), FlippedHorizontally);

    public PinOrientation FlippedLeftToRight() => new(Wrap(QuarterTurns), !FlippedHorizontally);

    public PinOrientation FlippedTopToBottom() => new(Wrap(QuarterTurns + 2), !FlippedHorizontally);

    /// <summary>The picture in this orientation. Width and height are updated.</summary>
    public byte[] Apply(byte[] bgra, ref int width, ref int height) =>
        IsIdentity ? bgra : ImageOps.Orient(bgra, ref width, ref height, QuarterTurns, FlippedHorizontally, false);

    private static int Wrap(int turns) => (turns % 4 + 4) % 4;
}

/// <summary>One frame of an animated image as its file stores it: a piece of the picture and what to do after it was shown.</summary>
/// <param name="Bgra">Top-down BGRA of the piece; alpha 0 leaves what is underneath.</param>
/// <param name="Disposal">The GIF disposal method: 2 clears the piece afterwards, 3 puts back what was there before, anything else leaves it.</param>
public sealed record AnimationPiece(int Left, int Top, int Width, int Height, byte[] Bgra, int Disposal);

/// <summary>
/// Puts the pieces of an animated image together, one after another, into whole frames (spec 03 §3.2).
/// </summary>
public sealed unsafe class Animation(int width, int height)
{
    public const int DisposeToBackground = 2, DisposeToPrevious = 3;

    private readonly byte[] _canvas = new byte[checked(width * height * 4)];

    /// <summary>
    /// A frame's time on screen from the GIF delay, which counts hundredths of a second. Files
    /// that ask for less than two hundredths are shown at a tenth of a second per frame, as
    /// browsers do: such values come from old tools and were never meant literally.
    /// </summary>
    public static int DelayMilliseconds(int hundredths) => hundredths < 2 ? 100 : Math.Min(hundredths, 6000) * 10;

    /// <summary>The next frame as a full picture, top-down BGRA with straight alpha.</summary>
    public byte[] Next(AnimationPiece piece)
    {
        int left = Math.Max(0, piece.Left), top = Math.Max(0, piece.Top);
        int right = (int)Math.Min(width, (long)piece.Left + piece.Width), bottom = (int)Math.Min(height, (long)piece.Top + piece.Height);
        int across = right - left;
        if (across <= 0 || bottom <= top || (long)piece.Width * piece.Height * 4 > piece.Bgra.Length) return (byte[])_canvas.Clone();

        // A piece that goes again without a trace is drawn on this frame only.
        byte[] drawn = piece.Disposal == DisposeToPrevious ? (byte[])_canvas.Clone() : _canvas;
        fixed (byte* source = piece.Bgra)
        fixed (byte* target = drawn)
        {
            for (int y = top; y < bottom; y++)
            {
                uint* from = (uint*)source + (long)(y - piece.Top) * piece.Width + left - piece.Left;
                uint* to = (uint*)target + (long)y * width + left;
                // What is fully transparent in the piece leaves the canvas as it is.
                int x = 0;
                for (; x <= across - 4; x += 4)
                {
                    var pixels = Vector128.Load(from + x);
                    Vector128.ConditionalSelect(Vector128.LessThan(pixels, Vector128.Create(0x01000000u)), Vector128.Load(to + x), pixels).Store(to + x);
                }
                for (; x < across; x++)
                    if (from[x] >= 0x01000000) to[x] = from[x];
            }
        }
        if (drawn != _canvas) return drawn;
        var frame = (byte[])_canvas.Clone();
        if (piece.Disposal == DisposeToBackground)
            for (int y = top; y < bottom; y++) Array.Clear(_canvas, (y * width + left) * 4, across * 4);
        return frame;
    }
}
