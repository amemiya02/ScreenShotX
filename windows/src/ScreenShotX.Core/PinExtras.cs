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
    public bool IsIdentity => QuarterTurns == 0 && !FlippedHorizontally;

    /// <summary>The three fields of the manifest as one orientation.</summary>
    public static PinOrientation From(int quarterTurns, bool flippedHorizontally, bool flippedVertically) =>
        new(Wrap(quarterTurns + (flippedVertically ? 2 : 0)), flippedHorizontally ^ flippedVertically);

    // Turning a mirrored picture clockwise is the same as mirroring one that was turned the other way.
    public PinOrientation RotatedClockwise() => new(Wrap(QuarterTurns + (FlippedHorizontally ? -1 : 1)), FlippedHorizontally);

    public PinOrientation RotatedCounterClockwise() => new(Wrap(QuarterTurns + (FlippedHorizontally ? 1 : -1)), FlippedHorizontally);

    public PinOrientation FlippedLeftToRight() => new(QuarterTurns, !FlippedHorizontally);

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

/// <summary>Turns the pieces of an animated image into whole frames (spec 03 §3.2).</summary>
public static class Animation
{
    public const int DisposeToBackground = 2, DisposeToPrevious = 3;

    /// <summary>
    /// A frame's time on screen from the GIF delay, which counts hundredths of a second. Files
    /// that ask for less than two hundredths are shown at a tenth of a second per frame, as
    /// browsers do: such values come from old tools and were never meant literally.
    /// </summary>
    public static int DelayMilliseconds(int hundredths) => hundredths < 2 ? 100 : Math.Min(hundredths, 6000) * 10;

    /// <summary>The frames as full pictures of the canvas size, top-down BGRA with straight alpha.</summary>
    public static List<byte[]> Compose(int canvasWidth, int canvasHeight, IReadOnlyList<AnimationPiece> pieces)
    {
        var frames = new List<byte[]>(pieces.Count);
        var canvas = new byte[canvasWidth * canvasHeight * 4];
        foreach (var piece in pieces)
        {
            byte[]? before = piece.Disposal == DisposeToPrevious ? (byte[])canvas.Clone() : null;
            int left = Math.Max(0, piece.Left), top = Math.Max(0, piece.Top);
            int right = Math.Min(canvasWidth, piece.Left + piece.Width), bottom = Math.Min(canvasHeight, piece.Top + piece.Height);
            for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            {
                int from = ((y - piece.Top) * piece.Width + (x - piece.Left)) * 4;
                if (piece.Bgra[from + 3] == 0) continue;
                Buffer.BlockCopy(piece.Bgra, from, canvas, (y * canvasWidth + x) * 4, 4);
            }
            frames.Add((byte[])canvas.Clone());

            if (before is not null) canvas = before;
            else if (piece.Disposal == DisposeToBackground)
                for (int y = top; y < bottom; y++)
                    Array.Clear(canvas, (y * canvasWidth + left) * 4, Math.Max(0, right - left) * 4);
        }
        return frames;
    }
}

/// <summary>Where a pin's picture goes on a printed page (spec 03 §3.9).</summary>
public static class PrintLayout
{
    /// <summary>
    /// The picture's place on the page, in the printer's dots, from the top-left corner of the
    /// printable area: as large as it is on a screen at 100 % (96 pixels to the inch times the
    /// pin's scale factor), made smaller when it would not fit, never larger; centred between
    /// left and right, at the top.
    /// </summary>
    /// <param name="pixelsPerInch">How many of the picture's pixels make an inch on the screen it was pinned on.</param>
    public static RectI Fit(int imageWidth, int imageHeight, double pixelsPerInch, int pageWidth, int pageHeight, int dotsPerInchX, int dotsPerInchY)
    {
        if (imageWidth < 1 || imageHeight < 1 || pageWidth < 1 || pageHeight < 1 || pixelsPerInch <= 0) return default;
        double width = imageWidth / pixelsPerInch * dotsPerInchX, height = imageHeight / pixelsPerInch * dotsPerInchY;
        double shrink = Math.Min(1, Math.Min(pageWidth / width, pageHeight / height));
        int w = Math.Clamp((int)Math.Round(width * shrink), 1, pageWidth), h = Math.Clamp((int)Math.Round(height * shrink), 1, pageHeight);
        return new RectI((pageWidth - w) / 2, 0, w, h);
    }
}
