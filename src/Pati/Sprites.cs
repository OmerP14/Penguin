using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Pati;

/// <summary>
/// penguin.png sprite sheet'ini (exe'ye gömülü) bir kez yükler ve kareleri keser.
/// Izgara: 40×40 px kareler; satır 0 idle, 1 walk, 2 sleep, 3 happy.
/// </summary>
internal sealed class Sprites : IDisposable
{
    public const int FrameSize = 40;

    private readonly Bitmap _sheet;

    public Sprites()
    {
        using var stream = typeof(Sprites).Assembly.GetManifestResourceStream("Pati.penguin.png")
            ?? throw new InvalidOperationException("Gömülü sprite sheet bulunamadı: Pati.penguin.png");
        using var loaded = new Bitmap(stream);
        // Stream'den bağımsız, 32 bit ARGB bir kopya tut.
        _sheet = loaded.Clone(new Rectangle(0, 0, loaded.Width, loaded.Height), PixelFormat.Format32bppArgb);
    }

    /// <summary>Verilen satır/sütundaki kareyi, piksel görünümünü bozmadan ölçekleyerek döndürür.</summary>
    public Bitmap GetFrame(int row, int col, int scale)
    {
        int size = FrameSize * scale;
        var frame = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(frame);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(_sheet,
            new Rectangle(0, 0, size, size),
            new Rectangle(col * FrameSize, row * FrameSize, FrameSize, FrameSize),
            GraphicsUnit.Pixel);
        return frame;
    }

    public void Dispose() => _sheet.Dispose();
}
