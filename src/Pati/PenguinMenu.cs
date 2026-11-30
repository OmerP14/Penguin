using System.Drawing.Drawing2D;

namespace Pati;

/// <summary>
/// Penguene tıklayınca açılan menü + sistem tepsisi (bildirim alanı) ikonu.
/// Henüz yapılmamış özellikler pasif ("yakında") görünür.
/// </summary>
internal sealed class PenguinMenu : IDisposable
{
    private readonly PenguinWindow _window;
    private readonly ContextMenuStrip _menu = new();
    private readonly ContextMenuStrip _trayMenu = new();
    private readonly NotifyIcon _tray = new();
    private readonly ToolStripMenuItem _showHideItem;
    private readonly IntPtr _hIcon;
    private readonly Icon _icon;

    public PenguinMenu(PenguinWindow window)
    {
        _window = window;

        // ── Penguen menüsü ──
        _menu.ShowImageMargin = false;
        _menu.Items.Add("🔍  Dosya bul", null, (_, _) => _window.OpenSearch());
        _menu.Items.Add("🧹  Temizlik", null, (_, _) => _window.OpenCleaner());
        _menu.Items.Add("🗑️  Program kaldır", null, (_, _) => _window.OpenUninstall());
        _menu.Items.Add("🔋  Cihaz şarjları", null, (_, _) => _window.OpenDevices());
        _menu.Items.Add("🔄  Güncellemeler", null, (_, _) => _window.OpenUpdates());
        _menu.Items.Add("⚙️  Ayarlar", null, (_, _) => _window.OpenSettings());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("🙈  Gizle", null, (_, _) => _window.SetUserHidden(true));
        _menu.Items.Add("❌  Çıkış", null, (_, _) => _window.Close());

        // ── Tepsi ikonu ──
        _showHideItem = new ToolStripMenuItem("Gizle", null, (_, _) => ToggleHidden());
        _trayMenu.ShowImageMargin = false;
        _trayMenu.Items.Add(_showHideItem);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add("Çıkış", null, (_, _) => _window.Close());

        _hIcon = CreatePenguinIconHandle();
        _icon = Icon.FromHandle(_hIcon);

        _tray.Icon = _icon;
        _tray.Text = "Pati";
        _tray.ContextMenuStrip = _trayMenu;
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                ToggleHidden();
        };
        _tray.Visible = true;

        Theme.ApplyMenu(_menu);
        Theme.ApplyMenu(_trayMenu);
    }

    /// <summary>Pati'nin pencerelerinde kullanılan penguen ikonu.</summary>
    public Icon Icon => _icon;

    /// <summary>Menüyü penguenin hemen üstünde açar.</summary>
    public void ShowAbove(Rectangle penguinBounds)
    {
        var anchor = new Point(penguinBounds.Left + penguinBounds.Width / 2, penguinBounds.Top);

        // Penguen penceresi "etkinleşmez" (WS_EX_NOACTIVATE) olduğu için Windows, dışarı
        // tıklanınca menüye haber vermez ve menü açık kalır. Menüyü açmadan önce Pati'yi
        // ön plana al: dışarı tıklanınca uygulama arka plana düşer, menü kendiliğinden kapanır.
        Native.SetForegroundWindow(_window.Handle);
        _menu.Show(anchor, ToolStripDropDownDirection.AboveRight);
    }

    /// <summary>Tepsi menüsündeki "Göster/Gizle" yazısını günceller.</summary>
    public void UpdateHiddenText(bool hidden) => _showHideItem.Text = hidden ? "Göster" : "Gizle";

    private void ToggleHidden() => _window.SetUserHidden(!_window.UserHidden);

    private static ToolStripMenuItem Soon(string text) =>
        new(text + "  (yakında)") { Enabled = false };

    /// <summary>Sprite sheet'in ilk karesinden küçük bir tepsi ikonu üretir.</summary>
    private static IntPtr CreatePenguinIconHandle()
    {
        int size = SystemInformation.SmallIconSize.Width;
        using var stream = typeof(PenguinMenu).Assembly.GetManifestResourceStream("Pati.penguin.png")!;
        using var sheet = new Bitmap(stream);
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            // Gölgeyi dışarıda bırakmak için karenin üst kısmını biraz kırp.
            g.DrawImage(sheet, new Rectangle(0, 0, size, size),
                new Rectangle(2, 0, Sprites.FrameSize - 4, Sprites.FrameSize - 4), GraphicsUnit.Pixel);
        }
        return bmp.GetHicon();
    }

    public void Dispose()
    {
        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        _trayMenu.Dispose();
        _icon.Dispose();
        Native.DestroyIcon(_hIcon);
    }
}
