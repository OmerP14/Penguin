using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Penguin;

/// <summary>Sprite sheet'teki satırlar (yukarıdan aşağı).</summary>
internal enum Anim { Idle = 0, Walk = 1, Sleep = 2, Happy = 3, Music = 4, Read = 5, Code = 6, Kiss = 7, Friend = 8, Wander = 9, Dance = 10, Sneeze = 11, Fish = 12, Gum = 13, Juggle = 14 }

/// <summary>
/// penguin.png sprite sheet'ini (exe'ye gömülü) açılışta bir kez yükler, tüm kareleri
/// ölçekleyip GDI bitmap (HBITMAP) olarak cache'ler. Çizimde yeni bellek ayrılmaz.
/// Izgara: 40×40 px kareler.
/// </summary>
internal sealed class Sprites : IDisposable
{
    public const int FrameSize = 40;

    /// <summary>Her animasyonun kare sayısı (Anim sırasıyla).</summary>
    private static readonly int[] FrameCounts = { 4, 4, 2, 4, 4, 4, 4, 4, 4, 8, 4, 4, 4, 4, 6 };

    private readonly IntPtr[][] _frames;   // [anim][kare]

    public int Scale { get; }
    public int Size => FrameSize * Scale;

    public static int FrameCount(Anim anim) => FrameCounts[(int)anim];

    public Sprites(int scale)
    {
        Scale = scale;

        using var stream = typeof(Sprites).Assembly.GetManifestResourceStream("Penguin.penguin.png")
            ?? throw new InvalidOperationException("Gömülü sprite sheet bulunamadı: Penguin.penguin.png");
        using var sheet = new Bitmap(stream);

        _frames = new IntPtr[FrameCounts.Length][];
        for (int a = 0; a < FrameCounts.Length; a++)
        {
            _frames[a] = new IntPtr[FrameCounts[a]];
            for (int f = 0; f < FrameCounts[a]; f++)
                _frames[a][f] = ToHBitmap(sheet, a, f);
        }
    }

    public IntPtr Get(Anim anim, int frame) => _frames[(int)anim][frame];

    /// <summary>Pencerelerde (arama vb.) göstermek için tek kareyi normal Bitmap olarak üretir.</summary>
    public static Bitmap RenderFrame(Anim anim, int frame, int scale)
    {
        using var stream = typeof(Sprites).Assembly.GetManifestResourceStream("Penguin.penguin.png")!;
        using var sheet = new Bitmap(stream);
        int size = FrameSize * scale;
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(sheet, new Rectangle(0, 0, size, size),
            new Rectangle(frame * FrameSize, (int)anim * FrameSize, FrameSize, FrameSize), GraphicsUnit.Pixel);
        return bmp;
    }

    private IntPtr ToHBitmap(Bitmap sheet, int row, int col)
    {
        using var frame = new Bitmap(Size, Size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(frame))
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(sheet,
                new Rectangle(0, 0, Size, Size),
                new Rectangle(col * FrameSize, row * FrameSize, FrameSize, FrameSize),
                GraphicsUnit.Pixel);
        }
        // Color.FromArgb(0) → alpha kanalı korunur (UpdateLayeredWindow için premultiplied DIB).
        return frame.GetHbitmap(Color.FromArgb(0));
    }

    public void Dispose()
    {
        foreach (var row in _frames)
            foreach (var h in row)
                Native.DeleteObject(h);
    }
}
