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
    private readonly Icon _icon;      // çok boyutlu (16-256 px): pencereler + görev çubuğu
    private readonly Icon _trayIcon;  // tepsi için küçük boyut

    public PenguinMenu(PenguinWindow window)
    {
        _window = window;

        _menu.ShowImageMargin = false;
        _trayMenu.ShowImageMargin = false;
        _showHideItem = new ToolStripMenuItem("", null, (_, _) => ToggleHidden());
        Rebuild();

        _icon = LoadAppIcon();
        _trayIcon = new Icon(_icon, SystemInformation.SmallIconSize);

        _tray.Icon = _trayIcon;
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

    /// <summary>Exe'ye gömülü penguen ikonu (penguin.ico, 16-256 px).</summary>
    private static Icon LoadAppIcon()
    {
        using var stream = typeof(PenguinMenu).Assembly.GetManifestResourceStream("Penguin.penguin.ico")!;
        return new Icon(stream);
    }

    public void Dispose()
    {
        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        _trayMenu.Dispose();
        _trayIcon.Dispose();
        _icon.Dispose();
    }
}
