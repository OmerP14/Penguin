using System.Drawing.Drawing2D;

namespace Penguin;

/// <summary>
/// Basit çizgi ikonlar (vektör, dosya yok, ek bellek yok). Hepsi bir kutunun ortasına,
/// verilen renkte 2 px çizgiyle çizilir. Tüm pencerelerde aynı dil kullanılsın diye tek yerde.
/// </summary>
internal enum IconKind
{
    Windows, Shield, Package, Driver, Cpu, Memory, Board, Gpu, Network, Bluetooth, Audio, Storage, Bios, Info,
}

internal static class Icons
{
    /// <summary>İkonu, yuvarlak bir zemin üstünde çizer.</summary>
    public static void DrawBadge(Graphics g, IconKind kind, Rectangle box, Color fg, Color bg, Func<int, int> s)
    {
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(bg)) g.FillEllipse(b, box);
        Draw(g, kind, box, fg, s);
        g.SmoothingMode = old;
    }

    public static void Draw(Graphics g, IconKind kind, Rectangle box, Color c, Func<int, int> s)
    {
        using var pen = new Pen(c, s(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(c);
        int cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;

        switch (kind)
        {
            case IconKind.Windows: // 4 kare
            {
                int q = s(6), gap = s(2);
                g.FillRectangle(fill, cx - q - gap / 2, cy - q - gap / 2, q, q);
                g.FillRectangle(fill, cx + gap / 2, cy - q - gap / 2, q, q);
                g.FillRectangle(fill, cx - q - gap / 2, cy + gap / 2, q, q);
                g.FillRectangle(fill, cx + gap / 2, cy + gap / 2, q, q);
                break;
            }
            case IconKind.Shield: // kalkan + tik
            {
                var pts = new[]
                {
                    new Point(cx, cy - s(10)), new Point(cx + s(8), cy - s(7)), new Point(cx + s(7), cy + s(3)),
                    new Point(cx, cy + s(10)), new Point(cx - s(7), cy + s(3)), new Point(cx - s(8), cy - s(7)),
                };
                g.DrawPolygon(pen, pts);
                g.DrawLines(pen, new[] { new Point(cx - s(3), cy), new Point(cx - s(1), cy + s(3)), new Point(cx + s(4), cy - s(3)) });
                break;
            }
            case IconKind.Package: // kutu
            {
                var r = new Rectangle(cx - s(9), cy - s(7), s(18), s(15));
                g.DrawRectangle(pen, r);
                g.DrawLine(pen, r.X, r.Y + s(5), r.Right, r.Y + s(5));
                g.DrawLine(pen, cx, r.Y, cx, r.Y + s(5));
                break;
            }
            case IconKind.Driver:
            case IconKind.Cpu: // çip + bacaklar
            {
                int h = kind == IconKind.Cpu ? s(7) : s(6);
                var r = new Rectangle(cx - h, cy - h, h * 2, h * 2);
                g.DrawRectangle(pen, r);
                for (int i = -1; i <= 1; i++)
                {
                    int o = i * s(4);
                    g.DrawLine(pen, cx + o, r.Y - s(3), cx + o, r.Y);
                    g.DrawLine(pen, cx + o, r.Bottom, cx + o, r.Bottom + s(3));
                    if (kind == IconKind.Cpu)
                    {
                        g.DrawLine(pen, r.X - s(3), cy + o, r.X, cy + o);
                        g.DrawLine(pen, r.Right, cy + o, r.Right + s(3), cy + o);
                    }
                }
                break;
            }
            case IconKind.Memory: // RAM çubuğu
            {
                var r = new Rectangle(cx - s(11), cy - s(5), s(22), s(9));
                g.DrawRectangle(pen, r);
                for (int i = 0; i < 4; i++) g.FillRectangle(fill, r.X + s(3) + i * s(5), r.Y + s(3), s(3), s(3));
                for (int i = 0; i < 5; i++) g.DrawLine(pen, r.X + s(2) + i * s(4), r.Bottom, r.X + s(2) + i * s(4), r.Bottom + s(3));
                break;
            }
            case IconKind.Board: // anakart
            {
                var r = new Rectangle(cx - s(10), cy - s(10), s(20), s(20));
                g.DrawRectangle(pen, r);
                g.DrawRectangle(pen, cx - s(4), cy - s(4), s(8), s(8));
                g.DrawLine(pen, r.X + s(3), r.Bottom - s(4), r.X + s(9), r.Bottom - s(4));
                g.DrawLine(pen, r.Right - s(4), r.Y + s(3), r.Right - s(4), r.Y + s(8));
                break;
            }
            case IconKind.Gpu: // ekran kartı + fan
            {
                var r = new Rectangle(cx - s(11), cy - s(6), s(22), s(12));
                g.DrawRectangle(pen, r);
                g.DrawEllipse(pen, cx - s(4), cy - s(4), s(8), s(8));
                g.DrawLine(pen, r.X + s(2), r.Bottom, r.X + s(2), r.Bottom + s(3));
                break;
            }
            case IconKind.Network: // ağ fişi
            {
                var r = new Rectangle(cx - s(8), cy - s(6), s(16), s(12));
                g.DrawRectangle(pen, r);
                g.DrawLine(pen, cx - s(3), r.Bottom, cx - s(3), r.Bottom + s(3));
                g.DrawLine(pen, cx + s(3), r.Bottom, cx + s(3), r.Bottom + s(3));
                for (int i = -1; i <= 1; i++) g.DrawLine(pen, cx + i * s(4), r.Y + s(3), cx + i * s(4), r.Y + s(6));
                break;
            }
            case IconKind.Bluetooth: // ᛒ
                g.DrawLines(pen, new[]
                {
                    new Point(cx - s(5), cy - s(5)), new Point(cx + s(5), cy + s(5)), new Point(cx, cy + s(10)),
                    new Point(cx, cy - s(10)), new Point(cx + s(5), cy - s(5)), new Point(cx - s(5), cy + s(5)),
                });
                break;
            case IconKind.Audio: // hoparlör + dalga
            {
                g.DrawPolygon(pen, new[]
                {
                    new Point(cx - s(9), cy - s(3)), new Point(cx - s(5), cy - s(3)), new Point(cx, cy - s(8)),
                    new Point(cx, cy + s(8)), new Point(cx - s(5), cy + s(3)), new Point(cx - s(9), cy + s(3)),
                });
                g.DrawArc(pen, cx - s(2), cy - s(5), s(10), s(10), -50, 100);
                break;
            }
            case IconKind.Storage: // disk
            {
                var r = new Rectangle(cx - s(10), cy - s(6), s(20), s(12));
                using (var path = Theme.RoundRect(r, s(3))) g.DrawPath(pen, path);
                g.FillEllipse(fill, r.Right - s(6), cy - s(1), s(3), s(3));
                g.DrawLine(pen, r.X + s(4), cy, r.X + s(10), cy);
                break;
            }
            case IconKind.Bios: // ekran + yazı satırları
            {
                var r = new Rectangle(cx - s(10), cy - s(8), s(20), s(14));
                g.DrawRectangle(pen, r);
                g.DrawLine(pen, r.X + s(3), r.Y + s(4), r.X + s(11), r.Y + s(4));
                g.DrawLine(pen, r.X + s(3), r.Y + s(8), r.X + s(8), r.Y + s(8));
                g.DrawLine(pen, cx - s(4), r.Bottom + s(3), cx + s(4), r.Bottom + s(3));
                break;
            }
            default: // i
                g.DrawEllipse(pen, cx - s(9), cy - s(9), s(18), s(18));
                g.DrawLine(pen, cx, cy - s(1), cx, cy + s(4));
                g.FillEllipse(fill, cx - s(1), cy - s(5), s(3), s(3));
                break;
        }
    }
}
