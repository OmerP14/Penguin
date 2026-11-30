using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Penguin;

/// <summary>
/// Penguin'in ortak görünümü. Renkler penguenin kendi sprite'ından gelir:
/// gece laciverti gövde, kar beyazı karın, turuncu gaga. Tüm pencereler bunu kullanır.
/// </summary>
internal static class Theme
{
    public static readonly Color Night = Hex(0x141B2E);     // pencere zemini
    public static readonly Color Ice = Hex(0x1C2540);       // yüzeyler, menüler
    public static readonly Color IceHover = Hex(0x202A49);  // üzerine gelinen satır
    public static readonly Color Selected = Hex(0x283766);  // seçili satır
    public static readonly Color Line = Hex(0x283255);      // ayırıcı çizgiler
    public static readonly Color Snow = Hex(0xEEF2FA);      // ana yazı
    public static readonly Color Mist = Hex(0x8B97B5);      // ikincil yazı
    public static readonly Color Dim = Hex(0x56617F);       // pasif yazı
    public static readonly Color Beak = Hex(0xF5A623);      // tek vurgu rengi
    public static readonly Color Safe = Hex(0x3DBE8B);      // yüksek güven
    public static readonly Color Caution = Hex(0xE8B64A);   // orta güven
    public static readonly Color Danger = Hex(0xE5636B);

    private static Color Hex(int rgb) => Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

    // ── Yazı tipleri (uygulama boyunca bir kez oluşturulur) ──
    public static readonly Font Body = new("Segoe UI", 10F);
    public static readonly Font Small = new("Segoe UI", 9F);
    public static readonly Font Strong = new("Segoe UI Semibold", 10.5F);
    public static readonly Font Title = new("Segoe UI Semibold", 13F);
    public static readonly Font Input = new("Segoe UI", 15F);

    // ── Pencere çerçevesi (Windows 11 DWM; eski Windows'ta sessizce yok sayılır) ──

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_TEXT_COLOR = 36;
    private const int DWMWCP_ROUND = 2;
    private const int DWMWCP_ROUNDSMALL = 3;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);

    private static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    private static void SetAttr(IntPtr hwnd, int attr, int value) =>
        DwmSetWindowAttribute(hwnd, attr, ref value, sizeof(int));

    /// <summary>Koyu, zeminle aynı renkte başlık çubuğu ve yuvarlak köşeler.</summary>
    public static void ApplyWindow(Form form)
    {
        form.BackColor = Night;
        form.ForeColor = Snow;
        form.Font = Body;
        form.HandleCreated += (_, _) =>
        {
            var h = form.Handle;
            SetAttr(h, DWMWA_USE_IMMERSIVE_DARK_MODE, 1);
            SetAttr(h, DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND);
            SetAttr(h, DWMWA_CAPTION_COLOR, ColorRef(Night));
            SetAttr(h, DWMWA_TEXT_COLOR, ColorRef(Snow));
            SetAttr(h, DWMWA_BORDER_COLOR, ColorRef(Line));
        };
    }

    /// <summary>Kaydırma çubuklarını koyu yapar (Gezgin'in koyu teması).</summary>
    public static void DarkScrollbars(Control c)
    {
        if (c.IsHandleCreated) SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
        c.HandleCreated += (_, _) => SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
    }

    /// <summary>Menüleri koyu temaya ve yuvarlak köşelere geçirir.</summary>
    public static void ApplyMenu(ToolStripDropDown menu)
    {
        menu.Renderer = new MenuRenderer();
        menu.Font = Body;
        menu.Padding = new Padding(4, 6, 4, 6);
        menu.HandleCreated += (_, _) => SetAttr(menu.Handle, DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUNDSMALL);
        foreach (ToolStripItem item in menu.Items)
        {
            if (item is ToolStripMenuItem)
                item.Padding = new Padding(6, 5, 6, 5);
        }
    }

    public static GraphicsPath RoundRect(Rectangle r, int radius)
    {
        int d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private sealed class MenuRenderer : ToolStripProfessionalRenderer
    {
        public MenuRenderer() : base(new MenuColors()) { RoundedEdges = false; }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var b = new SolidBrush(Ice);
            e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(Line);
            var r = e.AffectedBounds;
            e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled)
                return;
            var r = new Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = RoundRect(r, 5);
            using var b = new SolidBrush(Selected);
            e.Graphics.FillPath(b, path);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Snow : Dim;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new Pen(Line);
            e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
        }
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Ice;
        public override Color MenuBorder => Line;
        public override Color MenuItemBorder => Selected;
        public override Color MenuItemSelected => Selected;
        public override Color ImageMarginGradientBegin => Ice;
        public override Color ImageMarginGradientMiddle => Ice;
        public override Color ImageMarginGradientEnd => Ice;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Ice;
    }
}
