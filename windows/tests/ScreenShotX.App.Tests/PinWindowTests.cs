using System.Runtime.InteropServices;
using ScreenShotX.App.Capture;
using ScreenShotX.App.Pin;
using ScreenShotX.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ScreenShotX.App.Tests;

/// <summary>
/// Pins as windows that never appear: "hide all" is on in the manifest they are restored from.
/// Only what needs no screen, pointer, keyboard or clipboard is tested here; the rest is the self-test's.
/// </summary>
public sealed unsafe class PinWindowTests : IDisposable
{
    private readonly string _path = Directory.CreateTempSubdirectory("ssx-pinwindows").FullName;

    public PinWindowTests()
    {
        PinHint.Enabled = false;
        AppSettings.Replace(new Settings());
        PinWindow.Confirm = _ => throw new InvalidOperationException("Nothing should be asked");
        PinStore.Directory = _path;
    }

    public void Dispose()
    {
        PinWindow.DestroyAll();
        PinStore.Flush();
        PinStore.Directory = null;
        PinWindow.Confirm = null;
        AppSettings.Replace(new Settings());
        Directory.Delete(_path, recursive: true);
    }

    private string In(string name) => Path.Combine(_path, name);

    private PinManifest OnDisk => PinManifest.FromJson(File.ReadAllText(In("manifest.json")));

    private static void Pump()
    {
        while (PInvoke.PeekMessage(out var message, default, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE)) PInvoke.DispatchMessage(in message);
        Thread.Sleep(1);
    }

    private static byte[] Picture(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
            (pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) = ((byte)(i % width * 7), (byte)(i / width * 11), (byte)(i * 3), 255);
        return pixels;
    }

    private PinRecord Stored(int width = 60, int height = 40)
    {
        string id = PinRecord.NewId();
        ImageCodec.Save(In(id + ".png"), Picture(width, height), width, height);
        return new PinRecord { Id = id, ImageFile = id + ".png", Origin = new PointI(100, 100), BaseWidth = width, BaseHeight = height };
    }

    // The next start of the program, with these pins in the folder.
    private static void Start()
    {
        PinStore.Restore();
        for (int i = 0; i < 5000 && PinStore.IsRestoring; i++) Pump();
        Assert.All(PinWindow.Everything, p => Assert.False(PInvoke.IsWindowVisible(p.Handle)));
    }

    private void Start(params PinRecord[] pins)
    {
        SafeFile.WriteText(In("manifest.json"), new PinManifest { AllHidden = true, Pins = [.. pins] }.ToJson());
        Start();
    }

    private PinWindow StartOne(PinRecord? pin = null)
    {
        Start(pin ?? Stored());
        return PinWindow.Everything.Single();
    }

    private static void Press(PinWindow pin, int key, int scan, bool held = false) =>
        PInvoke.SendMessage(pin.Handle, PInvoke.WM_KEYDOWN, (nuint)key, (scan << 16) | 1 | (held ? 1 << 30 : 0));

    // ---- Restoring ----

    [Fact]
    public void One_pin_that_cannot_be_restored_stops_neither_the_others_nor_the_start()
    {
        PinRecord first = Stored(), bad = Stored(), last = Stored();
        SafeFile.WriteText(In(bad.ImageFile), "not a picture");
        Start(first, bad, last);
        Assert.Equal([first.Id, last.Id], PinWindow.Everything.Select(p => p.Id));
        PinWindow.Everything[0].SetZoom(2);
        PinStore.Flush();
        Assert.Contains(OnDisk.Pins, p => p.Id == bad.Id);
        Assert.True(File.Exists(In(bad.ImageFile)));
    }

    [Fact]
    public void The_groups_are_known_at_once_and_nothing_is_lost_while_pictures_are_still_loading()
    {
        PinRecord[] pins = [.. Enumerable.Range(0, 6).Select(i => Stored() with { Group = i % 2 == 0 ? "Work" : "Default" })];
        SafeFile.WriteText(In("manifest.json"), new PinManifest { AllHidden = true, CurrentGroup = "Work", Pins = [.. pins] }.ToJson());
        PinStore.Restore();
        Assert.Equal("Work", PinWindow.CurrentGroup);
        Assert.Equal(["Default", "Work"], PinWindow.GroupNames.Order());
        // An exit in the middle.
        PinWindow.RenameGroup("Work", "Job");
        PinWindow.ShutDown();
        Assert.Equal(pins.Select(p => p.Id), OnDisk.Pins.Select(p => p.Id));
        Assert.Equal(["Job", "Default", "Job", "Default", "Job", "Default"], OnDisk.Pins.Select(p => p.Group));
    }

    [Fact]
    public void A_turned_record_gets_a_turned_picture_under_a_new_name()
    {
        var pin = StartOne(Stored() with { QuarterTurns = 1, FlippedHorizontally = true });
        PinStore.Flush();
        int width = 60, height = 40;
        byte[] turned = ImageOps.Orient(Picture(60, 40), ref width, ref height, 1, true, false);
        Assert.Equal((40, 60), pin.ImagePixels);
        Assert.Equal(turned, pin.Pixels);
        var record = OnDisk.Pins.Single();
        Assert.Equal((0, false, 40, 60), (record.QuarterTurns, record.FlippedHorizontally, record.BaseWidth, record.BaseHeight));
        Assert.Equal(turned, ImageCodec.Load(In(record.ImageFile), out _, out _));
        Assert.False(File.Exists(In(pin.Id + ".png")));
    }

    [Fact]
    public void An_animation_is_not_lost_while_its_file_is_in_use()
    {
        string id = PinRecord.NewId();
        SafeFile.WriteBytes(In(id + ".gif"), SampleGif.TwoFrames());
        var record = Stored(40, 30) with { AnimationFile = id + ".gif", QuarterTurns = 1 };
        using (new FileStream(In(id + ".gif"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Start(record);
        Assert.Empty(PinWindow.Everything);
        PinStore.Flush();
        Start();
        var pin = PinWindow.Everything.Single();
        Assert.True(pin.IsAnimated);
        Assert.Equal((30, 40), pin.ImagePixels);
        Assert.Equal((1, id + ".gif", record.ImageFile), (pin.ToRecord().QuarterTurns, pin.ToRecord().AnimationFile, pin.ToRecord().ImageFile));
    }

    // ---- Saving ----

    [Fact]
    public void Many_changes_in_a_row_are_one_write_a_moment_later()
    {
        var pin = StartOne();
        PinStore.Flush();
        string before = File.ReadAllText(In("manifest.json"));
        for (int i = 0; i < 20; i++) pin.SetZoom(1 + i / 10.0);
        Assert.Equal(before, File.ReadAllText(In("manifest.json")));
        for (int i = 0; i < 1000 && File.ReadAllText(In("manifest.json")) == before; i++) Pump();
        Assert.Equal(2.9, OnDisk.Pins.Single().Zoom);
    }

    [Fact]
    public void A_changed_picture_has_a_new_file_and_a_destroyed_pin_none()
    {
        var pin = StartOne();
        pin.Transform(ImageOps.Grayscale(pin.Pixels), 60, 40);
        PinStore.Flush();
        string file = OnDisk.Pins.Single().ImageFile;
        Assert.NotEqual(pin.Id + ".png", file);
        Assert.Equal(pin.Pixels, ImageCodec.Load(In(file), out _, out _));
        Assert.Equal([In(file)], Directory.GetFiles(_path, "*.png"));
        pin.Destroy();
        PinStore.Flush();
        Assert.Equal([In("manifest.json")], Directory.GetFiles(_path));
    }

    [Fact]
    public void Exiting_writes_every_open_pin_in_its_order()
    {
        PinRecord[] pins = [Stored(), Stored(), Stored()];
        Start(pins);
        PinWindow.Everything[1].SetZoom(3);
        PinWindow.ShutDown();
        Assert.Empty(PinWindow.Everything);
        Pump();
        PinStore.Flush();
        Assert.Equal(pins.Select(p => p.Id), OnDisk.Pins.Select(p => p.Id));
        Assert.Equal([1, 3, 1], OnDisk.Pins.Select(p => p.Zoom));
    }

    [Fact]
    public void Clearing_the_group_also_destroys_a_pin_that_could_not_be_shown()
    {
        PinRecord good = Stored(), bad = Stored(), elsewhere = Stored() with { Group = "Other" };
        SafeFile.WriteText(In(bad.ImageFile), "not a picture");
        Start(good, bad, elsewhere);
        Assert.Equal(2, PinWindow.CountToLose(PinWindow.CurrentGroup));
        PinWindow.ClearCurrentGroup();
        PinStore.Flush();
        Assert.Equal([elsewhere.Id], OnDisk.Pins.Select(p => p.Id));
        Assert.Equal([In(elsewhere.ImageFile)], Directory.GetFiles(_path, "*.png"));
    }

    // ---- Closing and keys ----

    [Fact]
    public void The_systems_close_command_closes_a_pin_like_any_other_close()
    {
        var pin = StartOne();
        PInvoke.SendMessage(pin.Handle, PInvoke.WM_CLOSE, default, default);
        Assert.Empty(PinWindow.Everything);
        Assert.Equal(1, PinWindow.ClosedCount);
        Assert.False(pin.Handle.IsNull);
    }

    [Fact]
    public void A_held_key_acts_once_unless_it_moves_or_scales()
    {
        var pin = StartOne();
        Press(pin, 0x31, 0x02);
        for (int i = 0; i < 4; i++) Press(pin, 0x31, 0x02, held: true);
        Assert.Equal((40, 60), pin.ImagePixels);

        int x = pin.ImageOrigin.X;
        Press(pin, 0x27, 0x4D);
        for (int i = 0; i < 4; i++) Press(pin, 0x27, 0x4D, held: true);
        Assert.Equal(x + 5, pin.ImageOrigin.X);

        // Esc held since another pin was closed by it.
        Press(pin, 0x1B, 0x01, held: true);
        Assert.Single(PinWindow.Everything);
        Press(pin, 0x1B, 0x01);
        Assert.Empty(PinWindow.Everything);
    }

    [Theory]
    [InlineData(1, 1, false, false)]
    [InlineData(0, 1, false, false)]
    [InlineData(1, 2, false, true)]
    [InlineData(3, 3, false, false)]
    [InlineData(3, 4, false, true)]
    [InlineData(5, 1, true, false)]
    [InlineData(5, 2, true, true)]
    public void Closing_asks_only_when_pins_would_be_lost_and_destroying_when_there_are_several(int kept, int pins, bool destroy, bool asks)
    {
        AppSettings.Current.MaxRecoverableClosedPins = kept;
        Start([.. Enumerable.Range(0, pins).Select(_ => Stored())]);
        foreach (var pin in PinWindow.Everything) PinWindow.ToggleSelected(pin);
        int questions = 0;
        bool answer = false;
        PinWindow.Confirm = _ => { questions++; return answer; };
        void PressEscape() => PinWindow.Everything[0].HandleKey(Windows.Win32.UI.Input.KeyboardAndMouse.VIRTUAL_KEY.VK_ESCAPE, 1, ctrl: false, shift: destroy);

        PressEscape();
        Assert.Equal((asks ? 1 : 0, asks ? pins : 0), (questions, PinWindow.Everything.Count));
        if (!asks) return;
        answer = true;
        PressEscape();
        Assert.Empty(PinWindow.Everything);
        Assert.Equal(destroy ? 0 : kept, PinWindow.ClosedCount);
    }

    // ---- Zoom and opacity ----

    [Fact]
    public void Zooming_out_of_a_thumbnail_keeps_the_point_under_the_pointer()
    {
        var pin = StartOne(Stored(600, 400));
        var origin = pin.ImageOrigin;
        int margin = pin.FrameMargin;
        pin.SetThumbnail(true, new PointI(400 + margin, 300 + margin));
        var small = pin.WindowBounds;
        // The middle of the thumbnail shows (400, 300) of the picture.
        pin.SetZoom(2, new PointI(small.Width / 2, small.Height / 2));
        Assert.False(pin.IsThumbnail);
        Assert.Equal(origin.X + 400 - 800, pin.ImageOrigin.X, 1.0);
        Assert.Equal(origin.Y + 300 - 600, pin.ImageOrigin.Y, 1.0);
    }

    [Fact]
    public void Choosing_the_zoom_a_thumbnail_has_already_leaves_thumbnail_mode()
    {
        var pin = StartOne(Stored(600, 400));
        var bounds = pin.WindowBounds;
        pin.SetThumbnail(true, null);
        pin.SetZoom(1);
        Assert.False(pin.IsThumbnail);
        Assert.Equal(bounds, pin.WindowBounds);
    }

    [Fact]
    public void A_zoom_the_system_could_not_draw_is_limited()
    {
        // Long and thin: too wide for a window, and still few pixels to draw here.
        var pin = StartOne(Stored(8000, 10));
        pin.SetZoom(PinRecord.MaxZoom);
        Assert.InRange(pin.Zoom, 1, PinRecord.MaxZoom - 1);
        Assert.InRange(pin.WindowBounds.Width, 8000, PinRecord.MaxSide + 200);
    }

    [Fact]
    public void The_smallest_steps_of_a_touchpad_add_up_to_an_opacity()
    {
        var pin = StartOne();
        // A notch of the wheel in 60 parts, two units each, with the opacity a tenth per notch.
        for (int i = 0; i < 60; i++) pin.SetOpacity(pin.Opacity - 0.1 / 60);
        Assert.Equal(0.90, pin.Opacity, 0.001);
    }

    [Fact]
    public void Only_a_reset_right_after_a_reset_goes_back()
    {
        var pin = StartOne();
        void Reset() => PInvoke.SendMessage(pin.Handle, PInvoke.WM_MBUTTONUP, default, default);
        pin.SetZoom(2);
        Reset();
        Assert.Equal(1, pin.Zoom);
        Reset();
        Assert.Equal(2, pin.Zoom);
        Reset();
        pin.SetZoom(1.5);
        pin.SetZoom(1);
        Reset();
        Assert.Equal(1, pin.Zoom);
    }

    // ---- What comes in ----

    [Fact]
    public void Many_files_at_once_are_asked_about_before_any_is_read()
    {
        var asked = new List<string>();
        PinWindow.Confirm = question => { asked.Add(question); return false; };
        var files = Enumerable.Range(0, 11).Select(i => In($"photo {i}.png")).ToArray();
        PinWindow.CreateFromFiles(files);
        Assert.Contains("11", Assert.Single(asked));

        var pin = StartOne();
        pin.Drop(OfferedContent.Nothing with { Files = files }, keepOriginal: false);
        Pump();
        Assert.Equal(2, asked.Count);
        Assert.Equal((60, 40), pin.ImagePixels);
    }

    [Fact]
    public void A_dropped_picture_replaces_the_content_and_another_file_is_refused_with_a_word()
    {
        var pin = StartOne();
        ImageCodec.Save(In("dropped.jpg"), Picture(30, 20), 30, 20);
        SafeFile.WriteText(In("note.txt"), "a note");
        pin.Drop(OfferedContent.Nothing with { Files = [In("note.txt")] }, keepOriginal: false);
        Pump();
        Assert.Equal((60, 40), pin.ImagePixels);
        Assert.Equal(Strings.HintNotAnImage, PinHint.LastText);
        pin.Drop(OfferedContent.Nothing with { Files = [In("note.txt"), In("dropped.jpg")] }, keepOriginal: false);
        Pump();
        Assert.Equal((30, 20), pin.ImagePixels);
    }

    [Fact]
    public void A_dropped_file_may_be_gone_as_soon_as_the_drop_is_over()
    {
        // An archive program unpacks what is dragged out of it to a file it deletes afterwards.
        var pin = StartOne();
        ImageCodec.Save(In("unpacked.png"), Picture(30, 20), 30, 20);
        pin.Drop(OfferedContent.Nothing with { Files = [In("unpacked.png")] }, keepOriginal: false);
        File.Delete(In("unpacked.png"));
        Pump();
        Assert.Equal((30, 20), pin.ImagePixels);
    }

    [Fact]
    public void A_text_too_long_for_one_picture_is_cut_with_a_word_about_it()
    {
        const string line = "A line of text\n";
        var fits = PinContent.FromText(line, 1f)!;
        Assert.NotEqual(Strings.HintTextCut, PinHint.LastText);
        string text = string.Concat(Enumerable.Repeat(line, 400_000));
        var plain = PinContent.FromText(text, 1f)!;
        Assert.Equal(Strings.HintTextCut, PinHint.LastText);
        Assert.InRange(plain.Height, TextImage.MaxHeight, TextImage.MaxHeight + 60);
        Assert.Equal(text, plain.SourceText);
        Assert.Equal(fits.Width, plain.Width);
        PinHint.Show("");
        var rich = PinContent.FromHtml("<b>" + text.Replace("\n", "<br>") + "</b>", null, 1f)!;
        Assert.Equal(Strings.HintTextCut, PinHint.LastText);
        Assert.InRange(rich.Height, TextImage.MaxHeight, TextImage.MaxHeight + 60);
    }

    private static int Count(PinContent picture, int fromRow, Func<byte, byte, byte, bool> isRedGreenBlue)
    {
        int count = 0;
        for (int i = fromRow * picture.Width * 4; i < picture.Pixels.Length; i += 4)
            if (isRedGreenBlue(picture.Pixels[i + 2], picture.Pixels[i + 1], picture.Pixels[i])) count++;
        return count;
    }

    [Theory]
    [InlineData(3)]
    [InlineData(200)]
    public void Marked_text_keeps_its_background_to_the_last_line(int lines)
    {
        string marked = string.Join("<br>", Enumerable.Repeat("marked", lines));
        var picture = PinContent.FromHtml($"<p>first</p><span style=\"background-color:#ffff00\">{marked}</span>", null, 1f)!;
        Assert.InRange(Count(picture, picture.Height - 40, (r, g, b) => (r, g, b) == (255, 255, 0)), 50, int.MaxValue);
    }

    [Fact]
    public void Emoji_are_pinned_in_colour()
    {
        var picture = PinContent.FromText("\U0001F600", 2f)!;
        Assert.InRange(Count(picture, 0, (r, g, b) => r > 220 && g > 150 && b < 110), 100, int.MaxValue);
    }

    // ---- Drawing ----

    private static uint[] Draw(PinWindow pin, out int width)
    {
        var bounds = pin.WindowBounds;
        using var surface = Frame.Create(new RectI(0, 0, bounds.Width, bounds.Height));
        pin.DrawInto(surface);
        width = bounds.Width;
        return MemoryMarshal.Cast<byte, uint>(surface.Span).ToArray();
    }

    [Fact]
    public void An_opaque_pin_without_a_shadow_has_its_grey_frame_and_its_exact_pixels()
    {
        var pin = StartOne(Stored() with { Shadow = false });
        var drawn = Draw(pin, out int stride);
        var picture = MemoryMarshal.Cast<byte, uint>(Picture(60, 40)).ToArray();
        int margin = pin.FrameMargin;
        for (int y = 0; y < drawn.Length / stride; y++)
            for (int x = 0; x < stride; x++)
            {
                bool inside = x >= margin && x < margin + 60 && y >= margin && y < margin + 40;
                Assert.Equal(inside ? picture[(y - margin) * 60 + x - margin] : 0xFF8A8A8A, drawn[y * stride + x]);
            }
    }

    [Fact]
    public void A_resting_pin_has_a_shadow_unless_its_picture_is_a_cut_out()
    {
        // The dark pixels of the band around the picture, in the middle of each side.
        static int[] Band(PinWindow pin)
        {
            var drawn = Draw(pin, out int stride);
            int margin = pin.FrameMargin, rows = drawn.Length / stride;
            return [.. new[] { (stride / 2, margin - 1), (stride / 2, rows - margin), (margin - 1, rows / 2), (stride - margin, rows / 2) }
                .Select(at => (int)(drawn[at.Item2 * stride + at.Item1] >> 24))];
        }
        Assert.All(Band(StartOne()), alpha => Assert.InRange(alpha, 10, 200));
        PinWindow.DestroyAll();

        var record = Stored();
        var cutOut = Picture(60, 40);
        cutOut[3] = 0;
        ImageCodec.Save(In(record.ImageFile), cutOut, 60, 40, keepAlpha: true);
        Assert.All(Band(StartOne(record)), alpha => Assert.InRange(alpha, 0, 1));
    }

    [Fact]
    public void A_thumbnail_shows_its_part_of_an_enlarged_picture_the_right_way_up()
    {
        AppSettings.Current.ThumbnailSize = 40;
        var pin = StartOne(Stored(200, 160) with { Zoom = 2, Shadow = false, SmoothScaling = false });
        int margin = pin.FrameMargin;
        pin.SetThumbnail(true, new PointI(300 + margin, 80 + margin));
        var drawn = Draw(pin, out int stride);
        var picture = MemoryMarshal.Cast<byte, uint>(Picture(200, 160)).ToArray();
        int side = stride - margin * 2, left = (300 - side / 2) / 2, top = (80 - side / 2) / 2;
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                Assert.Equal(picture[(top + y / 2) * 200 + left + x / 2], drawn[(y + margin) * stride + x + margin]);
    }

    [Theory]
    [InlineData(1.5)]
    [InlineData(0.4)]
    public void A_smoothly_scaled_picture_looks_as_the_system_scales_a_bitmap(double zoom)
    {
        var pin = StartOne(Stored(200, 160) with { Zoom = zoom, Shadow = false });
        var drawn = Draw(pin, out int stride);
        int margin = pin.FrameMargin, width = stride - margin * 2, height = drawn.Length / stride - margin * 2;

        using var source = Frame.Create(new RectI(0, 0, 200, 160));
        source.Draw(Picture(200, 160), source.Bounds);
        using var target = Frame.Create(new RectI(0, 0, width, height));
        PInvoke.SetStretchBltMode(target.DC, Windows.Win32.Graphics.Gdi.STRETCH_BLT_MODE.HALFTONE);
        PInvoke.SetBrushOrgEx(target.DC, 0, 0, null);
        Assert.True(StretchBlt((nint)target.DC.Value, 0, 0, width, height, (nint)source.DC.Value, 0, 0, 200, 160, 0x00CC0020));
        var expected = MemoryMarshal.Cast<byte, uint>(target.Span);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                Assert.Equal(expected[y * width + x] | 0xFF000000, drawn[(y + margin) * stride + x + margin]);
    }

    [DllImport("gdi32.dll")]
    private static extern bool StretchBlt(nint target, int x, int y, int width, int height, nint source, int fromX, int fromY, int fromWidth, int fromHeight, uint operation);
}
