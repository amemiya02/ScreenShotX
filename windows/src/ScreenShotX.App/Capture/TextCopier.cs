using ScreenShotX.App.Pin;

namespace ScreenShotX.App.Capture;

/// <summary>
/// Copies the text in a picture (spec 01 §1.10). The recognition runs in the background and
/// belongs to no capture: the one it was asked in is closed by the time it ends.
/// </summary>
internal static class TextCopier
{
    // Which recognition was asked for last. One that ends later than a newer one has nothing to say any more.
    private static int _latest;

    /// <summary>True while a recognition is on its way.</summary>
    public static bool Pending { get; private set; }

    /// <summary>How the last recognition ended.</summary>
    public static OcrResult? Last { get; private set; }

    /// <summary>Starts to recognize; the clipboard is only touched when something was found.</summary>
    public static void Start(byte[] bgra, int width, int height)
    {
        int mine = ++_latest;
        Pending = true;
        PinHint.Show(Strings.OcrWorking);
        TextRecognizer.RecognizeInBackground(bgra, width, height, result => UiThread.Post(() =>
        {
            if (mine == _latest) Finish(result);
        }));
    }

    private static void Finish(OcrResult result)
    {
        Pending = false;
        Last = result;
        switch (result.Outcome)
        {
            case OcrOutcome.Text:
                Copy(result);
                break;
            case OcrOutcome.Nothing:
                PinHint.Show(Strings.OcrNothing);
                break;
            case OcrOutcome.NoLanguage:
                PinHint.Show(Strings.OcrNoLanguage);
                break;
            default:
                PinHint.Show(Strings.OcrFailed);
                break;
        }
    }

    private static void Copy(OcrResult result)
    {
        if (!Clipboard.SetText(UiThread.Window, result.Text))
        {
            Feedback.TextNotCopied(() => Copy(result));
            return;
        }
        string message = result.CodesOnly ? Strings.OcrCodeCopied : Strings.OcrCopied;
        if (result.Incomplete) message = Strings.OcrIncomplete;
        PinHint.Show(string.Format(message, result.Text.Length));
        Log.Info($"Recognized text copied ({result.Text.Length} characters)");
    }
}
