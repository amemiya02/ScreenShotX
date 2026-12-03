using System.Globalization;

namespace ScreenShotX.Core;

/// <summary>
/// The custom capture dialog's answer turned into a capture command (spec 01 §1.1, 04 §4.7):
/// a preset region, a delay, and optionally "copy at once".
/// </summary>
public static class CustomCapture
{
    /// <summary>The kinds of region the dialog offers, in the order it lists them.</summary>
    public static readonly CaptureRegion[] Regions =
    [
        CaptureRegion.Area, CaptureRegion.Size, CaptureRegion.Screen, CaptureRegion.Full,
        CaptureRegion.Window, CaptureRegion.Last, CaptureRegion.Interactive,
    ];

    public static bool NeedsPosition(CaptureRegion region) => region == CaptureRegion.Area;

    public static bool NeedsSize(CaptureRegion region) => region is CaptureRegion.Area or CaptureRegion.Size;

    /// <param name="x">Texts as typed. Position and size are whole physical pixels; only the ones the region needs are read.</param>
    /// <param name="delay">Seconds, 0 to 3600, may be fractional, with "." or ","; empty means none.</param>
    /// <param name="copy">Copy at once, without the capture screen. Ignored when the user selects on screen.</param>
    /// <param name="invalidField">The field that cannot be used: "x", "y", "width", "height" or "delay".</param>
    public static CaptureCommand? Build(CaptureRegion region, string x, string y, string width, string height, string delay, bool copy, out string? invalidField)
    {
        invalidField = null;
        int px = 0, py = 0, w = 0, h = 0;
        if (NeedsPosition(region))
        {
            if (!Whole(x, out px)) { invalidField = "x"; return null; }
            if (!Whole(y, out py)) { invalidField = "y"; return null; }
        }
        if (NeedsSize(region))
        {
            if (!Whole(width, out w) || w < 1) { invalidField = "width"; return null; }
            if (!Whole(height, out h) || h < 1) { invalidField = "height"; return null; }
        }

        double seconds = 0;
        string delayText = delay.Trim().Replace(',', '.');
        if (delayText.Length > 0 && (!double.TryParse(delayText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out seconds)
                                     || !double.IsFinite(seconds) || seconds < 0 || seconds > 3600))
        {
            invalidField = "delay";
            return null;
        }

        return new CaptureCommand
        {
            Region = region,
            Area = new RectI(px, py, w, h),
            DelaySeconds = seconds,
            Outputs = copy && region != CaptureRegion.Interactive ? CaptureOutputs.Clipboard : CaptureOutputs.None,
        };
    }

    private static bool Whole(string text, out int value) =>
        int.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
}
