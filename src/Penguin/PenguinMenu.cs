using System.Drawing.Drawing2D;

namespace Penguin;

/// <summary>
/// Penguene tıklayınca açılan menü + sistem tepsisi (bildirim alanı) ikonu.
/// Yazılar seçili dildedir; dil değişince Rebuild() ile yenilenir.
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

        _menu.ShowImageMargin = false;
        _trayMenu.ShowImageMargin = false;
        _showHideItem = new ToolStripMenuItem("", null, (_, _) => ToggleHidden());
        Rebuild();

        _hIcon = CreatePenguinIconHandle();
        _icon = Icon.FromHandle(_hIcon);

        _tray.Icon = _icon;
        _tray.Text = "Penguin";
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

    /// <summary>Menüleri seçili dilde (yeniden) kurar.</summary>
    public void Rebuild()
    {
        _menu.Items.Clear();
        _menu.Items.Add("🔍  " + L.T("Dosya bul", "Find files"), null, (_, _) => _window.OpenSearch());
        _menu.Items.Add("🧹  " + L.T("Temizlik", "Cleanup"), null, (_, _) => _window.OpenCleaner());
        _menu.Items.Add("🗑️  " + L.T("Program kaldır", "Uninstall programs"), null, (_, _) => _window.OpenUninstall());
        _menu.Items.Add("🔋  " + L.T("Cihaz şarjları", "Device batteries"), null, (_, _) => _window.OpenDevices());
        _menu.Items.Add("🔄  " + L.T("Güncellemeler", "Updates"), null, (_, _) => _window.OpenUpdates());
        _menu.Items.Add("⚙️  " + L.T("Ayarlar", "Settings"), null, (_, _) => _window.OpenSettings());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("🙈  " + L.T("Gizle", "Hide"), null, (_, _) => _window.SetUserHidden(true));
        _menu.Items.Add("❌  " + L.T("Çıkış", "Exit"), null, (_, _) => _window.Close());

        _trayMenu.Items.Clear();
        UpdateHiddenText(_window.UserHidden);
        _trayMenu.Items.Add(_showHideItem);
        _trayMenu.Items.Add(L.T("Pengueni yerine getir", "Bring the penguin back"), null, (_, _) => _window.ResetPosition());
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(L.T("Çıkış", "Exit"), null, (_, _) => _window.Close());

        Theme.ApplyMenu(_menu);
        Theme.ApplyMenu(_trayMenu);
    }

    /// <summary>Penguin'in pencerelerinde kullanılan penguen ikonu.</summary>
    public Icon Icon => _icon;

    /// <summary>Menüyü penguenin hemen üstünde açar.</summary>
    public void ShowAbove(Rectangle penguinBounds)
    {
        var anchor = new Point(penguinBounds.Left + penguinBounds.Width / 2, penguinBounds.Top);

        // Penguen penceresi "etkinleşmez" (WS_EX_NOACTIVATE) olduğu için Windows, dışarı
        // tıklanınca menüye haber vermez ve menü açık kalır. Menüyü açmadan önce Penguin'i
        // ön plana al: dışarı tıklanınca uygulama arka plana düşer, menü kendiliğinden kapanır.
        Native.SetForegroundWindow(_window.Handle);
        _menu.Show(anchor, ToolStripDropDownDirection.AboveRight);
    }

    /// <summary>Tepsi menüsündeki "Göster/Gizle" yazısını günceller.</summary>
    public void UpdateHiddenText(bool hidden) => _showHideItem.Text = hidden ? L.T("Göster", "Show") : L.T("Gizle", "Hide");

    private void ToggleHidden() => _window.SetUserHidden(!_window.UserHidden);

    /// <summary>Sprite sheet'in ilk karesinden küçük bir tepsi ikonu üretir.</summary>
    private static IntPtr CreatePenguinIconHandle()
    {
        int size = SystemInformation.SmallIconSize.Width;
        using var stream = typeof(PenguinMenu).Assembly.GetManifestResourceStream("Penguin.penguin.png")!;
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
