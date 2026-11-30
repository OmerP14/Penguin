using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using Timer = System.Windows.Forms.Timer;

namespace Penguin;

/// <summary>
/// Penguenin üstünde beliren konuşma balonu ("1,2 GB temizledim!"). Penguen penceresi gibi katmanlı
/// (per-pixel alpha) bir penceredir: odak çalmaz, görev çubuğunda / Alt+Tab'da görünmez.
/// Sadece bir şey söylenirken vardır; birkaç saniye sonra kapanır ve tamamen bırakılır (boşta maliyeti yok).
/// </summary>
internal sealed class SpeechBubble : Form
{
    private readonly Timer _hide = new();
    private Bitmap? _image;

    public SpeechBubble()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        _hide.Tick += (_, _) => { _hide.Stop(); Close(); };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x20 /* WS_EX_TRANSPARENT: tıklama geçsin */;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>Balonu penguenin üstünde gösterir; okuma süresine göre (2,5–6 sn) kendiliğinden kapanır.</summary>
    public void ShowAbove(Rectangle penguin, string text, int dpi)
    {
        float k = dpi / 96f;
        _image?.Dispose();
        _image = Render(text, k, out int tailX);

        var wa = Screen.FromRectangle(penguin).WorkingArea;
        int x = penguin.Left + penguin.Width / 2 - tailX;
        int y = penguin.Top - _image.Height - (int)(2 * k);
        x = Math.Clamp(x, wa.Left + 4, Math.Max(wa.Left + 4, wa.Right - _image.Width - 4));
        y = Math.Max(wa.Top + 4, y);
        Bounds = new Rectangle(x, y, _image.Width, _image.Height);

        if (!Visible) Show();
        Native.SetLayeredBitmap(Handle, _image, new Point(x, y));
        _hide.Interval = Math.Clamp(2500 + text.Length * 45, 2500, 6000);
        _hide.Stop();
        _hide.Start();
    }

    /// <summary>Yuvarlak köşeli balon + penguene doğru küçük kuyruk. tailX: kuyruğun ucu (bitmap içinde).</summary>
    private static Bitmap Render(string text, float k, out int tailX)
    {
        int pad = (int)(12 * k), radius = (int)(10 * k), tail = (int)(9 * k), maxW = (int)(260 * k);
        using var font = new Font("Segoe UI Semibold", 10f * k, FontStyle.Regular, GraphicsUnit.Point);
        using var measureBmp = new Bitmap(1, 1);
        SizeF size;
        using (var mg = Graphics.FromImage(measureBmp))
        {
            mg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            size = mg.MeasureString(text, font, maxW);
        }
        int w = (int)Math.Ceiling(size.Width) + pad * 2;
        int h = (int)Math.Ceiling(size.Height) + pad * 2;
        var bmp = new Bitmap(w + 2, h + tail + 2, PixelFormat.Format32bppArgb);
        tailX = Math.Min(w - radius * 2, Math.Max(radius * 2, w / 2));

        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var body = new Rectangle(1, 1, w - 1, h - 1);
        using var path = Theme.RoundRect(body, radius);
        // Kuyruk: gövdenin alt kenarından penguene doğru küçük üçgen
        path.AddPolygon(new[]
        {
            new Point(tailX - tail, body.Bottom - 1), new Point(tailX, body.Bottom + tail), new Point(tailX + tail, body.Bottom - 1),
        });
        using (var fill = new SolidBrush(Theme.Ice)) g.FillPath(fill, path);
        using (var pen = new Pen(Theme.Beak, Math.Max(1f, 1.5f * k))) g.DrawPath(pen, Theme.RoundRect(body, radius));
        using (var cover = new SolidBrush(Theme.Ice)) // kuyruk ile gövde arasındaki çizgiyi gizle
            g.FillPolygon(cover, new[] { new Point(tailX - tail + 2, body.Bottom - 2), new Point(tailX, body.Bottom + tail - 2), new Point(tailX + tail - 2, body.Bottom - 2) });
        using (var pen = new Pen(Theme.Beak, Math.Max(1f, 1.5f * k)))
            g.DrawLines(pen, new[] { new Point(tailX - tail, body.Bottom), new Point(tailX, body.Bottom + tail), new Point(tailX + tail, body.Bottom) });
        using (var textBrush = new SolidBrush(Theme.Snow))
            g.DrawString(text, font, textBrush, new RectangleF(pad, pad, w - pad * 2 + 2, h - pad * 2 + 2));
        return bmp;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hide.Dispose();
            _image?.Dispose();
        }
        base.Dispose(disposing);
    }
}
