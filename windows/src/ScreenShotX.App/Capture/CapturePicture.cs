using Windows.Win32.Graphics.Direct2D;

namespace ScreenShotX.App.Capture;

/// <summary>The picture a capture hands out: the selected part of the frozen screen with the annotations in it.</summary>
internal static unsafe class CapturePicture
{
    /// <summary>Set by the tests: how many attempts at drawing the annotations fail.</summary>
    internal static int FailDraws { get; set; }

    /// <summary>
    /// The picture as top-down opaque BGRA. Throws when the annotations cannot be drawn: without
    /// them it would show what a mosaic was put there to hide.
    /// </summary>
    public static byte[] Compose(Frame frame, RectI selection, IReadOnlyCollection<Annotation> annotations)
    {
        if (annotations.Count == 0) return frame.CopyOpaque(selection);
        using var canvas = Frame.Create(selection);
        // The processor draws what the graphics card could not.
        if (!TryDraw(canvas, frame, annotations, D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_DEFAULT) &&
            !TryDraw(canvas, frame, annotations, D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_SOFTWARE))
            throw new InvalidOperationException("The annotations could not be drawn into the picture");
        return canvas.CopyOpaque(selection);
    }

    private static bool TryDraw(Frame canvas, Frame frame, IReadOnlyCollection<Annotation> annotations, D2D1_RENDER_TARGET_TYPE type)
    {
        if (FailDraws > 0)
        {
            FailDraws--;
            return false;
        }
        var selection = canvas.Bounds;
        ID2D1DCRenderTarget* target = null;
        try
        {
            if (!PInvoke.BitBlt(canvas.DC, 0, 0, selection.Width, selection.Height, frame.DC,
                    selection.Left - frame.Bounds.Left, selection.Top - frame.Bounds.Top, ROP_CODE.SRCCOPY)) return false;
            var props = Graphics.OpaqueTarget(type);
            Graphics.D2D->CreateDCRenderTarget(&props, &target);
            var area = new RECT { right = selection.Width, bottom = selection.Height };
            target->BindDC(canvas.DC, &area);
            target->BeginDraw();
            using (var renderer = new AnnotationRenderer((ID2D1RenderTarget*)target, frame, new PointI(selection.Left, selection.Top)))
                renderer.Draw(annotations, selection);
            var hr = target->EndDraw();
            PInvoke.GdiFlush();
            if (hr.Failed) Log.Warn($"Drawing annotations into the picture failed 0x{hr.Value:X8}");
            return hr.Succeeded;
        }
        catch (Exception ex)
        {
            Log.Error("Drawing annotations into the picture failed", ex);
            return false;
        }
        finally
        {
            if (target is not null) target->Release();
        }
    }
}
