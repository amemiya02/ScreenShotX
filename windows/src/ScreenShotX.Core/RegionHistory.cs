using System.Globalization;

namespace ScreenShotX.Core;

/// <summary>
/// The regions of recent successful captures, newest first (spec 01 §1.4, the R key).
/// Stepping through them wraps around.
/// </summary>
public sealed class RegionHistory
{
    /// <summary>The default of the <c>maxHistoryAreas</c> setting (spec 05 §5.5).</summary>
    public const int DefaultCapacity = 8;

    private readonly List<RectI> _regions = new();
    private int _capacity;
    private int _position = -1;

    public RegionHistory(int capacity = DefaultCapacity) => _capacity = Math.Max(1, capacity);

    public IReadOnlyList<RectI> Regions => _regions;

    /// <summary>How many regions are kept. Lowering it drops the oldest ones.</summary>
    public int Capacity
    {
        get => _capacity;
        set
        {
            _capacity = Math.Max(1, value);
            if (_regions.Count > _capacity) _regions.RemoveRange(_capacity, _regions.Count - _capacity);
        }
    }

    /// <summary>Forgets every region.</summary>
    public void Clear()
    {
        _regions.Clear();
        _position = -1;
    }

    /// <summary>Records the region of a successful capture. A region already known moves to the front.</summary>
    public void Add(RectI region)
    {
        if (region.Width <= 0 || region.Height <= 0) return;
        _regions.Remove(region);
        _regions.Insert(0, region);
        if (_regions.Count > _capacity) _regions.RemoveRange(_capacity, _regions.Count - _capacity);
        _position = -1;
    }

    /// <summary>A new capture starts stepping from the newest region again.</summary>
    public void Rewind() => _position = -1;

    /// <summary>
    /// The next older region (or newer, going backward) that lies entirely within bounds, or null
    /// if there is none. The first step forward gives the newest one.
    /// </summary>
    public RectI? Step(bool backward, RectI bounds)
    {
        int count = _regions.Count;
        int pos = _position;
        for (int i = 0; i < count; i++)
        {
            pos = pos < 0
                ? (backward ? count - 1 : 0)
                : ((pos + (backward ? -1 : 1)) % count + count) % count;
            var region = _regions[pos];
            if (region.Intersect(bounds) == region)
            {
                _position = pos;
                return region;
            }
        }
        return null;
    }

    /// <summary>One region per line, "x,y,width,height", newest first.</summary>
    public string ToText() => string.Join("\n", _regions.Select(Line));

    /// <summary>Reads what ToText wrote. Lines that make no sense are skipped.</summary>
    public static RegionHistory FromText(string text, int capacity = DefaultCapacity)
    {
        var history = new RegionHistory(capacity);
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (Parse(line) is { } region && history._regions.Count < history._capacity && !history._regions.Contains(region)) history._regions.Add(region);
        return history;
    }

    /// <summary>A rectangle as "x,y,width,height".</summary>
    public static string Line(RectI r) => string.Create(CultureInfo.InvariantCulture, $"{r.X},{r.Y},{r.Width},{r.Height}");

    /// <summary>The rectangle <see cref="Line"/> wrote, or null when the text is something else or has no area.</summary>
    public static RectI? Parse(string line)
    {
        string[] parts = line.Split(',');
        Span<int> v = stackalloc int[4];
        if (parts.Length != 4) return null;
        for (int i = 0; i < 4; i++)
            if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i])) return null;
        return v[2] > 0 && v[3] > 0 ? new RectI(v[0], v[1], v[2], v[3]) : null;
    }
}
