using System.Reflection;
using ScreenShotX.App.Capture;
using ScreenShotX.App.Pin;
using ScreenShotX.Core;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App.Tests;

/// <summary>A capture in progress, without its windows: what it hands out and what it keeps (spec 01 §1.8, §1.11).</summary>
[Collection("Capture")]
public sealed class CaptureSessionTests : IDisposable
{
    private const int KeyComma = 0x33, KeyPeriod = 0x34;
    private static readonly RectI Screen = new(0, 0, 64, 48), Region = new(4, 4, 40, 30);

    private readonly string _folder = Directory.CreateTempSubdirectory("ssx-capture").FullName;

    public CaptureSessionTests() => SnipHistory.Directory = _folder;

    public void Dispose()
    {
        PinStore.Flush();
        SnipHistory.Directory = null;
        CapturePicture.FailDraws = 0;
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>A capture of a screen filled with one shade of grey.</summary>
    private static CaptureSession Begin(byte shade, RectI? selection) => Begin(new CaptureSession(), shade, selection);

    private static CaptureSession Begin(CaptureSession session, byte shade, RectI? selection)
    {
        var frame = Frame.Create(Screen);
        unsafe { new Span<byte>(frame.Pixels, frame.Stride * frame.Height).Fill(shade); }
        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        typeof(CaptureSession).GetProperty(nameof(CaptureSession.Frame), any)!.SetValue(session, frame);
        object canvas = typeof(CaptureSession).GetMethod("NewCanvas", any)!.Invoke(session, [Screen, false, false])!;
        typeof(CaptureSession).GetField("_canvas", any)!.SetValue(session, canvas);
        if (selection is { } s) session.Model!.Select(s);
        return session;
    }

    private static void Draw(CaptureSession session, int x) =>
        session.Editor!.Document.Add(new Annotation { Id = 0, Kind = AnnotationKind.Mosaic, Points = [new(x, 5), new(x + 10, 15)], Strength = 4 });

    private static byte Shade(CaptureSession session) => session.Frame!.CopyOpaque(Screen)[0];

    [Fact]
    public void A_picture_that_was_not_handed_over_keeps_the_capture_open()
    {
        var session = Begin(80, Region);
        Draw(session, 10);
        var kept = session.Editor!.Document.State;
        void Unchanged()
        {
            Assert.True(session.IsActive);
            Assert.Equal(Region, session.Model!.Selection);
            Assert.Same(kept, session.Editor!.Document.State);
            Assert.Equal(0, SnipHistory.Count);
        }

        Assert.False(session.Deliver((_, _) => false));
        Unchanged();
        Assert.False(session.Deliver((_, _) => throw new IOException("disk full")));
        Unchanged();
        // A mosaic that could not be drawn: the picture without it must not go out.
        CapturePicture.FailDraws = 2;
        bool sent = false;
        Assert.False(session.Deliver((_, _) => sent = true));
        Assert.False(sent);
        Unchanged();

        Assert.True(session.Deliver((pixels, area) =>
        {
            Assert.True(session.IsActive);
            Assert.Equal((Region.Width * Region.Height * 4, Region), (pixels.Length, area));
            return true;
        }));
        Assert.False(session.IsActive);
        Assert.Equal(1, SnipHistory.Count);
    }

    [Fact]
    public void A_key_held_too_long_does_not_leave_the_capture()
    {
        // The press itself has ended the typing in an edit box; what comes here is its repetition.
        var session = Begin(80, Region);
        Draw(session, 10);
        foreach (var key in new[] { VIRTUAL_KEY.VK_ESCAPE, VIRTUAL_KEY.VK_RETURN }) session.OnKeyDown(key, 0, isRepeat: true);
        Assert.True(session.IsActive);
        Assert.Single(session.Editor!.Document.Items);
        session.OnKeyDown(VIRTUAL_KEY.VK_ESCAPE, 0);
        Assert.False(session.IsActive);
    }

    [Fact]
    public void Going_through_the_history_keeps_what_was_drawn_on_each_view()
    {
        foreach (byte shade in (byte[])[10, 20])
        {
            var earlier = Begin(shade, Region);
            Assert.True(earlier.Deliver((_, _) => true));
        }
        var session = Begin(99, new RectI(1, 2, 30, 20));
        Draw(session, 7);
        var live = session.Editor!.Document.State;

        session.OnKeyDown(0, KeyComma);
        Assert.Equal((20, Region), (Shade(session), session.Model!.Selection!.Value));
        Assert.False(session.Editor!.HasContent);
        Draw(session, 12);
        session.Model.Select(new RectI(0, 0, 9, 9));
        var newest = session.Editor.Document.State;

        session.OnKeyDown(0, KeyComma);
        Assert.Equal((10, Region), (Shade(session), session.Model.Selection!.Value));
        // There is none older: nothing changes.
        var oldest = (session.Frame, session.Editor);
        session.OnKeyDown(0, KeyComma);
        Assert.Equal(oldest, (session.Frame, session.Editor));

        session.OnKeyDown(0, KeyPeriod);
        Assert.Equal((20, new RectI(0, 0, 9, 9)), (Shade(session), session.Model.Selection!.Value));
        Assert.Same(newest, session.Editor!.Document.State);
        session.OnKeyDown(0, KeyPeriod);
        Assert.Equal((99, new RectI(1, 2, 30, 20)), (Shade(session), session.Model.Selection!.Value));
        Assert.Same(live, session.Editor!.Document.State);
        // There is none newer than the screen as it is now.
        session.OnKeyDown(0, KeyPeriod);
        Assert.Equal((99, new RectI(1, 2, 30, 20)), (Shade(session), session.Model.Selection!.Value));
        session.Cancel("test");
    }

    [Fact]
    public void With_nothing_to_step_to_the_capture_stays_as_it_is()
    {
        var session = Begin(99, Region);
        Draw(session, 7);
        session.Editor!.SelectTool(AnnotationKind.Pen);
        var before = (session.Frame, session.Editor, session.Editor.Document.State, session.Editor.Tool, session.Model!.Selection);
        session.OnKeyDown(0, KeyComma);
        session.OnKeyDown(0, KeyPeriod);
        Assert.Equal(before, (session.Frame, session.Editor!, session.Editor!.Document.State, session.Editor.Tool, session.Model.Selection));
        session.Cancel("test");
    }

    [Fact]
    public void A_message_about_the_screens_without_a_change_does_not_end_the_capture()
    {
        var session = new CaptureSession();
        session.Prepare();
        Begin(session, 80, Region);
        Draw(session, 10);
        var kept = session.Editor!.Document.State;
        session.Prepare();
        Assert.True(session.IsActive);
        Assert.Same(kept, session.Editor?.Document.State);
        session.Cancel("test");
    }

    [Fact]
    public void The_answer_of_a_dialog_is_not_used_when_its_capture_has_ended()
    {
        var session = new CaptureSession();
        session.Prepare();
        Begin(session, 80, Region);
        string? answer = session.Ask<string>(default, _ =>
        {
            session.Cancel("the tray icon was clicked");
            // No other capture can take its place while the dialog is still there.
            Assert.False(session.StartWhiteboard());
            return "chosen.png";
        });
        Assert.Null(answer);
        Assert.False(session.IsActive);
    }

    [Fact]
    public void Screens_named_anew_or_in_another_order_are_the_same_screens()
    {
        var left = new MonitorInfo(default, new RectI(0, 0, 1920, 1080), 1f, true);
        var right = new MonitorInfo(default, new RectI(1920, 0, 2560, 1440), 1.5f, false);
        Assert.True(CaptureSession.SameScreens([left, right], [right with { Handle = 5 }, left]));
        Assert.False(CaptureSession.SameScreens([left, right], [left]));
        Assert.False(CaptureSession.SameScreens([left, right], [left, left]));
        Assert.False(CaptureSession.SameScreens([left, right], [left, right with { Scale = 1.25f }]));
        Assert.False(CaptureSession.SameScreens([left, right], [left with { IsPrimary = false }, right with { IsPrimary = true }]));
    }
}
