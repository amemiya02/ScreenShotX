# Draws the program's icon file, windows/src/ScreenShotX.App/app.ico, which the build puts into
# ScreenShotX.exe so Explorer, the taskbar and shortcuts show it. The drawing is the same as
# TrayIcon.cs makes at run time for the tray; run this again after changing the mark there.
#
#   pwsh windows/tools/make-icon.ps1
param([string]$Out = (Join-Path (Split-Path $PSScriptRoot -Parent) 'src/ScreenShotX.App/app.ico'))

$ErrorActionPreference = 'Stop'
Add-Type @"
using System; using System.IO; using System.Collections.Generic;
public static class IconFile {
  const uint Top = 0x3D8BFF, Bottom = 0x1F66E0; const int Samples = 4;

  static bool Rounded(float x, float y, float l, float t, float r, float b, float radius) {
    if (x < l || x >= r || y < t || y >= b) return false;
    float cx = Math.Min(Math.Max(x, l + radius), r - radius), cy = Math.Min(Math.Max(y, t + radius), b - radius);
    float dx = x - cx, dy = y - cy; return dx * dx + dy * dy <= radius * radius;
  }
  static bool Corner(float x, float y, float size, float inset, float thick, float arm) {
    float lo = inset, hi = size - inset;
    bool onL = x >= lo && x < lo + thick, onR = x >= hi - thick && x < hi, onT = y >= lo && y < lo + thick, onB = y >= hi - thick && y < hi;
    bool nL = x >= lo && x < lo + arm, nR = x >= hi - arm && x < hi, nT = y >= lo && y < lo + arm, nB = y >= hi - arm && y < hi;
    return ((onL || onR) && (nT || nB)) || ((onT || onB) && (nL || nR));
  }
  static uint Mix(uint a, uint b, float t) {
    uint v = 0;
    foreach (int s in new[] { 16, 8, 0 }) {
      float x = (a >> s) & 0xFF, y = (b >> s) & 0xFF;
      v |= (uint)Math.Min(Math.Max((float)Math.Round(x + (y - x) * t), 0f), 255f) << s;
    }
    return v;
  }

  // One picture as an icon entry: a 32-bit bottom-up bitmap, straight alpha, then an empty mask.
  static byte[] Entry(int size) {
    float radius = size * 0.24f, inset = Math.Max(3f, size * 0.22f), thick = Math.Max(1.5f, size * 0.095f), arm = size * 0.2f, dot = Math.Max(2f, size * 0.16f);
    int maskRow = (size + 31) / 32 * 4;
    var ms = new MemoryStream(); var w = new BinaryWriter(ms);
    w.Write(40); w.Write(size); w.Write(size * 2); w.Write((short)1); w.Write((short)32); w.Write(0); w.Write(size * size * 4 + maskRow * size); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
    for (int y = size - 1; y >= 0; y--)
      for (int x = 0; x < size; x++) {
        float tile = 0, mark = 0;
        for (int sy = 0; sy < Samples; sy++) for (int sx = 0; sx < Samples; sx++) {
          float px = x + (sx + 0.5f) / Samples, py = y + (sy + 0.5f) / Samples;
          if (!Rounded(px, py, 0, 0, size, size, radius)) continue;
          tile++;
          if (Corner(px, py, size, inset, thick, arm) || Rounded(px, py, (size - dot) / 2, (size - dot) / 2, (size + dot) / 2, (size + dot) / 2, dot * 0.3f)) mark++;
        }
        if (tile == 0) { w.Write(0u); continue; }
        uint rgb = Mix(Mix(Top, Bottom, (y + 0.5f) / size), 0xFFFFFF, mark / tile);
        w.Write(((uint)(tile / (Samples * Samples) * 255 + 0.5f) << 24) | rgb);
      }
    w.Write(new byte[maskRow * size]);
    return ms.ToArray();
  }

  public static void Write(string path, int[] sizes) {
    var entries = new List<byte[]>(); foreach (int s in sizes) entries.Add(Entry(s));
    using (var w = new BinaryWriter(File.Create(path))) {
      w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
      int offset = 6 + 16 * sizes.Length;
      for (int i = 0; i < sizes.Length; i++) {
        w.Write((byte)(sizes[i] & 0xFF)); w.Write((byte)(sizes[i] & 0xFF)); w.Write((byte)0); w.Write((byte)0);
        w.Write((short)1); w.Write((short)32); w.Write(entries[i].Length); w.Write(offset);
        offset += entries[i].Length;
      }
      foreach (var e in entries) w.Write(e);
    }
  }
}
"@
[IconFile]::Write([IO.Path]::GetFullPath($Out), @(16, 20, 24, 32, 40, 48, 64, 256))
"Wrote $Out ($((Get-Item $Out).Length) bytes)"
