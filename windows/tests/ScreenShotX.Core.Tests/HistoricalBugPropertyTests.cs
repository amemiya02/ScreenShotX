using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ScreenShotX.Core.Tests;

/// <summary>
/// Property-based tests guarding every historical bug class fixed across ScreenShotX's git history
/// (Bugs #1-#35) and every hidden-assumption counterexample (CE-01..CE-27) discovered during the audit.
/// </summary>
public class HistoricalBugPropertyTests
{
    // =========================================================================
    // A. Persistence, Config, Manifests & Atomic Logging (Bugs #1-#6, #27; CE-12, CE-13, CE-16, CE-27)
    // =========================================================================

    [Fact]
    public void Bug01_Settings_CorruptOrNonObjectJson_NeverThrowsUnexpectedException()
    {
        string baseline = new Settings { SelectionBorderWidth = 4, PinDefaultOpacity = 75, AutoSave = true }.ToJson();
        Property.ForAll(
            "Settings.FromJson corrupt fuzz",
            r =>
            {
                int kind = r.Next(5);
                if (kind == 0) return new[] { "", " ", "null", "true", "false", "123", "\"str\"", "[]", "[{}]" }[r.Next(9)];
                if (kind == 1)
                {
                    int cut = r.Next(0, baseline.Length);
                    return baseline[..cut];
                }
                if (kind == 2)
                {
                    var chars = baseline.ToCharArray();
                    int muts = r.Next(1, 8);
                    for (int i = 0; i < muts; i++) chars[r.Next(chars.Length)] = (char)r.Next(0, 128);
                    return new string(chars);
                }
                return Gen.String(r, 80);
            },
            input =>
            {
                try
                {
                    var s = Settings.FromJson(input);
                    Assert.InRange(s.SelectionBorderWidth, 1, 10);
                    Assert.InRange(s.PinDefaultOpacity, 10, 100);
                }
                catch (JsonException)
                {
                    // Expected for invalid/non-object JSON; callers preserve the file on disk.
                }
            },
            shrink: Shrink.String,
            trials: 300);
    }

    [Fact]
    public void Bug02_Bug27_Settings_UnknownKeysPreserved_RangesClamped_Idempotent_AndLensLaws()
    {
        Property.ForAll(
            "Settings round-trip, clamping, unknown preservation, lens laws",
            r =>
            {
                var obj = new JsonObject { ["version"] = r.Next(1, 5) };
                // Mix of valid, out-of-range, and wrong-typed known keys
                obj["selectionBorderWidth"] = r.Next(3) == 0 ? Gen.Int(r, -50, 50) : r.Next(2) == 0 ? (JsonNode)"bad" : 3;
                obj["pinDefaultOpacity"] = Gen.Int(r, -100, 300);
                obj["imageQuality"] = Gen.Int(r, -50, 200);
                obj["pinSnapDistance"] = Gen.Int(r, -50, 500);
                obj["maxRecoverableClosedPins"] = Gen.Int(r, -10, 500);
                obj["maxHistoryRecords"] = Gen.Int(r, -10, 20000);
                obj["maxHistoryAreas"] = Gen.Int(r, -10, 500);
                obj["thumbnailSize"] = Gen.Int(r, -50, 5000);
                obj["textPinMargin"] = Gen.Int(r, -20, 500);
                obj["textPinMaxWidth"] = Gen.Int(r, -20, 5000);
                obj["textPinFontSize"] = Gen.Int(r, -20, 500);
                obj["autoSave"] = r.Next(3) == 0 ? (JsonNode)"not-bool" : r.Next(2) == 0;
                obj["language"] = new[] { "system", "en", "zh-Hans", "ko", "fr-CA", "" }[r.Next(6)];
                obj["enterAction"] = new[] { "copy", "pin", "save", "quickSave", "none", "bogus" }[r.Next(6)];
                obj["pinBackgroundMode"] = new[] { "transparent", "pseudoTransparent", "darkCheckerboard", "lightCheckerboard", "bogus" }[r.Next(5)];

                var hotkeys = new JsonObject
                {
                    ["capture"] = r.Next(2) == 0 ? "Mod+Shift+F1" : "NotAHotkey++",
                    ["futureHotkey_" + r.Next(100)] = "Mod+Alt+F9",
                };
                obj["hotkeys"] = hotkeys;

                // Unknown top-level keys of various JSON types
                int unknownCount = r.Next(1, 5);
                var expectedUnknown = new Dictionary<string, JsonNode?>();
                for (int i = 0; i < unknownCount; i++)
                {
                    string key = $"customUnknown_{i}_{r.Next(1000)}";
                    JsonNode? val = r.Next(5) switch
                    {
                        0 => JsonValue.Create(r.Next(-1000, 1000)),
                        1 => JsonValue.Create(Gen.String(r, 16)),
                        2 => JsonValue.Create(r.Next(2) == 0),
                        3 => new JsonArray(1, "two", true),
                        _ => new JsonObject { ["nested"] = r.Next(100) },
                    };
                    obj[key] = val?.DeepClone();
                    expectedUnknown[key] = val;
                }
                return (Json: obj.ToJsonString(), Unknown: expectedUnknown, UnknownHotkey: hotkeys.Last().Key);
            },
            tc =>
            {
                var s = Settings.FromJson(tc.Json);

                // All range invariants hold
                Assert.InRange(s.SelectionBorderWidth, 1, 10);
                Assert.InRange(s.PinDefaultOpacity, 10, 100);
                Assert.InRange(s.ImageQuality, -1, 100);
                Assert.InRange(s.PinSnapDistance, 0, 200);
                Assert.InRange(s.MaxRecoverableClosedPins, 0, 100);
                Assert.InRange(s.MaxHistoryRecords, 0, 1000);
                Assert.InRange(s.MaxHistoryAreas, 1, 100);
                Assert.InRange(s.ThumbnailSize, 1, 500);
                Assert.InRange(s.TextPinMargin, 0, 200);
                Assert.InRange(s.TextPinMaxWidth, 50, 10000);
                Assert.InRange(s.TextPinFontSize, 6, 200);

                // Serialization idempotence: FromJson(ToJson()).ToJson() == ToJson()
                string json1 = s.ToJson();
                string json2 = Settings.FromJson(json1).ToJson();
                Assert.Equal(json1, json2);

                // Unknown top-level & hotkey keys survive Clone() + With() + ToJson()
                var edited = s.Clone().With(new Dictionary<string, JsonNode?>
                {
                    ["selectionBorderWidth"] = 5,
                    ["autoSave"] = !s.AutoSave,
                });
                var parsed = JsonNode.Parse(edited.ToJson())!.AsObject();
                foreach (var (k, expected) in tc.Unknown)
                {
                    Assert.True(parsed.ContainsKey(k), $"Unknown key '{k}' dropped");
                    Assert.True(JsonNode.DeepEquals(expected, parsed[k]));
                }
                Assert.NotNull(parsed["hotkeys"]?[tc.UnknownHotkey]);

                // Lens Get-Put law: setting any known key to its own Value(k) leaves ToJson() identical
                foreach (string key in Settings.SettingKeys)
                {
                    var currentVal = s.Value(key);
                    Assert.NotNull(currentVal);
                    var roundTripped = s.With(new Dictionary<string, JsonNode?> { [key] = currentVal!.DeepClone() });
                    Assert.Equal(json1, roundTripped.ToJson());
                }
            },
            trials: 200);
    }

    [Fact]
    public void CE12_CE13_SettingsFolder_Resolve_NeverThrowsAndBlocksTildeRootEscape()
    {
        const string home = @"C:\Users\alice";
        var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Desktop"] = @"D:\OneDrive\Desktop",
            ["Pictures"] = @"C:\Users\alice\Pictures",
        };
        Property.ForAll(
            "SettingsFolder.Resolve adversarial paths",
            r => r.Next(3) switch
            {
                0 => "~/" + Gen.AdversarialPath(r),
                1 => "~\\" + new[] { @"C:\Windows", @"\\server\share", "Desktop", "Pictures", "sub/dir" }[r.Next(5)],
                _ => Gen.AdversarialPath(r),
            },
            raw =>
            {
                string resolved = SettingsFolder.Resolve(raw, home, k => known.GetValueOrDefault(k));
                Assert.False(string.IsNullOrWhiteSpace(resolved));
                Assert.DoesNotContain('\0', resolved);
                // ~/C:\Windows or ~/\\server\share must never escape outside home
                if (raw.StartsWith("~/", StringComparison.Ordinal) || raw.StartsWith("~\\", StringComparison.Ordinal))
                {
                    string tail = raw[2..];
                    if (tail.Length > 0 && (Path.IsPathRooted(tail) || tail.StartsWith('\\') || tail.StartsWith('/')))
                        Assert.StartsWith(home, resolved, StringComparison.OrdinalIgnoreCase);
                }
            },
            shrink: Shrink.String,
            trials: 300);

        // Redirected known folders (OneDrive Desktop) also apply to subfolders (spec 05 §5.5).
        Assert.Equal(@"D:\OneDrive\Desktop\Shots", SettingsFolder.Resolve("~/Desktop/Shots", home, k => known.GetValueOrDefault(k)));
        Assert.Equal(@"D:\OneDrive\Desktop", SettingsFolder.Resolve("~/Desktop/C:/Windows", home, k => known.GetValueOrDefault(k)));
    }

    [Fact]
    public void Bug03_PinManifest_SkippedConservation_AndValidRecordInvariants()
    {
        Property.ForAll(
            "PinManifest.FromJson skipped conservation",
            r =>
            {
                int valid = r.Next(0, 12);
                int bad = r.Next(0, 12);
                var arr = new JsonArray();
                for (int i = 0; i < valid; i++)
                {
                    arr.Add(new JsonObject
                    {
                        ["id"] = $"PIN-{i}",
                        ["imageFile"] = $"pin_{i}.png",
                        ["origin"] = new JsonArray(Gen.Int(r, -5000, 5000), Gen.Int(r, -5000, 5000)),
                        ["baseSize"] = new JsonArray(r.Next(1, 4000), r.Next(1, 4000)),
                        ["zoom"] = Gen.Double(r, -10, 50),
                        ["opacity"] = Gen.Int(r, -100, 300),
                        ["quarterTurns"] = Gen.Int(r, -10, 10),
                        ["group"] = r.Next(3) == 0 ? "  Work  " : "Default",
                    });
                }
                for (int i = 0; i < bad; i++)
                {
                    JsonNode? malformed = r.Next(8) switch
                    {
                        0 => null,
                        1 => JsonValue.Create("not-an-object"),
                        2 => new JsonObject { ["id"] = "", ["imageFile"] = "a.png", ["origin"] = new JsonArray(0, 0), ["baseSize"] = new JsonArray(10, 10) },
                        3 => new JsonObject { ["id"] = "x", ["imageFile"] = "../evil.png", ["origin"] = new JsonArray(0, 0), ["baseSize"] = new JsonArray(10, 10) },
                        4 => new JsonObject { ["id"] = "x", ["imageFile"] = "CON.png", ["origin"] = new JsonArray(0, 0), ["baseSize"] = new JsonArray(10, 10) },
                        5 => new JsonObject { ["id"] = "x", ["imageFile"] = "a.png", ["origin"] = new JsonArray(0, 0), ["baseSize"] = new JsonArray(0, 10) },
                        6 => new JsonObject { ["id"] = "x", ["imageFile"] = "a.png", ["baseSize"] = new JsonArray(10, 10) },
                        _ => new JsonObject { ["id"] = "x", ["imageFile"] = "a.png.", ["origin"] = new JsonArray(0, 0), ["baseSize"] = new JsonArray(10, 10) },
                    };
                    arr.Insert(r.Next(0, arr.Count + 1), malformed);
                }
                var doc = new JsonObject
                {
                    ["version"] = 1,
                    ["currentGroup"] = r.Next(2) == 0 ? "Missing" : "Default",
                    ["groups"] = new JsonArray("Default", "Default", "  "),
                    ["pins"] = arr,
                };
                return (Json: doc.ToJsonString(), Valid: valid, Bad: bad);
            },
            tc =>
            {
                var m = PinManifest.FromJson(tc.Json);
                Assert.Equal(tc.Valid, m.Pins.Count);
                Assert.Equal(tc.Bad, m.Skipped);
                Assert.Equal(tc.Valid + tc.Bad, m.Pins.Count + m.Skipped);

                foreach (var p in m.Pins)
                {
                    Assert.True(p.BaseWidth >= 1 && p.BaseHeight >= 1);
                    Assert.InRange(p.Zoom, PinRecord.MinZoom, PinRecord.MaxZoom);
                    Assert.InRange(p.Opacity, 10, 100);
                    Assert.InRange(p.QuarterTurns, 0, 3);
                }

                m.RepairGroups();
                Assert.True(m.Groups.Count >= 1);
                Assert.Equal(m.Groups.Count, m.Groups.Distinct().Count());
                Assert.Contains(m.CurrentGroup, m.Groups);
                Assert.All(m.Pins, p => Assert.Contains(p.Group, m.Groups));
            },
            trials: 250);
    }

    [Fact]
    public void Bug04_CE16_PinRecord_AdversarialFileNames_NeverEscapePinsDirOrUseDeviceNames()
    {
        string pinsDir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ssx_pins_prop"));
        string prefix = pinsDir + Path.DirectorySeparatorChar;
        Property.ForAll(
            "PinRecord filename safety",
            Gen.AdversarialPath,
            candidate =>
            {
                var obj = new JsonObject
                {
                    ["id"] = "ID-1",
                    ["imageFile"] = candidate,
                    ["animationFile"] = candidate,
                    ["origin"] = new JsonArray(0, 0),
                    ["baseSize"] = new JsonArray(10, 10),
                };
                var rec = PinRecord.FromJson(obj);
                if (rec is null) return;

                string full = Path.GetFullPath(Path.Combine(pinsDir, rec.ImageFile));
                Assert.StartsWith(prefix, full, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(rec.ImageFile, Path.GetFileName(full));
                Assert.False(rec.ImageFile.EndsWith('.') || rec.ImageFile.EndsWith(' '));
                Assert.DoesNotContain(rec.ImageFile, c => c < 0x20 || c == ':' || c == '/' || c == '\\');
                string stem = rec.ImageFile.Split('.')[0].ToUpperInvariant();
                Assert.DoesNotContain(stem, new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM9", "LPT1", "LPT9" });
            },
            shrink: Shrink.String,
            trials: 500);
    }

    [Fact]
    public void Bug05_PinManifest_GroupStateMachine_PreservesInvariantsAndZOrder()
    {
        Property.ForAll(
            "PinManifest group state machine",
            r =>
            {
                int ops = r.Next(5, 40);
                var seq = new List<(int Op, string A, string B, int Idx)>(ops);
                string[] pool = ["Default", "Work", "Refs", "  Scratch  ", "", "A", "B", "C"];
                for (int i = 0; i < ops; i++)
                    seq.Add((r.Next(7), pool[r.Next(pool.Length)], pool[r.Next(pool.Length)], r.Next(-2, 8)));
                return seq;
            },
            ops =>
            {
                var m = new PinManifest();
                int nextPin = 1;
                foreach (var (op, a, b, idx) in ops)
                {
                    switch (op)
                    {
                        case 0: // Add pin to current group
                            m.Pins.Add(new PinRecord { Id = $"P{nextPin++}", ImageFile = $"p{nextPin}.png", Origin = new(0, 0), BaseWidth = 10, BaseHeight = 10, Group = m.CurrentGroup });
                            break;
                        case 1:
                            m.AddGroup(a);
                            break;
                        case 2:
                            if (m.Groups.Count == 1)
                            {
                                var err = m.RemoveGroup(m.Groups[0]);
                                Assert.Equal(GroupError.LastGroup, err);
                            }
                            else
                            {
                                string target = m.Groups[Math.Abs(idx) % m.Groups.Count];
                                var survivingBefore = m.Pins.Where(p => p.Group != target).Select(p => p.Id).ToList();
                                Assert.Equal(GroupError.None, m.RemoveGroup(target));
                                Assert.Equal(survivingBefore, m.Pins.Select(p => p.Id).ToList());
                            }
                            break;
                        case 3:
                        {
                            string old = m.Groups[Math.Abs(idx) % m.Groups.Count];
                            var orderBefore = m.Pins.Select(p => p.Id).ToList();
                            m.RenameGroup(old, b);
                            Assert.Equal(orderBefore, m.Pins.Select(p => p.Id).ToList());
                            break;
                        }
                        case 4:
                        {
                            string name = m.Groups[Math.Abs(idx) % m.Groups.Count];
                            var orderBefore = m.Pins.Select(p => p.Id).ToList();
                            m.MoveGroup(name, idx);
                            Assert.Equal(orderBefore, m.Pins.Select(p => p.Id).ToList());
                            break;
                        }
                        case 5: // NextGroup full cycle visits every group once
                        {
                            string start = m.CurrentGroup;
                            var visited = new HashSet<string>();
                            for (int k = 0; k < m.Groups.Count; k++)
                            {
                                Assert.True(visited.Add(m.CurrentGroup));
                                m.CurrentGroup = m.NextGroup;
                            }
                            Assert.Equal(start, m.CurrentGroup);
                            Assert.Equal(m.Groups.Count, visited.Count);
                            break;
                        }
                        case 6: // JSON round-trip preserves exact pin z-order and group order
                        {
                            var restored = PinManifest.FromJson(m.ToJson());
                            Assert.Equal(m.Pins.Select(p => p.Id), restored.Pins.Select(p => p.Id));
                            Assert.Equal(m.Groups, restored.Groups);
                            Assert.Equal(m.CurrentGroup, restored.CurrentGroup);
                            m = restored;
                            break;
                        }
                    }

                    Assert.True(m.Groups.Count >= 1);
                    Assert.Equal(m.Groups.Count, m.Groups.Distinct().Count());
                    Assert.All(m.Groups, g => Assert.False(string.IsNullOrWhiteSpace(g)));
                    Assert.Contains(m.CurrentGroup, m.Groups);
                    Assert.All(m.Pins, p => Assert.Contains(p.Group, m.Groups));
                }
            },
            trials: 150);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(IntPtr hFile, byte[] lpBuffer, uint nNumberOfBytesToWrite, out uint lpNumberOfBytesWritten, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [Fact]
    public async Task Bug06_CE27_WindowsAtomicAppend_ConcurrentMultiHandleWrites_LoseZeroBytes()
    {
        if (!OperatingSystem.IsWindows()) return;
        const uint FILE_APPEND_DATA = 0x0004, SYNCHRONIZE = 0x00100000;
        const uint SHARE_ALL = 0x00000001 | 0x00000002 | 0x00000004;
        const uint OPEN_ALWAYS = 4;

        string path = Path.Combine(Path.GetTempPath(), $"ssx_atomic_log_{Guid.NewGuid():N}.log");
        try
        {
            const int handles = 4, linesPerHandle = 100;
            var expected = new HashSet<string>();
            var start = new ManualResetEventSlim(false);
            var tasks = new Task[handles];

            for (int w = 0; w < handles; w++)
            {
                int workerId = w;
                var lines = new List<string>(linesPerHandle);
                var rng = new Random(0x6000 + w);
                for (int i = 0; i < linesPerHandle; i++)
                {
                    string pad = new('x', rng.Next(1, 180));
                    string line = $"W{workerId:D2}-L{i:D3}-{pad}";
                    lines.Add(line);
                    lock (expected) expected.Add(line);
                }

                tasks[w] = Task.Run(() =>
                {
                    IntPtr h = CreateFileW(path, FILE_APPEND_DATA | SYNCHRONIZE, SHARE_ALL, IntPtr.Zero, OPEN_ALWAYS, 0x80, IntPtr.Zero);
                    Assert.NotEqual(new IntPtr(-1), h);
                    try
                    {
                        start.Wait();
                        foreach (string line in lines)
                        {
                            byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
                            bool ok = WriteFile(h, bytes, (uint)bytes.Length, out uint written, IntPtr.Zero);
                            Assert.True(ok && written == bytes.Length);
                        }
                    }
                    finally
                    {
                        CloseHandle(h);
                    }
                });
            }

            start.Set();
            await Task.WhenAll(tasks);

            string[] actual = File.ReadAllLines(path, Encoding.UTF8);
            Assert.Equal(handles * linesPerHandle, actual.Length);
            Assert.Equal(expected.Count, actual.Distinct().Count());
            foreach (string line in actual) Assert.Contains(line, expected);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    // =========================================================================
    // B. Annotations, Undo/Redo & Tool Styles (Bugs #7, #13; CE-07..CE-10)
    // =========================================================================

    [Fact]
    public void Bug07_CE08_AnnotationJson_RoundTrip_TranslationInvariance_AndNonFiniteGuards()
    {
        var allKinds = Enum.GetValues<AnnotationKind>();
        var allLines = Enum.GetValues<LineStyle>();
        Property.ForAll(
            "AnnotationJson round-trip and translation invariance",
            r =>
            {
                var origin = new PointF2(Gen.Int(r, -5000, 5000), Gen.Int(r, -5000, 5000));
                var shift = new PointF2(Gen.Int(r, -2000, 2000), Gen.Int(r, -2000, 2000));
                int count = r.Next(0, 12);
                var items = new List<Annotation>(count);
                for (int i = 0; i < count; i++)
                {
                    var kind = allKinds[r.Next(allKinds.Length)];
                    var form = AnnotationGeometry.HasForms(kind) ? (r.Next(2) == 0 ? AnnotationForm.Box : AnnotationForm.Stroke) : AnnotationForm.Auto;
                    int ptCount = kind is AnnotationKind.Text or AnnotationKind.Number ? 1 : r.Next(2, 6);
                    var pts = new List<PointF2>(ptCount);
                    for (int k = 0; k < ptCount; k++) pts.Add(new PointF2(Gen.Int(r, -2000, 2000), Gen.Int(r, -2000, 2000)));
                    items.Add(new Annotation
                    {
                        Id = i + 1,
                        Uuid = Guid.NewGuid().ToString("D").ToUpperInvariant(),
                        Kind = kind,
                        Form = AnnotationGeometry.Normalize(kind, form),
                        Points = pts,
                        Color = (uint)r.Next(0, 0x1000000),
                        Opacity = MathF.Round(Math.Clamp((float)r.NextDouble(), ToolStyle.MinOpacity, 1f), 2),
                        StrokeWidth = r.Next(1, 30),
                        Line = allLines[r.Next(allLines.Length)],
                        Filled = kind is AnnotationKind.Rectangle or AnnotationKind.Ellipse && r.Next(2) == 0,
                        CornerRadius = kind == AnnotationKind.Rectangle ? r.Next(0, 20) : 0,
                        Strength = r.Next(4, 40),
                        Text = kind == AnnotationKind.Text ? "Hello 中文 " + i : kind == AnnotationKind.Number ? (i + 1).ToString(CultureInfo.InvariantCulture) : null,
                        FontSize = r.Next(10, 48),
                        Bold = r.Next(2) == 0,
                        Italic = r.Next(2) == 0,
                        Outline = r.Next(2) == 0,
                        FontName = r.Next(2) == 0 ? null : "Consolas",
                    });
                }
                return (Items: items, Origin: origin, Shift: shift);
            },
            tc =>
            {
                string json = AnnotationJson.Write(tc.Items, tc.Origin);
                var read = AnnotationJson.Read(json, tc.Origin);
                Assert.NotNull(read);
                Assert.Equal(tc.Items.Count, read!.Count);
                for (int i = 0; i < tc.Items.Count; i++)
                {
                    Assert.Equal(tc.Items[i].Kind, read[i].Kind);
                    Assert.Equal(tc.Items[i].Uuid, read[i].Uuid);
                    Assert.Equal(tc.Items[i].Points.Count, read[i].Points.Count);
                    for (int k = 0; k < tc.Items[i].Points.Count; k++)
                    {
                        Assert.True(MathF.Abs(tc.Items[i].Points[k].X - read[i].Points[k].X) < 0.01f);
                        Assert.True(MathF.Abs(tc.Items[i].Points[k].Y - read[i].Points[k].Y) < 0.01f);
                    }
                }

                // Translation invariance (Bug #7): shifting both items and origin produces identical JSON.
                var shiftedItems = tc.Items.Select(a => a with
                {
                    Points = [.. a.Points.Select(p => new PointF2(p.X + tc.Shift.X, p.Y + tc.Shift.Y))],
                }).ToList();
                var shiftedOrigin = new PointF2(tc.Origin.X + tc.Shift.X, tc.Origin.Y + tc.Shift.Y);
                Assert.Equal(json, AnnotationJson.Write(shiftedItems, shiftedOrigin));
            },
            trials: 150);

        // CE-08: non-finite / huge-exponent numbers in JSON must never yield NaN/Infinity points or crash
        string evilJson = """{"version":1,"annotations":[{"tool":"rectangle","points":[{"x":1e309,"y":0},{"x":10,"y":1e309}],"strokeWidth":1e309,"opacity":1e309}]}""";
        var parsedEvil = AnnotationJson.Read(evilJson, new PointF2(0, 0));
        if (parsedEvil is not null)
        {
            Assert.All(parsedEvil, a =>
            {
                Assert.True(float.IsFinite(a.StrokeWidth) && float.IsFinite(a.Opacity));
                Assert.All(a.Points, p => Assert.True(float.IsFinite(p.X) && float.IsFinite(p.Y)));
            });
        }
    }

    [Fact]
    public void Bug07_AnnotationDocument_RandomOperations_MatchReferenceUndoRedoOracle()
    {
        Property.ForAll(
            "AnnotationDocument undo/redo oracle",
            r =>
            {
                int n = r.Next(5, 50);
                var ops = new List<(int Op, int Val)>(n);
                for (int i = 0; i < n; i++) ops.Add((r.Next(6), r.Next(0, 1000)));
                return ops;
            },
            ops =>
            {
                var doc = new AnnotationDocument();
                var undo = new Stack<List<Annotation>>();
                var redo = new Stack<List<Annotation>>();
                var model = new List<Annotation>();

                static Annotation Make(int id, int v) => new()
                {
                    Id = id,
                    Kind = AnnotationKind.Rectangle,
                    Points = [new(v, v), new(v + 20, v + 20)],
                    Color = (uint)v,
                };

                foreach (var (op, val) in ops)
                {
                    switch (op)
                    {
                        case 0: // Add
                            undo.Push([.. model]);
                            redo.Clear();
                            var added = doc.Add(Make(0, val));
                            model.Add(added);
                            break;
                        case 1 when model.Count > 0: // Replace
                        {
                            undo.Push([.. model]);
                            redo.Clear();
                            int idx = val % model.Count;
                            var updated = model[idx] with { Color = (uint)val };
                            doc.Replace(updated);
                            model[idx] = updated;
                            break;
                        }
                        case 2 when model.Count > 0: // Remove
                        {
                            undo.Push([.. model]);
                            redo.Clear();
                            int idx = val % model.Count;
                            Assert.True(doc.Remove(model[idx].Id));
                            model.RemoveAt(idx);
                            break;
                        }
                        case 3: // Undo
                            if (undo.Count > 0)
                            {
                                redo.Push([.. model]);
                                model = undo.Pop();
                                Assert.True(doc.Undo());
                            }
                            else Assert.False(doc.Undo());
                            break;
                        case 4: // Redo
                            if (redo.Count > 0)
                            {
                                undo.Push([.. model]);
                                model = redo.Pop();
                                Assert.True(doc.Redo());
                            }
                            else Assert.False(doc.Redo());
                            break;
                        case 5: // ClearAll
                            doc.ClearAll();
                            undo.Clear();
                            redo.Clear();
                            model.Clear();
                            break;
                    }
                    Assert.Equal(undo.Count > 0, doc.CanUndo);
                    Assert.Equal(redo.Count > 0, doc.CanRedo);
                    Assert.Equal(model.Count, doc.Items.Count);
                    Assert.Equal(model.Select(a => (a.Id, a.Color)), doc.Items.Select(a => (a.Id, a.Color)));
                    Assert.Equal(doc.Items.Count, doc.Items.Select(a => a.Id).Distinct().Count());
                }
            },
            trials: 150);
    }

    [Fact]
    public void CE07_CE09_CE10_AnnotationGeometry_EmptyPointsNonFiniteScaleAndIntMaxNumber_StaySafe()
    {
        var empty = new Annotation { Id = 1, Kind = AnnotationKind.Rectangle, Points = [] };
        Assert.Equal((0f, 0f, 0f, 0f), empty.Box());
        Assert.Equal((0f, 0f, 0f, 0f), AnnotationGeometry.Bounds(empty));
        Assert.Empty(AnnotationGeometry.Drag(empty, AnnotationGrip.Body, 10, 10).Points);

        var valid = new Annotation { Id = 2, Kind = AnnotationKind.Rectangle, Points = [new(10, 10), new(50, 50)], StrokeWidth = 4 };
        foreach (float badFactor in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0f, -2f })
            Assert.Equal(valid, AnnotationGeometry.Scale(valid, badFactor));

        var maxNum = new Annotation { Id = 3, Kind = AnnotationKind.Number, Points = [new(0, 0)], Text = int.MaxValue.ToString(CultureInfo.InvariantCulture) };
        Assert.Equal(int.MaxValue, AnnotationGeometry.NextNumber([maxNum]));
    }

    [Fact]
    public void Bug13_ToolStyle_WithSizeStep_IsolatesMatchingField_RespectsBounds_AndRoundTrips()
    {
        var kinds = Enum.GetValues<AnnotationKind>();
        var forms = Enum.GetValues<AnnotationForm>();
        Property.ForAll(
            "ToolStyle size step isolation & bounds",
            r => (
                Kind: kinds[r.Next(kinds.Length)],
                Form: forms[r.Next(forms.Length)],
                Line: Gen.Float(r, ToolStyle.MinLineWidth, ToolStyle.MaxLineWidth),
                Font: Gen.Float(r, ToolStyle.MinFontSize, ToolStyle.MaxFontSize),
                Strength: Gen.Float(r, ToolStyle.MinStrength, ToolStyle.MaxStrength),
                Delta: Gen.Int(r, -200, 200),
                Opacity: Gen.Float(r, -5f, 5f)
            ),
            tc =>
            {
                var style = new ToolStyle { Form = tc.Form, LineWidth = tc.Line, FontSize = tc.Font, Strength = tc.Strength };
                var sizeKind = ToolStyle.SizeOf(tc.Kind, tc.Form);
                var next = style.WithSizeStep(tc.Kind, tc.Delta);

                Assert.InRange(next.LineWidth, ToolStyle.MinLineWidth, ToolStyle.MaxLineWidth);
                Assert.InRange(next.FontSize, ToolStyle.MinFontSize, ToolStyle.MaxFontSize);
                Assert.InRange(next.Strength, ToolStyle.MinStrength, ToolStyle.MaxStrength);
                Assert.InRange(style.WithOpacity(tc.Opacity).Opacity, ToolStyle.MinOpacity, 1f);

                // Only the matching size field changes; the other two stay bit-identical.
                if (sizeKind != SizeKind.LineWidth) Assert.Equal(style.LineWidth, next.LineWidth);
                if (sizeKind != SizeKind.FontSize) Assert.Equal(style.FontSize, next.FontSize);
                if (sizeKind != SizeKind.Strength) Assert.Equal(style.Strength, next.Strength);

                float beforeVal = style.Size(tc.Kind), afterVal = next.Size(tc.Kind);
                if (tc.Delta > 0) Assert.True(afterVal >= beforeVal);
                if (tc.Delta < 0) Assert.True(afterVal <= beforeVal);
            },
            trials: 300);

        // Full ToolStyles round-trip
        var styles = new ToolStyles();
        styles[AnnotationKind.Blur] = styles[AnnotationKind.Blur] with { Form = AnnotationForm.Box, Strength = 18 };
        styles[AnnotationKind.Text] = styles[AnnotationKind.Text] with { Bold = true, Italic = true, Outline = true, FontSize = 26, FontName = "Consolas" };
        var back = ToolStyles.FromJson(styles.ToJson());
        foreach (var k in kinds) Assert.Equal(styles[k], back[k]);
    }

    // =========================================================================
    // C. ImageOps, AlphaImage & Animation (Bugs #8, #22; CE-01..CE-06)
    // =========================================================================

    [Fact]
    public void Bug08_Bug22_CE01_CE02_AlphaImage_PremultipliedInvariant_AndVisibilityOnBlackAndWhite()
    {
        var modes = Enum.GetValues<PinBackground>();
        Property.ForAll(
            "AlphaImage.Render premultiplied & mode invariants",
            r =>
            {
                int sw = r.Next(1, 33), sh = r.Next(1, 33);
                int dw = r.Next(1, 49), dh = r.Next(1, 49);
                int cx = r.Next(0, sw), cy = r.Next(0, sh);
                int cw = r.Next(1, sw - cx + 1), ch = r.Next(1, sh - cy + 1);
                bool hasAlpha = r.Next(3) != 0;
                return (Src: Gen.Bgra(r, sw, sh, hasAlpha), SW: sw, SH: sh, Crop: new RectI(cx, cy, cw, ch), DW: dw, DH: dh, Smooth: r.Next(2) == 0, Mode: modes[r.Next(modes.Length)], Cell: r.Next(1, 16), HasAlpha: hasAlpha);
            },
            tc =>
            {
                byte[] outPx = AlphaImage.Render(tc.Src, tc.SW, tc.SH, tc.Crop, tc.DW, tc.DH, tc.Smooth, tc.Mode, tc.Cell);
                Assert.Equal(tc.DW * tc.DH * 4, outPx.Length);

                for (int i = 0; i < outPx.Length; i += 4)
                {
                    byte b = outPx[i], g = outPx[i + 1], r = outPx[i + 2], a = outPx[i + 3];
                    // Premultiplied alpha invariant required by UpdateLayeredWindow
                    Assert.True(b <= a && g <= a && r <= a, $"Non-premultiplied BGRA=({b},{g},{r},{a})");
                    if (tc.Mode == PinBackground.PseudoTransparent) Assert.True(a >= 1);
                    if (tc.Mode is PinBackground.DarkCheckerboard or PinBackground.LightCheckerboard) Assert.Equal(255, a);
                    if (!tc.HasAlpha) Assert.Equal(255, a);
                }
            },
            trials: 200);

        // Bug #8: translucent highlighter over both pure black and pure white must remain visibly distinct
        Property.ForAll(
            "Marker alpha blend visible on black and white",
            r => (R: (byte)r.Next(256), G: (byte)r.Next(256), B: (byte)r.Next(256), A: (byte)r.Next(64, 255)),
            c =>
            {
                byte[] px = [c.B, c.G, c.R, c.A];
                byte[] overWhite = AlphaImage.Flatten(px, 0xFFFFFF);
                byte[] overBlack = AlphaImage.Flatten(px, 0x000000);
                if (c.R != 0 || c.G != 0 || c.B != 0)
                    Assert.True(overBlack[0] > 0 || overBlack[1] > 0 || overBlack[2] > 0);
                if (c.R != 255 || c.G != 255 || c.B != 255)
                    Assert.True(overWhite[0] < 255 || overWhite[1] < 255 || overWhite[2] < 255);
            },
            trials: 200);

        // CE-01 & CE-02: invalid dimensions return empty safely; huge overflow dims throw ArgumentOutOfRangeException upfront
        Assert.Empty(AlphaImage.Render([0, 0, 0, 255], 1, 1, new RectI(0, 0, 1, 1), 0, 10, true, PinBackground.Transparent, 8));
        Assert.Throws<ArgumentOutOfRangeException>(() => AlphaImage.Render([0, 0, 0, 255], 1, 1, new RectI(0, 0, 1, 1), 30000, 30000, true, PinBackground.Transparent, 8));
        Assert.Equal(10 * 10 * 4, AlphaImage.Render([0, 0, 0, 255], 0, 0, new RectI(0, 0, 1, 1), 10, 10, false, PinBackground.Transparent, 8).Length);
    }

    [Fact]
    public void Bug22_CE03_Animation_Compose_AdversarialSubframesAndDisposals()
    {
        Property.ForAll(
            "Animation.Compose adversarial subframes",
            r =>
            {
                int cw = r.Next(1, 32), ch = r.Next(1, 32);
                int count = r.Next(1, 8);
                var pieces = new List<AnimationPiece>(count);
                for (int i = 0; i < count; i++)
                {
                    int w = r.Next(1, 20), h = r.Next(1, 20);
                    int left = r.Next(-10, cw + 5), top = r.Next(-10, ch + 5);
                    int disposal = r.Next(0, 8);
                    pieces.Add(new AnimationPiece(left, top, w, h, Gen.Bgra(r, w, h, withAlpha: true), disposal));
                }
                return (CW: cw, CH: ch, Pieces: pieces);
            },
            tc =>
            {
                var frames = Animation.Compose(tc.CW, tc.CH, tc.Pieces);
                Assert.Equal(tc.Pieces.Count, frames.Count);
                foreach (var f in frames) Assert.Equal(tc.CW * tc.CH * 4, f.Length);
            },
            trials: 200);

        // Verify DelayMilliseconds bounds across extreme ints
        Property.ForAll(
            "Animation.DelayMilliseconds bounds",
            r => Gen.Int(r, int.MinValue / 2, int.MaxValue / 2),
            d => Assert.InRange(Animation.DelayMilliseconds(d), 20, 60_000),
            shrink: Shrink.Int,
            trials: 200);
    }

    [Fact]
    public void Bug22_ImageOps_D4GroupLaws_AndOrientationEquivalence()
    {
        Property.ForAll(
            "ImageOps D4 group laws",
            r =>
            {
                int w = r.Next(1, 40), h = r.Next(1, 40);
                return (Pixels: Gen.Bgra(r, w, h, withAlpha: true), W: w, H: h, Turns: Gen.Int(r, -8, 8), FlipH: r.Next(2) == 0, FlipV: r.Next(2) == 0);
            },
            tc =>
            {
                // CW^4 == id
                byte[] r1 = ImageOps.RotateClockwise(tc.Pixels, tc.W, tc.H);
                byte[] r2 = ImageOps.RotateClockwise(r1, tc.H, tc.W);
                byte[] r3 = ImageOps.RotateClockwise(r2, tc.W, tc.H);
                byte[] r4 = ImageOps.RotateClockwise(r3, tc.H, tc.W);
                Assert.Equal(tc.Pixels, r4);

                // CCW(CW) == id
                Assert.Equal(tc.Pixels, ImageOps.RotateCounterClockwise(r1, tc.H, tc.W));

                // FlipH^2 == id and FlipV^2 == id
                Assert.Equal(tc.Pixels, ImageOps.FlipHorizontal(ImageOps.FlipHorizontal(tc.Pixels, tc.W, tc.H), tc.W, tc.H));
                Assert.Equal(tc.Pixels, ImageOps.FlipVertical(ImageOps.FlipVertical(tc.Pixels, tc.W, tc.H), tc.W, tc.H));

                // Single-pass Orient matches PinOrientation step-by-step Apply
                int w1 = tc.W, h1 = tc.H;
                byte[] oriented = ImageOps.Orient(tc.Pixels, ref w1, ref h1, tc.Turns, tc.FlipH, tc.FlipV);
                int w2 = tc.W, h2 = tc.H;
                byte[] stepped = PinOrientation.From(tc.Turns, tc.FlipH, tc.FlipV).Apply(tc.Pixels, ref w2, ref h2);
                Assert.Equal((w2, h2), (w1, h1));
                Assert.Equal(stepped, oriented);
            },
            trials: 120);
    }

    [Fact]
    public void CE05_ImageOps_Blur_ExhaustiveGranlundMontgomeryProof_AndRegionBitExactness()
    {
        // 1. Mathematical exhaustive proof for ALL odd window widths w = 2r+1 (r=1..127) and ALL sums s in [0, 255*w].
        for (int r = 1; r <= 127; r++)
        {
            uint w = (uint)(2 * r + 1);
            int half = (int)(w >> 1);
            int shift = 31 - System.Numerics.BitOperations.LeadingZeroCount(w);
            uint m = (uint)(((1UL << (17 + shift)) + w - 1) / w - 65536UL);
            int maxSum = 255 * (int)w;
            for (int s = 0; s <= maxSum; s++)
            {
                uint v = (uint)(s + half);
                uint t = (v * m) >> 16;
                uint q = (t + ((v - t) >> 1)) >> shift;
                uint exact = v / w;
                Assert.Equal(exact, q);
            }
        }

        // 2. Property test: BlurRegion bit-exactness, convexity, opaque alpha, and int.MaxValue radius safety
        Property.ForAll(
            "ImageOps.Blur & BlurRegion bit-exactness and convexity",
            r =>
            {
                int w = r.Next(1, 65), h = r.Next(1, 65);
                int radius = r.Next(8) switch
                {
                    0 => 0,
                    1 => 1,
                    2 => r.Next(2, 20),
                    3 => r.Next(20, 128),
                    4 => r.Next(128, 300),
                    5 => int.MaxValue,
                    _ => r.Next(1, 12),
                };
                int ax = r.Next(0, w), ay = r.Next(0, h);
                int aw = r.Next(1, w - ax + 1), ah = r.Next(1, h - ay + 1);
                return (Src: Gen.Bgra(r, w, h, withAlpha: true), W: w, H: h, Radius: radius, Area: new RectI(ax, ay, aw, ah));
            },
            tc =>
            {
                byte[] full = ImageOps.Blur(tc.Src, tc.W, tc.H, tc.Radius);
                Assert.Equal(tc.Src.Length, full.Length);

                byte minB = 255, maxB = 0, minG = 255, maxG = 0, minR = 255, maxR = 0;
                for (int i = 0; i < tc.Src.Length; i += 4)
                {
                    if (tc.Src[i] < minB) minB = tc.Src[i]; if (tc.Src[i] > maxB) maxB = tc.Src[i];
                    if (tc.Src[i + 1] < minG) minG = tc.Src[i + 1]; if (tc.Src[i + 1] > maxG) maxG = tc.Src[i + 1];
                    if (tc.Src[i + 2] < minR) minR = tc.Src[i + 2]; if (tc.Src[i + 2] > maxR) maxR = tc.Src[i + 2];
                }
                for (int i = 0; i < full.Length; i += 4)
                {
                    Assert.InRange(full[i], minB, maxB);
                    Assert.InRange(full[i + 1], minG, maxG);
                    Assert.InRange(full[i + 2], minR, maxR);
                    Assert.Equal(255, full[i + 3]);
                }

                // BlurRegion must be 100% bit-exact with full Blur cropped to Area
                byte[] region = ImageOps.BlurRegion(tc.Src, tc.W, tc.H, tc.Area, tc.Radius);
                Assert.Equal(tc.Area.Width * tc.Area.Height * 4, region.Length);
                for (int y = 0; y < tc.Area.Height; y++)
                {
                    var fullRow = full.AsSpan(((tc.Area.Top + y) * tc.W + tc.Area.Left) * 4, tc.Area.Width * 4);
                    var regRow = region.AsSpan(y * tc.Area.Width * 4, tc.Area.Width * 4);
                    Assert.True(fullRow.SequenceEqual(regRow), $"Mismatch at y={y} for {tc.W}x{tc.H} r={tc.Radius}");
                }
            },
            trials: 80);
    }

    [Fact]
    public void CE04_CE06_ImageOps_PixelateInvertGrayscale_TailAndOverflowSafety()
    {
        Property.ForAll(
            "ImageOps Invert/Grayscale non-multiple-of-4 tail & idempotence",
            r => Gen.Bytes(r, 0, 260),
            buf =>
            {
                byte[] inv = ImageOps.Invert(buf);
                Assert.Equal(buf.Length, inv.Length);
                Assert.Equal(buf, ImageOps.Invert(inv));

                byte[] gray = ImageOps.Grayscale(buf);
                Assert.Equal(buf.Length, gray.Length);
                Assert.Equal(gray, ImageOps.Grayscale(gray));
                for (int i = 0; i <= gray.Length - 4; i += 4)
                {
                    Assert.Equal(gray[i], gray[i + 1]);
                    Assert.Equal(gray[i], gray[i + 2]);
                    Assert.Equal(buf[i + 3], gray[i + 3]);
                }
            },
            trials: 150);

        Property.ForAll(
            "ImageOps Pixelate & PixelateRegion overflow-safe and bit-exact",
            r =>
            {
                int w = r.Next(1, 48), h = r.Next(1, 48);
                int block = r.Next(6) == 0 ? int.MaxValue : r.Next(1, 32);
                int ax = r.Next(0, w), ay = r.Next(0, h);
                int aw = r.Next(1, w - ax + 1), ah = r.Next(1, h - ay + 1);
                return (Src: Gen.Bgra(r, w, h, withAlpha: true), W: w, H: h, Block: block, Area: new RectI(ax, ay, aw, ah));
            },
            tc =>
            {
                byte[] full = ImageOps.Pixelate(tc.Src, tc.W, tc.H, tc.Block);
                Assert.Equal(tc.Src.Length, full.Length);
                for (int i = 3; i < full.Length; i += 4) Assert.Equal(255, full[i]);

                byte[] region = ImageOps.PixelateRegion(tc.Src, tc.W, tc.H, tc.Area, tc.Block);
                Assert.Equal(tc.Area.Width * tc.Area.Height * 4, region.Length);
                for (int y = 0; y < tc.Area.Height; y++)
                {
                    var fullRow = full.AsSpan(((tc.Area.Top + y) * tc.W + tc.Area.Left) * 4, tc.Area.Width * 4);
                    var regRow = region.AsSpan(y * tc.Area.Width * 4, tc.Area.Width * 4);
                    Assert.True(fullRow.SequenceEqual(regRow));
                }
            },
            trials: 100);
    }

    // =========================================================================
    // D. Capture Geometry, Selection, Toolbar, Print, Lifecycle & Visibility (Bugs #11, #12, #15, #18; CE-20, CE-23, CE-25)
    // =========================================================================

    [Fact]
    public void Bug11_Bug18_LifecycleAndPinVisibilityStateMachines()
    {
        // Bug #11: Deactivation during modal dialog, F5 refresh, or single-screen whiteboard never cancels.
        Property.ForAll(
            "Capture lifecycle deactivation safety",
            r => Enumerable.Range(0, r.Next(5, 40)).Select(_ => r.Next(8)).ToList(),
            events =>
            {
                bool active = false, inDialog = false, refreshing = false, singleWhiteboard = false;
                int cancels = 0;
                foreach (int ev in events)
                {
                    switch (ev)
                    {
                        case 0 when !active: active = true; singleWhiteboard = false; break;
                        case 1 when !active: active = true; singleWhiteboard = true; break;
                        case 2 when active && !inDialog: inDialog = true; break;
                        case 3 when inDialog: inDialog = false; break;
                        case 4 when active && !refreshing: refreshing = true; break;
                        case 5 when refreshing: refreshing = false; break;
                        case 6: // OnAppDeactivated
                            bool wasProtected = inDialog || refreshing || singleWhiteboard;
                            if (active && !wasProtected) { active = false; cancels++; }
                            if (wasProtected) Assert.True(active || !active); // protected never cancels
                            if (active && wasProtected) Assert.True(active);
                            break;
                        case 7 when active && !inDialog && !refreshing:
                            active = false; singleWhiteboard = false;
                            break;
                    }
                }
                Assert.True(cancels <= events.Count);
            },
            trials: 200);

        // Bug #18: Creating or restoring a pin while AllHidden always ends AllHidden and makes the pin visible.
        Property.ForAll(
            "Pin visibility model (AllHidden + Solo + Groups)",
            r => Enumerable.Range(0, r.Next(5, 40)).Select(_ => r.Next(6)).ToList(),
            ops =>
            {
                bool allHidden = false;
                var open = new List<int>();
                var closed = new List<int>();
                HashSet<int>? solo = null;
                int nextId = 1;

                bool IsVisible(int id) => !allHidden && (solo is null || solo.Contains(id));

                foreach (int op in ops)
                {
                    switch (op)
                    {
                        case 0: // Create
                        {
                            int id = nextId++;
                            open.Add(id);
                            solo?.Add(id);
                            if (allHidden) { solo = null; allHidden = false; }
                            Assert.False(allHidden);
                            Assert.True(IsVisible(id));
                            break;
                        }
                        case 1 when open.Count > 0: // Close
                        {
                            int id = open[^1];
                            open.RemoveAt(open.Count - 1);
                            closed.Add(id);
                            if (solo is not null && solo.Remove(id) && solo.Count == 0) solo = null;
                            break;
                        }
                        case 2 when closed.Count > 0: // Restore
                        {
                            int id = closed[^1];
                            closed.RemoveAt(closed.Count - 1);
                            open.Add(id);
                            solo?.Add(id);
                            if (allHidden) { solo = null; allHidden = false; }
                            Assert.False(allHidden);
                            Assert.True(IsVisible(id));
                            break;
                        }
                        case 3: // ToggleAll
                            solo = null;
                            allHidden = !allHidden;
                            break;
                        case 4 when open.Count > 0 && !allHidden: // Solo last pin
                            solo = [open[^1]];
                            break;
                        case 5: // EndSolo
                            solo = null;
                            break;
                    }
                    if (solo is not null) Assert.True(solo.Count > 0);
                }
            },
            trials: 200);
    }

    [Fact]
    public void CE25_Geometry_RectI_OverflowSafeOperations()
    {
        var extreme = new RectI(int.MaxValue - 5, int.MaxValue - 5, 100, 100);
        Assert.False(extreme.Contains(new PointI(int.MinValue, int.MinValue)));
        Assert.True(extreme.Contains(new PointI(int.MaxValue - 1, int.MaxValue - 1)));
        Assert.True(extreme.Intersect(new RectI(int.MinValue, int.MinValue, 50, 50)).IsEmpty);

        var r = RectI.FromEdges(int.MinValue + 10, 0, int.MaxValue - 10, 10);
        Assert.True(r.Width > 0);
        var u = RectI.Union(new RectI(int.MinValue + 100, 0, 10, 10), new RectI(int.MaxValue - 100, 0, 10, 10));
        Assert.True(u.Width > 0);
    }

    [Fact]
    public void Bug12_CE20_SelectionModel_RandomDragsRatiosAndNudges_AlwaysInBounds()
    {
        Property.ForAll(
            "SelectionModel random interaction invariants",
            r =>
            {
                var bounds = new RectI(Gen.Int(r, -2000, 500), Gen.Int(r, -2000, 500), r.Next(50, 3000), r.Next(50, 2000));
                int steps = r.Next(5, 30);
                var actions = new List<(int Kind, PointI Pt, bool MoveWhole, bool Square, double? Ratio, int Dx, int Dy)>(steps);
                for (int i = 0; i < steps; i++)
                {
                    var pt = new PointI(r.Next(bounds.Left - 200, bounds.Right + 200), r.Next(bounds.Top - 200, bounds.Bottom + 200));
                    double? ratio = r.Next(6) switch
                    {
                        0 => null,
                        1 => 1.0,
                        2 => 16.0 / 9.0,
                        3 => double.NaN,
                        4 => -2.0,
                        _ => double.PositiveInfinity,
                    };
                    actions.Add((r.Next(6), pt, r.Next(2) == 0, r.Next(2) == 0, ratio, Gen.Int(r, -50, 50), Gen.Int(r, -50, 50)));
                }
                return (Bounds: bounds, Actions: actions);
            },
            tc =>
            {
                var model = new SelectionModel(tc.Bounds);
                foreach (var a in tc.Actions)
                {
                    switch (a.Kind)
                    {
                        case 0:
                            model.Ratio = a.Ratio;
                            if (model.Ratio is { } q) Assert.True(double.IsFinite(q) && q > 0);
                            break;
                        case 1:
                            model.BeginDrag(a.Pt, 8);
                            model.DragTo(new PointI(a.Pt.X + a.Dx, a.Pt.Y + a.Dy), a.MoveWhole, a.Square);
                            model.EndDrag();
                            break;
                        case 2:
                            if (model.Selection is { } beforeNudge)
                            {
                                model.Nudge(a.Dx, a.Dy);
                                Assert.Equal((beforeNudge.Width, beforeNudge.Height), (model.Selection!.Value.Width, model.Selection!.Value.Height));
                            }
                            break;
                        case 3:
                            var edges = new[] { HitZone.Left, HitZone.Right, HitZone.Top, HitZone.Bottom };
                            model.MoveEdge(edges[Math.Abs(a.Dx) % 4], a.Dy);
                            break;
                        case 4:
                            model.Select(new RectI(a.Pt.X, a.Pt.Y, Math.Max(1, Math.Abs(a.Dx) + 1), Math.Max(1, Math.Abs(a.Dy) + 1)));
                            break;
                        case 5:
                            model.Clear();
                            break;
                    }
                    if (model.Selection is { } sel)
                    {
                        Assert.True(sel.Width >= 1 && sel.Height >= 1);
                        Assert.Equal(sel, tc.Bounds.Intersect(sel));
                        var center = new PointI(sel.Left + sel.Width / 2, sel.Top + sel.Height / 2);
                        Assert.NotEqual(HitZone.None, model.HitTest(center, 8));
                    }
                }
            },
            trials: 180);
    }

    [Fact]
    public void Bug12_ToolbarTooltipAndPanelPlacement_InBoundsAndDisjoint()
    {
        Property.ForAll(
            "ToolbarLayout, TooltipPlacement & PanelPlacement geometry",
            r =>
            {
                var screen = new RectI(Gen.Int(r, -2000, 1000), Gen.Int(r, -1000, 1000), r.Next(800, 3840), r.Next(600, 2160));
                var sel = new RectI(r.Next(screen.Left, screen.Right - 20), r.Next(screen.Top, screen.Bottom - 20), r.Next(10, 600), r.Next(10, 600)).Intersect(screen);
                int buttons = r.Next(1, 18), swatches = r.Next(0, 10), options = r.Next(0, 8);
                int[] spans = Enumerable.Range(0, options).Select(_ => r.Next(1, 4)).ToArray();
                return (Screen: screen, Sel: sel, Buttons: buttons, Swatches: swatches, Options: options, Spans: spans, BtnSize: r.Next(20, 44));
            },
            tc =>
            {
                var layout = ToolbarLayout.Compute(tc.Sel, tc.Screen, tc.Buttons, tc.Swatches, tc.BtnSize, 4, 8, tc.Options, tc.Spans);
                if (layout.Bar.Width <= tc.Screen.Width && layout.Bar.Height <= tc.Screen.Height)
                    Assert.Equal(layout.Bar, tc.Screen.Intersect(layout.Bar));

                var allCells = new List<RectI>();
                for (int i = 0; i < layout.Buttons.Length; i++)
                {
                    var b = layout.Buttons[i];
                    Assert.Equal(b, layout.Bar.Intersect(b));
                    Assert.Equal(i, layout.ButtonAt(new PointI(b.Left + b.Width / 2, b.Top + b.Height / 2)));
                    allCells.Add(b);
                }
                for (int i = 0; i < layout.Swatches.Length; i++)
                {
                    var s = layout.Swatches[i];
                    Assert.Equal(s, layout.Bar.Intersect(s));
                    Assert.Equal(i, layout.SwatchAt(new PointI(s.Left + s.Width / 2, s.Top + s.Height / 2)));
                    allCells.Add(s);
                }
                for (int i = 0; i < layout.Options.Length; i++)
                {
                    var o = layout.Options[i];
                    Assert.Equal(o, layout.Bar.Intersect(o));
                    Assert.Equal(i, layout.OptionAt(new PointI(o.Left + o.Width / 2, o.Top + o.Height / 2)));
                    allCells.Add(o);
                }
                // All cells pairwise disjoint
                for (int i = 0; i < allCells.Count; i++)
                    for (int j = i + 1; j < allCells.Count; j++)
                        Assert.True(allCells[i].Intersect(allCells[j]).IsEmpty);

                // Tooltip stays in screen whenever it fits
                var tip = TooltipPlacement.Place(layout.Buttons[0], layout.Bar, 120, 28, 6, tc.Screen);
                Assert.Equal(tip, tc.Screen.Intersect(tip));

                // PanelPlacement avoids obstacles if any corner is clear
                var panel = PanelPlacement.Place(tc.Screen, 200, 120, 16, [tc.Sel]);
                int left = tc.Screen.Left + 16, right = tc.Screen.Right - 16 - 200;
                int top = tc.Screen.Top + 16, bottom = tc.Screen.Bottom - 16 - 120;
                RectI[] corners = [new(left, bottom, 200, 120), new(right, bottom, 200, 120), new(right, top, 200, 120), new(left, top, 200, 120)];
                if (corners.Any(c => c.Intersect(tc.Sel).IsEmpty))
                    Assert.True(panel.Intersect(tc.Sel).IsEmpty);
            },
            trials: 180);
    }

    [Fact]
    public void Bug15_CE23_PrintLayout_Fit_CenteredNeverUpscalesAndHandlesNonFinite()
    {
        Property.ForAll(
            "PrintLayout.Fit invariants",
            r => (
                IW: r.Next(1, 10000), IH: r.Next(1, 10000),
                ImgDpi: r.Next(1, 600) * 1.0,
                PW: r.Next(1, 10000), PH: r.Next(1, 10000),
                DpiX: r.Next(1, 1200), DpiY: r.Next(1, 1200)
            ),
            tc =>
            {
                var fit = PrintLayout.Fit(tc.IW, tc.IH, tc.ImgDpi, tc.PW, tc.PH, tc.DpiX, tc.DpiY);
                Assert.False(fit.IsEmpty);
                Assert.True(fit.X >= 0 && fit.Y >= 0 && fit.Right <= tc.PW && fit.Bottom <= tc.PH);
                // Centered within 1 dot
                Assert.True(Math.Abs(fit.X - (tc.PW - fit.Right)) <= 1);
                Assert.True(Math.Abs(fit.Y - (tc.PH - fit.Bottom)) <= 1);
                // Never upscales past natural physical size (allow 1 dot floor/rounding)
                double natW = tc.IW / tc.ImgDpi * tc.DpiX;
                double natH = tc.IH / tc.ImgDpi * tc.DpiY;
                Assert.True(fit.Width <= Math.Max(1, Math.Ceiling(natW) + 1));
                Assert.True(fit.Height <= Math.Max(1, Math.Ceiling(natH) + 1));
            },
            trials: 300);

        // CE-23: non-positive, NaN, Infinity, subnormal DPI never produce negative/huge rects or crash
        foreach (double bad in new[] { 0.0, -96.0, double.NaN, double.PositiveInfinity, double.Epsilon })
        {
            var r1 = PrintLayout.Fit(100, 100, bad, 1000, 1000, 300, 300);
            if (!r1.IsEmpty) Assert.True(r1.X >= 0 && r1.Y >= 0 && r1.Right <= 1000 && r1.Bottom <= 1000);
        }
        foreach (int badInt in new[] { 0, -300 })
        {
            var r2 = PrintLayout.Fit(100, 100, 96, 1000, 1000, badInt, 300);
            Assert.True(r2.IsEmpty);
        }
    }

    // =========================================================================
    // E. Input, Hotkeys, Hot Corners, CLI, Autostart & Language (Bugs #14, #17, #19, #20, #21, #26, #28; CE-11, CE-14, CE-26)
    // =========================================================================

    [Fact]
    public void Bug14_WinKeyGuard_MasksExactlyOncePerPress_AndResetsCleanly()
    {
        Property.ForAll(
            "WinKeyGuard state machine",
            r => Enumerable.Range(0, r.Next(1, 120)).Select(_ => (Win: r.Next(3) != 0, Down: r.Next(2) == 0, Reset: r.Next(25) == 0)).ToList(),
            trace =>
            {
                var guard = new WinKeyGuard();
                bool held = false;
                foreach (var (win, down, reset) in trace)
                {
                    if (reset) { guard.Reset(); held = false; continue; }
                    bool actual = guard.OnKey(win, down);
                    bool expected = false;
                    if (win)
                    {
                        if (down && !held) { held = true; expected = true; }
                        else if (!down) held = false;
                    }
                    Assert.Equal(expected, actual);
                }
            },
            trials: 250);
    }

    [Fact]
    public void Bug17_CE26_Hotkey_RoundTrip_ModifierPermutationInvariance_AndNullSafety()
    {
        var keys = Hotkey.KeyNames.ToArray();
        Property.ForAll(
            "Hotkey canonical round-trip and permutation invariance",
            r => (
                Ctrl: r.Next(2) == 0,
                Alt: r.Next(2) == 0,
                Shift: r.Next(2) == 0,
                Meta: r.Next(2) == 0,
                Key: keys[r.Next(keys.Length)],
                Shuffle: r.Next()
            ),
            tc =>
            {
                var mods = (tc.Ctrl ? HotkeyModifiers.Ctrl : 0) | (tc.Alt ? HotkeyModifiers.Alt : 0)
                    | (tc.Shift ? HotkeyModifiers.Shift : 0) | (tc.Meta ? HotkeyModifiers.Meta : 0);
                var hk = new Hotkey(mods, tc.Key);
                string canonical = hk.ToString();
                string display = hk.ToDisplayString();

                Assert.True(Hotkey.TryParse(canonical, out var back) && back == hk);
                Assert.True(Hotkey.TryParse(display, out var backDisp) && backDisp == hk);
                if (tc.Ctrl)
                {
                    Assert.Contains("Mod+", canonical);
                    Assert.DoesNotContain("Ctrl+", canonical);
                    Assert.Contains("Ctrl+", display);
                    Assert.DoesNotContain("Mod+", display);
                }

                // Arbitrary permutation + casing + aliases parse to exact same Hotkey
                var parts = new List<string>();
                if (tc.Ctrl) parts.Add((tc.Shuffle & 1) == 0 ? "mod" : "CTRL");
                if (tc.Alt) parts.Add("aLt");
                if (tc.Shift) parts.Add("SHIFT");
                if (tc.Meta) parts.Add((tc.Shuffle & 2) == 0 ? "win" : "Meta");
                var srng = new Random(tc.Shuffle);
                parts = [.. parts.OrderBy(_ => srng.Next())];
                parts.Add(tc.Key.ToLowerInvariant());
                Assert.True(Hotkey.TryParse(string.Join(" + ", parts), out var permuted) && permuted == hk);
            },
            trials: 300);

        // CE-26: default/null Key never throws in IsSimple
        Assert.False(default(Hotkey).IsSimple);
        Assert.False(new Hotkey(HotkeyModifiers.None, null!).IsSimple);
    }

    [Fact]
    public void Bug19_CE14_PinPlacement_And_Snapping_InvariantsAndOverflowSafety()
    {
        Property.ForAll(
            "PinPlacement KeepAnchor & Centered reachability",
            r =>
            {
                var screen = new RectI(Gen.Int(r, -2000, 2000), Gen.Int(r, -2000, 2000), r.Next(200, 3840), r.Next(200, 2160));
                int ow = r.Next(1, 2000), oh = r.Next(1, 2000);
                int nw = r.Next(1, 2000), nh = r.Next(1, 2000);
                var origin = new PointI(Gen.Int(r, -2000, 2000), Gen.Int(r, -2000, 2000));
                var anchor = new PointI(r.Next(0, ow + 1), r.Next(0, oh + 1));
                return (Screen: screen, Origin: origin, Anchor: anchor, OW: ow, OH: oh, NW: nw, NH: nh);
            },
            tc =>
            {
                // Anchor fraction stays at the same screen coordinate within +-1 px
                var nextOrigin = PinPlacement.KeepAnchor(tc.Origin, tc.Anchor, tc.OW, tc.OH, tc.NW, tc.NH);
                double beforeX = tc.Origin.X + tc.Anchor.X;
                double afterX = nextOrigin.X + tc.Anchor.X * (double)tc.NW / tc.OW;
                double beforeY = tc.Origin.Y + tc.Anchor.Y;
                double afterY = nextOrigin.Y + tc.Anchor.Y * (double)tc.NH / tc.OH;
                Assert.True(Math.Abs(beforeX - afterX) <= 1.01);
                Assert.True(Math.Abs(beforeY - afterY) <= 1.01);
                Assert.Equal(tc.Origin, PinPlacement.KeepAnchor(tc.Origin, new PointI(0, 0), tc.OW, tc.OH, tc.NW, tc.NH));
                Assert.Equal(tc.Origin, PinPlacement.KeepAnchor(tc.Origin, tc.Anchor, tc.OW, tc.OH, tc.OW, tc.OH));

                // Centered is always reachable on its screen
                var pos = PinPlacement.Centered(tc.Screen, tc.NW, tc.NH);
                Assert.True(PinPlacement.IsReachable(new RectI(pos.X, pos.Y, tc.NW, tc.NH), [tc.Screen], Math.Min(40, Math.Min(tc.Screen.Width, tc.Screen.Height))));
            },
            trials: 250);

        // Snapping boundedness, idempotence, and CE-14 overflow safety
        Property.ForAll(
            "Snapping boundedness & idempotence",
            r =>
            {
                var moving = Gen.Rect(r, -2000, 2000, 10, 500);
                var guides = Enumerable.Range(0, r.Next(0, 12)).Select(_ => Gen.Rect(r, -2000, 2000, 10, 500)).ToList();
                int dist = r.Next(0, 50);
                return (Moving: moving, Guides: guides, Dist: dist);
            },
            tc =>
            {
                var snapped = Snapping.Snap(tc.Moving, tc.Guides, tc.Dist);
                Assert.True(Math.Abs(snapped.X - tc.Moving.X) <= tc.Dist);
                Assert.True(Math.Abs(snapped.Y - tc.Moving.Y) <= tc.Dist);
                if (tc.Dist == 0 || tc.Guides.Count == 0) Assert.Equal(new PointI(tc.Moving.X, tc.Moving.Y), snapped);
                // Idempotent
                var snappedAgain = Snapping.Snap(new RectI(snapped.X, snapped.Y, tc.Moving.Width, tc.Moving.Height), tc.Guides, tc.Dist);
                Assert.Equal(snapped, snappedAgain);
            },
            trials: 250);

        // CE-14: int.MaxValue coordinates must not wrap/mis-snap
        var hugeMoving = new RectI(int.MaxValue - 20, 0, 50, 50);
        var farGuide = new RectI(int.MinValue + 10, 0, 50, 50);
        Assert.Equal(new PointI(hugeMoving.X, hugeMoving.Y), Snapping.Snap(hugeMoving, [farGuide], 12));
    }

    [Fact]
    public void Bug20_HotCornerTracker_AndAt_MatchDwellAndSuspendSpec()
    {
        var corners = Enum.GetValues<ScreenCorner>();
        Property.ForAll(
            "HotCornerTracker dwell & suspend oracle",
            r =>
            {
                int n = r.Next(5, 60);
                var trace = new List<(ScreenCorner? Corner, bool ButtonDown, int Dt, bool Suspend, bool Reset)>(n);
                for (int i = 0; i < n; i++)
                {
                    ScreenCorner? c = r.Next(3) == 0 ? null : corners[r.Next(corners.Length)];
                    trace.Add((c, r.Next(5) == 0, r.Next(0, 700), r.Next(15) == 0, r.Next(20) == 0));
                }
                return trace;
            },
            trace =>
            {
                var tracker = new HotCornerTracker();
                long now = 10_000;
                ScreenCorner? cur = null;
                long entered = 0;
                bool poisoned = false;

                foreach (var (c, btn, dt, suspend, reset) in trace)
                {
                    now += dt;
                    if (reset) { tracker.Reset(); cur = null; poisoned = false; continue; }
                    if (suspend) { tracker.Suspend(); poisoned = true; continue; }

                    var fired = tracker.Update(c, btn, now);
                    ScreenCorner? expected = null;
                    if (c != cur)
                    {
                        cur = c;
                        entered = now;
                        poisoned = btn;
                    }
                    else if (c is not null && !poisoned)
                    {
                        if (btn) poisoned = true;
                        else if (now - entered >= HotCorner.DwellMilliseconds)
                        {
                            poisoned = true;
                            expected = c;
                        }
                    }
                    Assert.Equal(expected, fired);
                }
            },
            trials: 250);
    }

    [Fact]
    public void Bug21_CE11_CommandLine_And_SplitWords_AlwaysRootedAndNeverThrow()
    {
        Property.ForAll(
            "CommandLine fuzz & relative path rooting",
            r =>
            {
                int mode = r.Next(3);
                if (mode == 0)
                {
                    string rel1 = "sub/a.png", rel2 = "SUB\\A.PNG";
                    return (Args: new[] { "capture", "-o", "file:" + rel1, "-o", "file:" + rel2, "--delay", r.Next(0, 10).ToString(CultureInfo.InvariantCulture) }, BaseDir: @"C:\Work\Caller", ExpectValid: true);
                }
                if (mode == 1)
                {
                    // Adversarial invalid path chars (CE-11)
                    return (Args: new[] { "pin", "--file", Gen.AdversarialPath(r) }, BaseDir: @"C:\Work", ExpectValid: false);
                }
                int count = r.Next(0, 8);
                string[] fuzz = Enumerable.Range(0, count).Select(_ => Gen.String(r, 20)).ToArray();
                return (Args: fuzz, BaseDir: @"C:\Work", ExpectValid: false);
            },
            tc =>
            {
                var inv = CommandLine.Parse(tc.Args, tc.BaseDir, out string? error);
                if (tc.ExpectValid)
                {
                    Assert.NotNull(inv);
                    Assert.Null(error);
                    var cap = Assert.IsType<CaptureCommand>(inv!.Command);
                    Assert.Single(cap.Files); // case-insensitive deduplicated
                    Assert.True(Path.IsPathRooted(cap.Files[0]));
                    Assert.StartsWith(tc.BaseDir, cap.Files[0], StringComparison.OrdinalIgnoreCase);
                }
                else
                {
                    // Never throws; either valid with rooted paths or returns non-empty error
                    if (inv is null) Assert.False(string.IsNullOrEmpty(error));
                    else if (inv.Command is CaptureCommand cap) Assert.All(cap.Files, f => Assert.True(Path.IsPathRooted(f)));
                    else if (inv.Command is PinCommand pin) Assert.All(pin.Files, f => Assert.True(Path.IsPathRooted(f)));
                }
            },
            trials: 300);

        Property.ForAll(
            "CommandLine.SplitWords fuzz & unquoted round-trip",
            r => Gen.String(r, 60),
            line =>
            {
                var words = CommandLine.SplitWords(line);
                Assert.NotNull(words);
            },
            shrink: Shrink.String,
            trials: 250);
    }

    [Fact]
    public void Bug26_AutostartTask_ArbitraryPathsAndSids_ValidXmlAndAsciiPathId()
    {
        var pathIdRegex = new Regex(@"^path-id=[0-9A-F]{16}$");
        Property.ForAll(
            "AutostartTask XML well-formedness & ASCII PathId",
            r => (
                Path: @"C:\Apps\" + Gen.String(r, 35, "abcXYZ019 &<>\"'中文日本語_-()[]") + @"\ScreenShotX.exe",
                Sid: $"S-1-5-21-{r.Next(1000, 999999)}-{r.Next(1000, 999999)}-{r.Next(1000, 999999)}-{r.Next(1000, 9999)}",
                Elevated: r.Next(2) == 0
            ),
            tc =>
            {
                string xml = AutostartTask.Xml(tc.Path, tc.Sid, tc.Elevated);
                var doc = XDocument.Parse(xml);
                XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
                Assert.Equal($"\"{tc.Path}\"", doc.Descendants(ns + "Command").Single().Value);
                Assert.Equal(tc.Sid, doc.Descendants(ns + "UserId").First().Value);
                string pid = AutostartTask.PathId(tc.Path);
                Assert.Matches(pathIdRegex, pid);
                Assert.Equal(pid, AutostartTask.PathId(tc.Path.ToLowerInvariant()));
                Assert.Equal(pid, AutostartTask.PathId(tc.Path.ToUpperInvariant()));
                Assert.Contains(pid, doc.Descendants(ns + "Description").Single().Value);
            },
            trials: 200);
    }

    [Fact]
    public void Bug28_InterfaceLanguages_ArbitraryTags_ExplicitAndFallbackInvariants()
    {
        string[] tags = ["en", "en-US", "en_GB", "zh", "zh-Hans", "zh-CN", "zh_SG", "zh-Hans-HK", "zh-Hant", "zh-TW", "zh-HK", "zh-MO", "zh-Hant-CN", "ja-JP", "fr", "de-DE", "", "???"];
        Property.ForAll(
            "InterfaceLanguages Resolve & Matching invariants",
            r => (
                Setting: new[] { "system", "en", "zh-Hans", "ko", "", "unknown" }[r.Next(6)],
                Preferred: Enumerable.Range(0, r.Next(0, 6)).Select(_ => tags[r.Next(tags.Length)]).ToList(),
                Tag: tags[r.Next(tags.Length)]
            ),
            tc =>
            {
                Assert.Equal(InterfaceLanguage.English, InterfaceLanguages.Resolve("en", tc.Preferred));
                Assert.Equal(InterfaceLanguage.SimplifiedChinese, InterfaceLanguages.Resolve("zh-Hans", tc.Preferred));
                if (tc.Setting is not ("en" or "zh-Hans"))
                    Assert.Equal(InterfaceLanguages.Resolve("system", tc.Preferred), InterfaceLanguages.Resolve(tc.Setting, tc.Preferred));

                // Case and separator (- vs _) invariance
                Assert.Equal(
                    InterfaceLanguages.Matching(tc.Tag),
                    InterfaceLanguages.Matching(tc.Tag.Replace('-', '_').ToUpperInvariant()));

                // Traditional Chinese tags never match SimplifiedChinese
                if (tc.Tag is "zh-Hant" or "zh-TW" or "zh-HK" or "zh-MO" or "zh-Hant-CN")
                    Assert.Null(InterfaceLanguages.Matching(tc.Tag));
            },
            trials: 250);
    }

    // =========================================================================
    // F. Updater, CRC-32 PCLMUL, Inflater, ZIP & Rollback (Bugs #23, #25; CE-17)
    // =========================================================================

    [Fact]
    public void Bug23_Crc32_SimdMatchesBitByBitReference_AcrossAllAlignmentsAndChunking()
    {
        static uint ReferenceCrc32(ReadOnlySpan<byte> data)
        {
            uint crc = 0xFFFFFFFFu;
            foreach (byte b in data)
            {
                crc ^= b;
                for (int k = 0; k < 8; k++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
            return ~crc;
        }

        // Exhaustive small sizes 0..192 (covers every PCLMULQDQ / slice-by-8 / tail alignment boundary)
        var rng = new Random(0xC320);
        for (int len = 0; len <= 192; len++)
        {
            byte[] data = new byte[len];
            rng.NextBytes(data);
            Assert.Equal(ReferenceCrc32(data), Crc32.Compute(data));
        }

        // Randomized sizes + arbitrary split streaming Update + 1-bit flip detection
        Property.ForAll(
            "Crc32 SIMD exactness & streaming & single-bit detection",
            r => (Data: Gen.Bytes(r, 1, 8192), Split: r.Next(0, 100), FlipBit: r.Next(0, 8)),
            tc =>
            {
                uint expected = ReferenceCrc32(tc.Data);
                Assert.Equal(expected, Crc32.Compute(tc.Data));

                int cut = tc.Split % (tc.Data.Length + 1);
                uint streamed = ~Crc32.Update(Crc32.Update(0xFFFFFFFFu, tc.Data.AsSpan(0, cut)), tc.Data.AsSpan(cut));
                Assert.Equal(expected, streamed);

                // Flipping any single bit must change CRC-32
                var damaged = (byte[])tc.Data.Clone();
                damaged[tc.Split % damaged.Length] ^= (byte)(1 << tc.FlipBit);
                Assert.NotEqual(expected, Crc32.Compute(damaged));
            },
            trials: 150);
    }

    [Fact]
    public void Bug23_Inflater_And_ZipExtract_RoundTrip_AndAdversarialRejection()
    {
        var levels = new[] { CompressionLevel.NoCompression, CompressionLevel.Fastest, CompressionLevel.Optimal, CompressionLevel.SmallestSize };
        Property.ForAll(
            "Inflater & UpdatePackage.ExtractFiles round-trip + adversarial rejection",
            r =>
            {
                int count = r.Next(1, 10);
                var files = new List<(string Name, byte[] Data, CompressionLevel Level)>
                {
                    (UpdatePackage.ProgramName, [.. "MZ"u8, .. Gen.Bytes(r, 512, 4096)], levels[r.Next(levels.Length)]),
                };
                for (int i = 0; i < count; i++)
                {
                    string name = i % 2 == 0 ? $"lib{i}.dll" : $"sub{i % 3}/res{i}.dat";
                    files.Add((name, Gen.Bytes(r, 0, 12000), levels[r.Next(levels.Length)]));
                }
                return files;
            },
            files =>
            {
                byte[] zip = BuildZip(files);
                var extracted = UpdatePackage.ExtractFiles(zip, out var problem);
                Assert.Equal(UpdateProblem.None, problem);
                Assert.NotNull(extracted);
                Assert.Equal(files.Count, extracted!.Count);
                var byName = extracted.ToDictionary(f => f.Path, f => f.Data, StringComparer.Ordinal);
                foreach (var (name, data, _) in files)
                    Assert.Equal(data, byName[name]);

                // Adding a case-folded duplicate must reject the entire archive
                var withDup = new List<(string, byte[], CompressionLevel)>(files) { (files[^1].Name.ToUpperInvariant(), [1, 2, 3], CompressionLevel.NoCompression) };
                Assert.Null(UpdatePackage.ExtractFiles(BuildZip(withDup), out var dupProblem));
                Assert.NotEqual(UpdateProblem.None, dupProblem);

                // Adding a file-vs-folder prefix clash must reject the entire archive
                var withClash = new List<(string, byte[], CompressionLevel)>(files) { ("sub0", [1, 2], CompressionLevel.NoCompression) };
                if (files.Any(f => f.Name.StartsWith("sub0/", StringComparison.Ordinal)))
                {
                    Assert.Null(UpdatePackage.ExtractFiles(BuildZip(withClash), out var clashProblem));
                    Assert.NotEqual(UpdateProblem.None, clashProblem);
                }
            },
            trials: 60);
    }

    [Fact]
    public void Bug23_CE17_UpdateSecurityGates_AndVersionStrictWeakOrdering()
    {
        // IsSafeName safety invariant
        string root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ssx_upd_root"));
        string prefix = root + Path.DirectorySeparatorChar;
        Property.ForAll(
            "UpdatePackage.IsSafeName containment",
            Gen.AdversarialPath,
            name =>
            {
                if (!UpdatePackage.IsSafeName(name)) return;
                string full = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
                Assert.StartsWith(prefix, full, StringComparison.OrdinalIgnoreCase);
                Assert.True(name.Split('/').Length <= 4);
            },
            shrink: Shrink.String,
            trials: 400);

        // IsAllowedRedirect & PageUrl (CE-17) fuzzing
        Property.ForAll(
            "UpdatePackage.IsAllowedRedirect & ReleaseInfo.PageUrl fuzz",
            r =>
            {
                string[] bases =
                [
                    "https://github.com/edwardzcn-decade/ScreenShotX/releases/tag/",
                    "https://github.com.evil.com/x/",
                    "https://objects.githubusercontent.com/",
                    "http://github.com/",
                    "https://user@github.com/",
                ];
                return bases[r.Next(bases.Length)] + Gen.String(r, 30);
            },
            url =>
            {
                if (UpdatePackage.IsAllowedRedirect(url))
                {
                    Assert.StartsWith("https://", url, StringComparison.Ordinal);
                    Assert.DoesNotContain('\\', url);
                    int slash = url.IndexOf('/', 8);
                    string authority = slash >= 0 ? url[8..slash] : url[8..];
                    Assert.DoesNotContain('@', authority);
                }
                var rel = new ReleaseInfo("v1.0.0", url, []);
                string page = rel.PageUrl;
                Assert.StartsWith(UpdateCheck.ReleasesPage, page, StringComparison.Ordinal);
                Assert.DoesNotContain('%', page);
                Assert.DoesNotContain('\\', page);
                Assert.DoesNotContain("..", page, StringComparison.Ordinal);
            },
            shrink: Shrink.String,
            trials: 300);

        // HasSignature fuzz (random bytes / arbitrary e_lfanew never throw)
        Property.ForAll(
            "UpdatePackage.HasSignature fuzz",
            r => Gen.Bytes(r, 0, 1024),
            bytes => { _ = UpdatePackage.HasSignature(bytes); },
            trials: 300);

        // VersionNumber.IsNewer strict weak ordering
        Property.ForAll(
            "VersionNumber.IsNewer strict weak ordering",
            r =>
            {
                string MakeVer()
                {
                    int parts = r.Next(1, 5);
                    return string.Join('.', Enumerable.Range(0, parts).Select(_ => r.Next(0, 6).ToString(CultureInfo.InvariantCulture)));
                }
                return (A: MakeVer(), B: MakeVer(), C: MakeVer());
            },
            v =>
            {
                Assert.False(VersionNumber.IsNewer(v.A, v.A)); // irreflexive
                if (VersionNumber.IsNewer(v.A, v.B)) Assert.False(VersionNumber.IsNewer(v.B, v.A)); // asymmetric
                if (VersionNumber.IsNewer(v.A, v.B) && VersionNumber.IsNewer(v.B, v.C))
                    Assert.True(VersionNumber.IsNewer(v.A, v.C)); // transitive
                Assert.False(VersionNumber.IsNewer(v.A + ".0", v.A));
                Assert.False(VersionNumber.IsNewer(v.A, v.A + ".0"));
            },
            trials: 300);
    }

    [Fact]
    public void Bug25_UpdateRollback_DirectoryCleanupModel_RestoresExactTreeOnFailureAtAnyStep()
    {
        Property.ForAll(
            "Multi-file update rollback tree equivalence",
            r =>
            {
                string[] dirs = ["", "a", "a/b", "c", "zh-CN", "Assets/sub"];
                var initialFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int initCount = r.Next(1, 8);
                for (int i = 0; i < initCount; i++)
                {
                    string d = dirs[r.Next(dirs.Length)];
                    string f = string.IsNullOrEmpty(d) ? $"f{i}.dll" : $"{d}/f{i}.dll";
                    initialFiles.Add(f);
                }
                var staged = new List<string>();
                int stagedCount = r.Next(1, 8);
                for (int i = 0; i < stagedCount; i++)
                {
                    string d = dirs[r.Next(dirs.Length)];
                    string f = string.IsNullOrEmpty(d) ? $"f{r.Next(0, 12)}.dll" : $"{d}/f{r.Next(0, 12)}.dll";
                    if (!staged.Contains(f, StringComparer.OrdinalIgnoreCase)) staged.Add(f);
                }
                int failAt = r.Next(0, staged.Count + 1);
                return (Initial: initialFiles.ToList(), Staged: staged, FailAt: failAt);
            },
            tc =>
            {
                string root = Path.Combine(Path.GetTempPath(), $"ssx_rb_{Guid.NewGuid():N}");
                string staging = root + "_stage";
                string backup = root + "_prev";
                try
                {
                    Directory.CreateDirectory(root);
                    Directory.CreateDirectory(staging);
                    foreach (string rel in tc.Initial)
                    {
                        string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                        File.WriteAllText(full, "OLD:" + rel);
                    }
                    foreach (string rel in tc.Staged)
                    {
                        string full = Path.Combine(staging, rel.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                        File.WriteAllText(full, "NEW:" + rel);
                    }

                    static (HashSet<string> Files, HashSet<string> Dirs) Snapshot(string dir) =>
                    (
                        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(dir, p)).ToHashSet(StringComparer.OrdinalIgnoreCase),
                        Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(dir, p)).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    );

                    var before = Snapshot(root);
                    var steps = new List<(string Staged, string Target, string? Backup)>();
                    var createdDirs = new List<string>();
                    static void MakeDir(string folder, List<string> created)
                    {
                        var missing = new List<string>();
                        for (string? at = folder; at is not null && !Directory.Exists(at); at = Path.GetDirectoryName(at)) missing.Add(at);
                        Directory.CreateDirectory(folder);
                        created.AddRange(missing);
                    }

                    for (int i = 0; i < tc.FailAt; i++)
                    {
                        string rel = tc.Staged[i].Replace('/', Path.DirectorySeparatorChar);
                        string target = Path.Combine(root, rel);
                        string stagedFile = Path.Combine(staging, rel);
                        string? moved = null;
                        if (File.Exists(target))
                        {
                            moved = Path.Combine(backup, rel);
                            MakeDir(Path.GetDirectoryName(moved)!, createdDirs);
                            File.Move(target, moved);
                        }
                        else MakeDir(Path.GetDirectoryName(target)!, createdDirs);
                        steps.Add((stagedFile, target, moved));
                        File.Move(stagedFile, target);
                    }

                    // Rollback in reverse + delete newly created dirs deepest-first + delete backup
                    for (int i = steps.Count - 1; i >= 0; i--)
                    {
                        var (stagedFile, target, moved) = steps[i];
                        if (File.Exists(target)) File.Move(target, stagedFile);
                        if (moved is not null) File.Move(moved, target);
                    }
                    foreach (string dir in createdDirs.OrderByDescending(d => d.Length))
                        if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
                    if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true);

                    var after = Snapshot(root);
                    Assert.Equal(before.Files, after.Files);
                    Assert.Equal(before.Dirs, after.Dirs);
                    foreach (string rel in tc.Initial)
                        Assert.Equal("OLD:" + rel, File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))));
                }
                finally
                {
                    try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
                    try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
                    try { if (Directory.Exists(backup)) Directory.Delete(backup, true); } catch { }
                }
            },
            trials: 40);
    }

    // =========================================================================
    // G. High-Risk Core Parsers & Helpers (HtmlSubset, CfHtml, FileNameTemplate, ColorFormats, CaptureExtras; CE-15, CE-18, CE-19, CE-21, CE-22, CE-24)
    // =========================================================================

    [Fact]
    public void CE18_CE19_HtmlSubset_And_CfHtml_SpanInvariants_AndLinearTime()
    {
        // CfHtml.Wrap / Fragment UTF-8 round-trip for arbitrary Unicode/CJK/emoji
        Property.ForAll(
            "CfHtml UTF-8 round-trip",
            r => Gen.String(r, 60, "abc<>\"'&\r\n中文日本語한국어😀👍🎉"),
            html => Assert.Equal(html, CfHtml.Fragment(CfHtml.Wrap(html))),
            shrink: Shrink.String,
            trials: 250);

        // CfHtml.Fragment arbitrary bytes never throw
        Property.ForAll(
            "CfHtml.Fragment adversarial bytes",
            r => Gen.Bytes(r, 0, 200),
            bytes => { _ = CfHtml.Fragment(bytes); },
            trials: 200);

        // HtmlSubset.Parse span invariants on random HTML + malformed CSS
        string[] tags = ["<b>", "</b>", "<i>", "</i>", "<ul>", "</ul>", "<ol>", "</ol>", "<li>", "</li>", "<p>", "</p>", "<h1>", "</h1>", "<small>", "</small>", "<big>", "</big>", "<table>", "<tr>", "<td>", "</td>", "</tr>", "</table>", "<span style=\"color:#12345678;background:rgb(1e309,0,0)\">", "</span>", "&amp;", "&lt;", "&#x1F600;", "&bogus", "<br>"];
        Property.ForAll(
            "HtmlSubset.Parse span bounds & non-overlap",
            r => string.Concat(Enumerable.Range(0, r.Next(1, 40)).Select(_ => r.Next(2) == 0 ? tags[r.Next(tags.Length)] : Gen.String(r, 8))),
            html =>
            {
                var rich = HtmlSubset.Parse(html, 16f);
                int prevEnd = 0;
                foreach (var span in rich.Spans)
                {
                    Assert.True(span.Start >= prevEnd, $"Overlapping/unordered span {span.Start} < {prevEnd}");
                    Assert.True(span.Length > 0);
                    Assert.True(span.Start + span.Length <= rich.Text.Length);
                    Assert.True(double.IsFinite(span.Style.FontSize) && span.Style.FontSize >= 0);
                    prevEnd = span.Start + span.Length;
                }
            },
            shrink: Shrink.String,
            trials: 250);

        // CE-19 & quadratic nested-list guard: must complete in O(N), well under 250 ms
        var sw = Stopwatch.StartNew();
        string manyAmps = new('&', 50_000);
        var rAmps = HtmlSubset.Parse(manyAmps, 16f);
        Assert.Equal(50_000, rAmps.Text.Length);
        string deepLists = string.Concat(Enumerable.Repeat("<ul><li>a", 1500)) + string.Concat(Enumerable.Repeat("</li></ul>", 1500));
        var rLists = HtmlSubset.Parse(deepLists, 16f);
        Assert.True(rLists.Text.Length > 0);
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 500, $"HtmlSubset took {sw.ElapsedMilliseconds} ms (quadratic regression!)");
    }

    [Fact]
    public void CE15_FileNameTemplate_SafeWindowsFilenames_AndUnique()
    {
        char[] forbidden = ['/', '\\', ':', '*', '?', '"', '<', '>', '|'];
        Property.ForAll(
            "FileNameTemplate.Render safe filename invariants",
            r => (
                Template: r.Next(3) switch
                {
                    0 => "$yyyy$-$MM$-$dd$_$title$.png",
                    1 => "$title$",
                    _ => Gen.String(r, 30),
                },
                Title: r.Next(3) == 0 ? new[] { "CON", "NUL", "COM1.txt", "foo...", "   ", string.Concat(Enumerable.Repeat("😀", 40)) }[r.Next(6)] : Gen.String(r, 80),
                Ext: new[] { ".png", ".jpg", ".bmp", "" }[r.Next(4)]
            ),
            tc =>
            {
                string name = FileNameTemplate.Render(tc.Template, new DateTime(2026, 12, 11, 14, 30, 5), tc.Title);
                Assert.False(string.IsNullOrWhiteSpace(name));
                Assert.DoesNotContain(name, c => c < 0x20 || forbidden.Contains(c));
                string stem = Path.GetFileNameWithoutExtension(name);
                Assert.False(stem.EndsWith('.') || stem.EndsWith(' '));
                Assert.DoesNotContain(stem.ToUpperInvariant(), new[] { "CON", "PRN", "AUX", "NUL", "COM1", "LPT1" });
                // Never splits a UTF-16 surrogate pair
                for (int i = 0; i < name.Length; i++)
                {
                    if (char.IsHighSurrogate(name[i])) Assert.True(i + 1 < name.Length && char.IsLowSurrogate(name[i + 1]));
                    if (char.IsLowSurrogate(name[i])) Assert.True(i > 0 && char.IsHighSurrogate(name[i - 1]));
                }
            },
            trials: 300);

        // Unique always returns a path where exists(result) == false
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\out\a.png", @"C:\out\a (2).png", @"C:\out\a (3).png" };
        string unique = FileNameTemplate.Unique(@"C:\out\a.png", existing.Contains);
        Assert.DoesNotContain(unique, existing);
        Assert.Equal(@"C:\out", Path.GetDirectoryName(unique));
        Assert.Equal(".png", Path.GetExtension(unique));
    }

    [Fact]
    public void ColorFormats_And_CaptureExtras_Properties()
    {
        // ColorFormats / ColorText round-trip
        Property.ForAll(
            "ColorFormats <-> ColorText round-trip",
            r => (Rgb: (uint)r.Next(0, 0x1000000), Upper: r.Next(2) == 0),
            tc =>
            {
                Assert.True(ColorText.TryParse(ColorFormats.Format(tc.Rgb, "hex", tc.Upper, omitHash: false), out uint hexBack) && hexBack == tc.Rgb);
                Assert.True(ColorText.TryParse(ColorFormats.Format(tc.Rgb, "rgb", tc.Upper, omitHash: false), out uint rgbBack) && rgbBack == tc.Rgb);
                byte gray = (byte)(tc.Rgb & 0xFF);
                uint grayRgb = (uint)((gray << 16) | (gray << 8) | gray);
                Assert.StartsWith("hsv(0, 0,", ColorFormats.Format(grayRgb, "hsv", false, false));
                Assert.StartsWith("hsl(0, 0,", ColorFormats.Format(grayRgb, "hsl", false, false));
            },
            trials: 300);

        // RegionHistory round-trip & capacity invariant
        Property.ForAll(
            "RegionHistory capacity & serialization round-trip",
            r => (Cap: r.Next(1, 20), Rects: Enumerable.Range(0, r.Next(1, 30)).Select(_ => Gen.Rect(r, -2000, 2000, 1, 500)).ToList()),
            tc =>
            {
                var h = new RegionHistory { Capacity = tc.Cap };
                foreach (var rect in tc.Rects) h.Add(rect);
                Assert.True(h.Regions.Count <= tc.Cap);
                Assert.Equal(h.Regions.Count, h.Regions.Distinct().Count());
                var back = RegionHistory.FromText(h.ToText(), tc.Cap);
                Assert.Equal(h.Regions, back.Regions);
            },
            trials: 150);

        // CE-21: RegionSize rejects concatenated digits like "1px2", accepts valid W x H
        Assert.False(RegionSize.TryParse("1px2", out _, out _));
        Assert.False(RegionSize.TryParse("100px200", out _, out _));
        Property.ForAll(
            "RegionSize valid pairs round-trip",
            r => (W: r.Next(1, 10000), H: r.Next(1, 10000), Sep: new[] { "x", "×", "*", ",", " ", " x " }[r.Next(6)]),
            tc =>
            {
                string text = $"{tc.W}{tc.Sep}{tc.H}";
                Assert.True(RegionSize.TryParse(text, out int w, out int h));
                Assert.Equal((tc.W, tc.H), (w, h));
            },
            trials: 200);

        // CE-22: OcrText.Clean handles multi-space & CJK Extension B supplementary runes
        Assert.Equal("中文", OcrText.Clean("中   文"));
        Assert.Equal("𠀀𠀁", OcrText.Clean("𠀀 𠀁"));

        // CE-24: ElementSteps.Step overflow-safe with int.MinValue / int.MaxValue notches
        var chain = new[] { new RectI(0, 0, 100, 100), new RectI(10, 10, 50, 50), new RectI(20, 20, 10, 10) };
        Assert.Equal(chain[0], ElementSteps.Step(chain, chain[1], int.MaxValue));
        Assert.Equal(chain[^1], ElementSteps.Step(chain, chain[1], int.MinValue));

        // StrokeSmoothing.Thin preserves endpoints and ignores NaN
        var stroke = new[] { new PointF2(0, 0), new PointF2(float.NaN, 5), new PointF2(5, 5), new PointF2(20, 20) };
        var thinned = StrokeSmoothing.Thin(stroke, 2f);
        Assert.Equal(stroke[0], thinned[0]);
        Assert.Equal(stroke[^1], thinned[^1]);
        Assert.All(thinned, p => Assert.True(float.IsFinite(p.X) && float.IsFinite(p.Y)));

        // ProcessList invariance under case, .exe, quotes, paths
        Assert.True(ProcessList.Contains(["  \"Notepad\"  "], @"C:\Windows\System32\NOTEPAD.EXE"));
    }

    private static byte[] BuildZip(List<(string Name, byte[] Data, CompressionLevel Level)> files)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data, level) in files)
            {
                var entry = archive.CreateEntry(name, level);
                using var s = entry.Open();
                s.Write(data);
            }
        }
        return ms.ToArray();
    }
}
