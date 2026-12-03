namespace ScreenShotX.App.Capture;

/// <summary>
/// Sizes of the capture UI, following spec 01 §1.13. Colours, radii and type are in Theme.
/// Lengths with a Dip suffix are multiplied by the scale factor of the monitor they are drawn on.
/// </summary>
internal static class OverlayStyle
{
    public const uint HandleOutlineRgb = 0xFFFFFF;
    public const float DimAlpha = 0.55f;

    public const float BorderDip = 3f;
    public const float HandleDip = 8f;
    /// <summary>The accent ring round the white middle of a handle.</summary>
    public const float HandleRingDip = 1.5f;

    /// <summary>How close the pointer must be to an edge or corner to grab it.</summary>
    public const float GrabDip = 6f;

    /// <summary>Handles are hidden when the selection is narrower or shorter than this (spec 01 §1.4).</summary>
    public const float HandleHideThresholdDip = 80f;

    public const float LabelFontDip = 12f;
    public const float LabelPadXDip = 8f;
    public const float LabelPadYDip = 4f;
    public const float LabelGapDip = 6f;

    // Magnifier: 25 x 17 source pixels, each shown 7 x 7, offset from the pointer.
    public const int MagnifierColumns = 25;
    public const int MagnifierRows = 17;
    public const float MagnifierCellDip = 7f;
    public const float MagnifierOffsetXDip = 9f;
    public const float MagnifierOffsetYDip = 21f;
    public const float MagnifierCrossAlpha = 0.35f;
    public const float MagnifierFontDip = 12f;
    public const float MagnifierInfoHeightDip = 54f;

    // Key hints: one row per hint, the keys as key caps on the left (spec 01 §1.4).
    public const float TipFontDip = 12f;
    public const float TipPadDip = 12f;
    public const float TipKeyPadDip = 6f;
    public const float TipRowGapDip = 4f;
    public const float TipColumnGapDip = 12f;
    public const float TipMarginDip = 12f;

    // The short notice near the top of the screen.
    public const float NoticeFontDip = 14f;

    public const float CrossLineAlpha = 0.85f;

    public static int Px(float dip, float scale) => Math.Max(1, (int)MathF.Round(dip * scale));
}
