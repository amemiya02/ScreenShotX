namespace ScreenShotX.App;

/// <summary>
/// A small animated GIF, written by hand: 40×30, all red for 50 ms, then a yellow 20×10 piece at
/// (10,5) over it whose time is too short to be meant (it is shown for 100 ms). For the self-test
/// and the unit tests.
/// </summary>
internal static class SampleGif
{
    internal static byte[] TwoFrames()
    {
        var file = new List<byte>();
        void Word(int value)
        {
            file.Add((byte)value);
            file.Add((byte)(value >> 8));
        }
        void Image(int left, int top, int width, int height, byte colour, int delay)
        {
            file.AddRange([0x21, 0xF9, 0x04, 0x04]);
            Word(delay);
            file.AddRange([0x00, 0x00, 0x2C]);
            Word(left);
            Word(top);
            Word(width);
            Word(height);
            file.AddRange([0x00, 0x07]);
            // Codes of eight bits, with the table cleared often enough that they never grow:
            // every pixel is then one byte and nothing is compressed.
            var codes = new List<byte>();
            for (int i = 0; i < width * height; i++)
            {
                if (i % 100 == 0) codes.Add(0x80);
                codes.Add(colour);
            }
            codes.Add(0x81);
            for (int i = 0; i < codes.Count; i += 255)
            {
                int length = Math.Min(255, codes.Count - i);
                file.Add((byte)length);
                file.AddRange(codes.GetRange(i, length));
            }
            file.Add(0x00);
        }

        file.AddRange("GIF89a"u8.ToArray());
        Word(40);
        Word(30);
        file.AddRange([0xF6, 0x00, 0x00]);
        var palette = new byte[128 * 3];
        (palette[3], palette[4], palette[5]) = (0xFF, 0x00, 0x00);
        (palette[6], palette[7], palette[8]) = (0xFF, 0xFF, 0x00);
        file.AddRange(palette);
        file.AddRange([0x21, 0xFF, 0x0B]);
        file.AddRange("NETSCAPE2.0"u8.ToArray());
        file.AddRange([0x03, 0x01, 0x00, 0x00, 0x00]);
        Image(0, 0, 40, 30, 1, 5);
        Image(10, 5, 20, 10, 2, 1);
        file.Add(0x3B);
        return [.. file];
    }
}
