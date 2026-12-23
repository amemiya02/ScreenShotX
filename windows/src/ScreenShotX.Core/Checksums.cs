using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace ScreenShotX.Core;

/// <summary>
/// ISO 3309 / IEEE 802.3 CRC-32 (polynomial 0xEDB88320), used by ZIP archives and PNG chunks.
/// Uses Intel carryless-multiply (PCLMULQDQ) folding when available (~27 GB/s) and slice-by-8 otherwise.
/// </summary>
public static unsafe class Crc32
{
    private static readonly uint[] Slice8 = MakeSlice8Table();

    public static uint Compute(ReadOnlySpan<byte> data) => ~Update(0xFFFFFFFFu, data);

    /// <summary>Updates a running (pre-inverted, initially 0xFFFFFFFF) CRC-32 state with more bytes.</summary>
    public static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return crc;
        fixed (byte* p = data)
        {
            if (Pclmulqdq.IsSupported && Sse41.IsSupported && data.Length >= 64)
                return UpdatePclmul(crc, p, data.Length);
            return UpdateSlice8(crc, p, data.Length);
        }
    }

    private static uint UpdatePclmul(uint crc, byte* p, int len)
    {
        var k1k2 = Vector128.Create(0x00000001_54442BD4UL, 0x00000001_C6E41596UL);
        var k3k4 = Vector128.Create(0x00000001_751997D0UL, 0x00000000_CCAA009EUL);
        var k5k6 = Vector128.Create(0x00000001_63CD6124UL, 0x00000000_00000000UL);
        var ru = Vector128.Create(0x00000001_F7011641UL, 0x00000001_DB710641UL);

        var x0 = Sse2.Xor(Sse2.LoadVector128(p).AsUInt64(), Vector128.Create((ulong)crc, 0UL));
        var x1 = Sse2.LoadVector128(p + 16).AsUInt64();
        var x2 = Sse2.LoadVector128(p + 32).AsUInt64();
        var x3 = Sse2.LoadVector128(p + 48).AsUInt64();
        p += 64;
        len -= 64;

        while (len >= 64)
        {
            x0 = Fold4(x0, Sse2.LoadVector128(p).AsUInt64(), k1k2);
            x1 = Fold4(x1, Sse2.LoadVector128(p + 16).AsUInt64(), k1k2);
            x2 = Fold4(x2, Sse2.LoadVector128(p + 32).AsUInt64(), k1k2);
            x3 = Fold4(x3, Sse2.LoadVector128(p + 48).AsUInt64(), k1k2);
            p += 64;
            len -= 64;
        }

        x1 = Fold4(x0, x1, k3k4);
        x2 = Fold4(x1, x2, k3k4);
        x3 = Fold4(x2, x3, k3k4);

        while (len >= 16)
        {
            x3 = Fold4(x3, Sse2.LoadVector128(p).AsUInt64(), k3k4);
            p += 16;
            len -= 16;
        }

        // Fold 128 bits -> 64 bits -> 32 bits (Barrett reduction).
        var lo = Pclmulqdq.CarrylessMultiply(x3, k3k4, 0x10);
        var hi = Sse2.ShiftRightLogical128BitLane(x3.AsByte(), 8).AsUInt64();
        var x64 = Sse2.Xor(lo, hi);

        var mask32 = Vector128.Create(0x00000000_FFFFFFFFUL, 0UL);
        var t1 = Pclmulqdq.CarrylessMultiply(Sse2.And(x64, mask32), k5k6, 0x00);
        var t2 = Sse2.ShiftRightLogical128BitLane(x64.AsByte(), 4).AsUInt64();
        x64 = Sse2.Xor(t1, t2);

        var b1 = Pclmulqdq.CarrylessMultiply(Sse2.And(x64, mask32), ru, 0x00);
        var b2 = Pclmulqdq.CarrylessMultiply(Sse2.And(b1, mask32), ru, 0x10);
        crc = Sse2.Xor(x64, b2).AsUInt32().GetElement(1);

        return len > 0 ? UpdateSlice8(crc, p, len) : crc;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ulong> Fold4(Vector128<ulong> acc, Vector128<ulong> next, Vector128<ulong> k) =>
        Sse2.Xor(Sse2.Xor(Pclmulqdq.CarrylessMultiply(acc, k, 0x00), Pclmulqdq.CarrylessMultiply(acc, k, 0x11)), next);

    private static uint UpdateSlice8(uint crc, byte* p, int len)
    {
        fixed (uint* t = Slice8)
        {
            while (len >= 8)
            {
                crc ^= *(uint*)p;
                uint hi = *(uint*)(p + 4);
                crc = t[7 * 256 + (crc & 0xFF)] ^ t[6 * 256 + ((crc >> 8) & 0xFF)]
                    ^ t[5 * 256 + ((crc >> 16) & 0xFF)] ^ t[4 * 256 + (crc >> 24)]
                    ^ t[3 * 256 + (hi & 0xFF)] ^ t[2 * 256 + ((hi >> 8) & 0xFF)]
                    ^ t[1 * 256 + ((hi >> 16) & 0xFF)] ^ t[0 * 256 + (hi >> 24)];
                p += 8;
                len -= 8;
            }
            while (len-- > 0)
                crc = t[(crc ^ *p++) & 0xFF] ^ (crc >> 8);
        }
        return crc;
    }

    private static uint[] MakeSlice8Table()
    {
        var table = new uint[8 * 256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        for (int n = 0; n < 256; n++)
        {
            uint c = table[n];
            for (int slice = 1; slice < 8; slice++)
            {
                c = table[c & 0xFF] ^ (c >> 8);
                table[slice * 256 + n] = c;
            }
        }
        return table;
    }
}

/// <summary>Adler-32, the check value at the end of a zlib stream (RFC 1950), as PNG pictures have it.</summary>
public static class Adler32
{
    private const uint Modulus = 65521;
    // The most bytes that can be added up before the 32-bit sums would overflow.
    private const int Run = 5552;

    public static uint Compute(ReadOnlySpan<byte> data)
    {
        uint a = 1, b = 0;
        while (data.Length > 0)
        {
            var part = data[..Math.Min(data.Length, Run)];
            data = data[part.Length..];
            foreach (byte value in part)
            {
                a += value;
                b += a;
            }
            a %= Modulus;
            b %= Modulus;
        }
        return b << 16 | a;
    }

    /// <summary>The value of two pieces of data one after the other, from the value of each.</summary>
    public static uint Combine(uint first, uint second, long secondLength)
    {
        ulong a1 = first & 0xFFFF, b1 = first >> 16, a2 = second & 0xFFFF, b2 = second >> 16;
        // The first piece's sum counts once more for every byte of the second; its starting 1 must not count twice.
        ulong length = (ulong)(secondLength % Modulus);
        ulong a = (a1 + a2 + Modulus - 1) % Modulus;
        ulong b = (b1 + b2 + length * (a1 + Modulus - 1)) % Modulus;
        return (uint)(b << 16 | a);
    }
}
