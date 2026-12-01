using System.Drawing;
using System.Drawing.Imaging;

/// <summary>
/// Küçük, bağımlılıksız animasyonlu GIF yazıcı (GIF89a + LZW). Piksel-art için: renkler birebir korunur
/// (en fazla 255 renk), yarı saydam pikseller (alpha &lt; 128, ör. gölge) saydam olur. Sonsuz döngü.
/// </summary>
internal static class Gif
{
    public static void Write(string path, IReadOnlyList<Bitmap> frames, int delayCentiseconds)
    {
        int w = frames[0].Width, h = frames[0].Height;

        // Palet: 0 = saydam, sonra karelerdeki tüm opak renkler.
        var palette = new List<int> { 0 };
        var index = new Dictionary<int, byte>();
        var pixels = new List<byte[]>();
        foreach (var f in frames)
        {
            var px = new byte[w * h];
            var data = f.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var raw = new int[w * h];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, raw, 0, raw.Length);
            f.UnlockBits(data);
            for (int i = 0; i < raw.Length; i++)
            {
                int argb = raw[i];
                if ((uint)argb >> 24 < 128) { px[i] = 0; continue; }
                int rgb = argb & 0xFFFFFF;
                if (!index.TryGetValue(rgb, out byte k))
                {
                    if (palette.Count >= 256) throw new InvalidOperationException("GIF için 255'ten fazla renk");
                    k = (byte)palette.Count;
                    palette.Add(rgb);
                    index[rgb] = k;
                }
                px[i] = k;
            }
            pixels.Add(px);
        }

        int bits = 1;
        while ((1 << bits) < palette.Count) bits++;
        int minCode = Math.Max(2, bits);

        using var s = new BinaryWriter(File.Create(path));
        s.Write("GIF89a"u8.ToArray());
        s.Write((ushort)w); s.Write((ushort)h);
        s.Write((byte)(0x80 | 0x70 | (bits - 1))); s.Write((byte)0); s.Write((byte)0);
        for (int i = 0; i < 1 << bits; i++)
        {
            int c = i < palette.Count ? palette[i] : 0;
            s.Write((byte)(c >> 16)); s.Write((byte)(c >> 8)); s.Write((byte)c);
        }
        // Sonsuz döngü (NETSCAPE2.0)
        s.Write(new byte[] { 0x21, 0xFF, 0x0B }); s.Write("NETSCAPE2.0"u8.ToArray()); s.Write(new byte[] { 3, 1, 0, 0, 0 });

        foreach (var px in pixels)
        {
            // Grafik denetimi: her karede arka plana dön (disposal 2), 0 saydam.
            s.Write(new byte[] { 0x21, 0xF9, 4, (2 << 2) | 1 }); s.Write((ushort)delayCentiseconds); s.Write((byte)0); s.Write((byte)0);
            s.Write((byte)0x2C); s.Write((ushort)0); s.Write((ushort)0); s.Write((ushort)w); s.Write((ushort)h); s.Write((byte)0);
            s.Write((byte)minCode);
            WriteLzw(s, px, minCode);
            s.Write((byte)0);
        }
        s.Write((byte)0x3B);
    }

    private static void WriteLzw(BinaryWriter s, byte[] px, int minCode)
    {
        int clear = 1 << minCode, eoi = clear + 1;
        var dict = new Dictionary<int, int>();
        int codeSize = minCode + 1, next = eoi + 1;
        var block = new List<byte>(255);
        int acc = 0, accBits = 0;

        void Emit(int code)
        {
            acc |= code << accBits;
            accBits += codeSize;
            while (accBits >= 8)
            {
                block.Add((byte)acc);
                acc >>= 8; accBits -= 8;
                if (block.Count == 255) { s.Write((byte)255); s.Write(block.ToArray()); block.Clear(); }
            }
        }

        Emit(clear);
        int prefix = px[0];
        for (int i = 1; i < px.Length; i++)
        {
            int k = px[i];
            int key = (prefix << 8) | k;
            if (dict.TryGetValue(key, out int code)) { prefix = code; continue; }
            Emit(prefix);
            if (next < 4096)
            {
                dict[key] = next++;
                if (next > (1 << codeSize) && codeSize < 12) codeSize++;
            }
            else
            {
                Emit(clear);
                dict.Clear();
                codeSize = minCode + 1;
                next = eoi + 1;
            }
            prefix = k;
        }
        Emit(prefix);
        Emit(eoi);
        if (accBits > 0) block.Add((byte)acc);
        if (block.Count > 0) { s.Write((byte)block.Count); s.Write(block.ToArray()); }
    }
}
