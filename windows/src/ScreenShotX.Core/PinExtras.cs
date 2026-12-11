using System.Buffers;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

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

/// <summary>Turns the pieces of an animated image into whole frames (spec 03 §3.2).</summary>
public static unsafe class Animation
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
        if (canvasWidth <= 0 || canvasHeight <= 0) return frames;
        long canvasBytes = (long)canvasWidth * canvasHeight * 4;
        if (canvasBytes > Array.MaxLength) throw new ArgumentOutOfRangeException(nameof(canvasWidth));

        var canvas = new byte[(int)canvasBytes];
        foreach (var piece in pieces)
        {
            bool validPiece = piece.Width > 0 && piece.Height > 0 && piece.Bgra is not null
                && (long)piece.Width * piece.Height * 4 <= piece.Bgra.Length;
            int left = Math.Max(0, piece.Left), top = Math.Max(0, piece.Top);
            int right = validPiece ? (int)Math.Min(canvasWidth, (long)piece.Left + piece.Width) : left;
            int bottom = validPiece ? (int)Math.Min(canvasHeight, (long)piece.Top + piece.Height) : top;
            int copyW = right - left, copyH = bottom - top;

            byte[]? savedPatch = null;
            int patchRowBytes = copyW * 4;
            if (copyW > 0 && copyH > 0)
            {
                if (piece.Disposal == DisposeToPrevious)
                {
                    savedPatch = ArrayPool<byte>.Shared.Rent(patchRowBytes * copyH);
                    for (int y = top; y < bottom; y++)
                        Buffer.BlockCopy(canvas, (y * canvasWidth + left) * 4, savedPatch, (y - top) * patchRowBytes, patchRowBytes);
                }

                fixed (byte* srcBase = piece.Bgra)
                fixed (byte* dstBase = canvas)
                {
                    var zero = Vector256<byte>.Zero;
                    var alphaShuf = Vector256.Create(
                        (byte)3, 3, 3, 3, 7, 7, 7, 7, 11, 11, 11, 11, 15, 15, 15, 15,
                        3, 3, 3, 3, 7, 7, 7, 7, 11, 11, 11, 11, 15, 15, 15, 15);

                    for (int y = top; y < bottom; y++)
                    {
                        byte* sr = srcBase + (((long)(y - piece.Top) * piece.Width) + (left - piece.Left)) * 4;
                        byte* dr = dstBase + ((long)y * canvasWidth + left) * 4;
                        int bytes = patchRowBytes, i = 0;
                        if (Avx2.IsSupported)
                        {
                            for (; i <= bytes - 32; i += 32)
                            {
                                var sv = Avx.LoadVector256(sr + i);
                                var dv = Avx.LoadVector256(dr + i);
                                var alphas = Avx2.Shuffle(sv, alphaShuf);
                                var transparent = Avx2.CompareEqual(alphas, zero);
                                Avx.Store(dr + i, Avx2.BlendVariable(sv, dv, transparent));
                            }
                        }
                        for (; i < bytes; i += 4)
                            if (sr[i + 3] != 0) *(uint*)(dr + i) = *(uint*)(sr + i);
                    }
                }
            }

            frames.Add((byte[])canvas.Clone());

            if (savedPatch is not null)
            {
                for (int y = top; y < bottom; y++)
                    Buffer.BlockCopy(savedPatch, (y - top) * patchRowBytes, canvas, (y * canvasWidth + left) * 4, patchRowBytes);
                ArrayPool<byte>.Shared.Return(savedPatch);
            }
            else if (piece.Disposal == DisposeToBackground && copyW > 0 && copyH > 0)
            {
                for (int y = top; y < bottom; y++)
                    Array.Clear(canvas, (y * canvasWidth + left) * 4, patchRowBytes);
            }
        }
        return frames;
    }
}
