using ScreenShotX.App.Capture;
using ScreenShotX.App.Pin;
using ScreenShotX.Core;

namespace ScreenShotX.App.Tests;

/// <summary>The record of earlier captures on disk (spec 01 §1.8).</summary>
[Collection("Capture")]
public sealed class SnipHistoryTests : IDisposable
{
    private static readonly RectI Screen = new(0, 0, 40, 30), Region = new(5, 6, 20, 10);

    private readonly string _folder = Directory.CreateTempSubdirectory("ssx-snips").FullName;
    private readonly Frame _frame = Frame.Create(Screen);

    public SnipHistoryTests()
    {
        unsafe { new Random(3).NextBytes(new Span<byte>(_frame.Pixels, _frame.Stride * _frame.Height)); }
        SnipHistory.Directory = _folder;
    }

    public void Dispose()
    {
        PinStore.Flush();
        SnipHistory.Directory = null;
        _frame.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void A_record_can_be_looked_at_before_it_is_written()
    {
        using var gate = new ManualResetEventSlim();
        DiskQueue.Enqueue(gate.Wait);
        try
        {
            SnipHistory.Record(_frame, Region, "annotations");
            var newest = SnipHistory.Next(null, older: true)!;
            Assert.Equal(_frame.CopyOpaque(Screen), SnipHistory.Load(newest));
            Assert.Equal("annotations", SnipHistory.LoadAnnotations(newest));
        }
        finally
        {
            gate.Set();
        }
        PinStore.Flush();
        Assert.Equal(["000001.json", "000001.png", "000001.txt"], Directory.GetFiles(_folder).Select(Path.GetFileName).Order());
        Assert.Equal(_frame.CopyOpaque(Screen), SnipHistory.Load(SnipHistory.Next(null, older: true)!));
        Assert.Equal("annotations", SnipHistory.LoadAnnotations(SnipHistory.Next(null, older: true)!));
    }

    [Fact]
    public void A_record_that_could_not_be_written_is_not_offered()
    {
        SnipHistory.Record(_frame, Region);
        PinStore.Flush();
        // A folder where the second record's picture should go.
        Directory.CreateDirectory(Path.Combine(_folder, "000002.png"));
        SnipHistory.Record(_frame, Region);
        PinStore.Flush();
        Assert.Equal(1, SnipHistory.Count);
        Assert.Equal(1, SnipHistory.Next(null, older: true)!.Number);
    }

    [Fact]
    public void Tidying_up_leaves_files_alone_that_are_not_ours()
    {
        SnipHistory.Record(_frame, Region);
        PinStore.Flush();
        string[] others = ["notes.txt", "holiday.png", "000001 copy.png", "data.json", "x.tmp"];
        foreach (string name in others.Append("000007.png")) File.WriteAllText(Path.Combine(_folder, name), "");
        SnipHistory.Directory = _folder;
        Assert.Equal(1, SnipHistory.Count);
        // The picture without a text file is half a record.
        Assert.Equal(others.Concat(["000001.png", "000001.txt"]).Order(StringComparer.Ordinal), Directory.GetFiles(_folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }
}
