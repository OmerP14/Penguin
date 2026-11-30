namespace Pati;

/// <summary>
/// Kenarlıksız, her zaman üstte, görev çubuğunda ve Alt+Tab'da görünmeyen
/// katmanlı (per-pixel alpha) pencere. Sadece çizim, konum ve fare işlerini yapar;
/// ne zaman ne yapılacağına <see cref="PenguinBrain"/> karar verir.
/// </summary>
internal sealed class PenguinWindow : Form
{
    private Sprites? _sprites;
    private PenguinBrain? _brain;
    private IntPtr _memDc;
    private IntPtr _origBitmap;
    private Point _pos;
    private PenguinMenu? _menu;
    private bool _userHidden;      // kullanıcı "Gizle" dedi
    private bool _fullscreen;      // bu ekranda tam ekran bir uygulama (oyun vb.) açık
    private bool _appBarRegistered;

    private const int WM_APPBAR_CALLBACK = Native.WM_APP + 1;

    public PenguinWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Text = "Pati";
    }

    public Sprites Sprites => _sprites!;
    public bool UserHidden => _userHidden;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE; // en üstte olma: TopMost özelliği (ayar)
            return cp;
        }
    }

    // Tıklanınca veya gösterilince başka pencerelerden odağı çalmasın.
    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        // 2× ölçek, yüksek DPI ekranlarda tam sayı katına yuvarlanır (piksel-art bozulmasın).
        int scale = Math.Max(1, (int)Math.Round(2.0 * DeviceDpi / 96.0));
        _sprites = new Sprites(scale);
        int size = _sprites.Size;

        var wa = Screen.PrimaryScreen!.WorkingArea;
        _pos = new Point(wa.Right - size - 120, wa.Bottom - size);

        // WinForms'un kendi Location/Size değerini de ayarla; yoksa Show() pencereyi (0,0)'a taşır.
        Bounds = new Rectangle(_pos, new Size(size, size));

        _memDc = Native.CreateCompatibleDC(IntPtr.Zero);
        _origBitmap = Native.SelectObject(_memDc, _sprites.Get(Anim.Idle, 0));

        _brain = new PenguinBrain(this);

        // Pil geçmişi: 30 dakikada bir sessizce kaydet (kalan süre tahmini için). Bir sorgu ~birkaç ms.
        _batteryLog.Tick += (_, _) => Task.Run(() =>
        {
            try { Features.BatteryHistory.Record(Features.DeviceBattery.ReadAll(CancellationToken.None)); } catch { }
        });
        // (başlatma ApplySettings'te: ayar kapalıysa hiç çalışmaz)
        _brain.Start();

        _menu = new PenguinMenu(this);

        _settings = Settings.Load();
        _selectionCopier = new Features.SelectionCopier();
        _screenshotCopier = new Features.ScreenshotCopier(this);
        _screenshotCopier.Copied += () => _brain?.OnClick(); // görüntü panoya gelince penguen zıplasın
        ApplySettings();

        // Tam ekran algılama: appbar olarak kaydol (yer ayırmadan). Windows, tam ekran bir
        // uygulama açılıp kapandığında ABN_FULLSCREENAPP gönderir → sürekli kontrol yok, CPU %0.
        var abd = NewAppBarData();
        _appBarRegistered = Native.SHAppBarMessage(Native.ABM_NEW, ref abd) != IntPtr.Zero;
    }

    private Native.APPBARDATA NewAppBarData() => new()
    {
        cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.APPBARDATA>(),
        hWnd = Handle,
        uCallbackMessage = WM_APPBAR_CALLBACK,
    };

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_APPBAR_CALLBACK && (int)m.WParam == Native.ABN_FULLSCREENAPP)
        {
            OnFullscreenChanged(m.LParam != IntPtr.Zero);
            return;
        }
        base.WndProc(ref m);
    }

    private void OnFullscreenChanged(bool opened)
    {
        if (opened)
        {
            var fg = Native.GetForegroundWindow();

            // Masaüstü (Win+D) bazen "tam ekran" sayılıyor; onu yok say.
            var cls = new System.Text.StringBuilder(64);
            Native.GetClassName(fg, cls, cls.Capacity);
            if (cls.ToString() is "Progman" or "WorkerW")
                return;

            // Oyun hangi ekranda olursa olsun fare kancasını tamamen kaldır.
            _selectionCopier?.SetSuspended(true);

            // Başka bir monitördeki tam ekran uygulama penguene engel değil.
            if (Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST) !=
                Native.MonitorFromWindow(Handle, Native.MONITOR_DEFAULTTONEAREST))
                return;
        }
        else
        {
            _selectionCopier?.SetSuspended(false);
        }
        _fullscreen = opened;
        UpdateVisibility();
    }

    // ───────────── Ayarlar ve kopyalama özellikleri ─────────────

    private Settings _settings = new();
    private readonly System.Windows.Forms.Timer _batteryLog = new() { Interval = 30 * 60 * 1000 };
    private Features.SelectionCopier? _selectionCopier;
    private Features.ScreenshotCopier? _screenshotCopier;
    private SettingsForm? _settingsForm;

    private bool _shown;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _shown = true;
    }

    private void ApplySettings()
    {
        if (_selectionCopier != null) _selectionCopier.Enabled = _settings.CopyOnSelect;
        if (_screenshotCopier != null) _screenshotCopier.Enabled = _settings.CopyScreenshots;
        bool logBattery = _settings.BatteryEstimates && !_userHidden && !(_fullscreen && _settings.HideInFullscreen);
        if (logBattery != _batteryLog.Enabled) _batteryLog.Enabled = logBattery;
        if (TopMost != _settings.AlwaysOnTop) TopMost = _settings.AlwaysOnTop;
        if (_shown) UpdateVisibility(); // "tam ekranda gizlen" değişmiş olabilir
    }

    /// <summary>Ayarlar penceresini açar (zaten açıksa öne getirir).</summary>
    public void OpenSettings()
    {
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.Activate();
            return;
        }
        _settingsForm = new SettingsForm(_settings, ApplySettings, _menu!.Icon);
        _settingsForm.FormClosed += (_, _) => { _settingsForm = null; CollectSoon(); };
        _settingsForm.Show();
        _settingsForm.Activate();
    }

    /// <summary>Bir pencere kapandıktan sonra belleği bir kez toplayıp Windows'a geri ver.</summary>
    private void CollectSoon() => BeginInvoke(() =>
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers(); // COM nesneleri (arama) serbest kalsın
    });

    private Features.UninstallForm? _uninstallForm;

    /// <summary>Program kaldır penceresini açar. Bir program kaldırılınca Temizlik açılır (artıklar).</summary>
    public void OpenUninstall()
    {
        if (_uninstallForm is { IsDisposed: false })
        {
            if (_uninstallForm.WindowState == FormWindowState.Minimized) _uninstallForm.WindowState = FormWindowState.Normal;
            _uninstallForm.Activate();
            return;
        }
        _uninstallForm = new Features.UninstallForm(_menu!.Icon);
        _uninstallForm.WorkingChanged += working => _brain?.SetWorking(working);
        _uninstallForm.Uninstalled += app =>
        {
            // Kaldırılan programın artıklarını göstermek için Temizlik'i aç (zaten açıksa yeniden tarar).
            if (_cleanerForm is { IsDisposed: false }) { _cleanerForm.Close(); }
            OpenCleaner(app);
        };
        _uninstallForm.FormClosed += (_, _) => { _uninstallForm = null; CollectSoon(); };
        _uninstallForm.Show();
        _uninstallForm.Activate();
    }

    private Features.UpdatesForm? _updatesForm;

    /// <summary>Güncellemeler penceresini açar (zaten açıksa öne getirir).</summary>
    public void OpenUpdates()
    {
        if (_updatesForm is { IsDisposed: false })
        {
            if (_updatesForm.WindowState == FormWindowState.Minimized) _updatesForm.WindowState = FormWindowState.Normal;
            _updatesForm.Activate();
            return;
        }
        _updatesForm = new Features.UpdatesForm(_menu!.Icon);
        _updatesForm.WorkingChanged += working => _brain?.SetWorking(working);
        _updatesForm.FormClosed += (_, _) => { _updatesForm = null; CollectSoon(); };
        _updatesForm.Show();
        _updatesForm.Activate();
    }

    private Features.DevicesForm? _devicesForm;

    /// <summary>Cihaz şarjları penceresini açar (zaten açıksa öne getirip yeniler).</summary>
    public void OpenDevices()
    {
        if (_devicesForm is { IsDisposed: false })
        {
            _devicesForm.Activate();
            return;
        }
        _devicesForm = new Features.DevicesForm(Bounds, _menu!.Icon, _settings.BatteryEstimates);
        _devicesForm.WorkingChanged += working => _brain?.SetWorking(working);
        _devicesForm.FormClosed += (_, _) => { _devicesForm = null; CollectSoon(); };
        _devicesForm.Show();
        _devicesForm.Activate();
    }

    private Features.CleanerForm? _cleanerForm;

    /// <summary>Artık dosya penceresini açar (zaten açıksa öne getirir).</summary>
    public void OpenCleaner() => OpenCleaner(null);

    public void OpenCleaner(Features.InstalledApp? justRemoved)
    {
        if (_cleanerForm is { IsDisposed: false })
        {
            if (_cleanerForm.WindowState == FormWindowState.Minimized)
                _cleanerForm.WindowState = FormWindowState.Normal;
            _cleanerForm.Activate();
            return;
        }
        _cleanerForm = new Features.CleanerForm(_menu!.Icon, justRemoved);
        _cleanerForm.WorkingChanged += working => _brain?.SetWorking(working);
        _cleanerForm.FormClosed += (_, _) => { _cleanerForm = null; CollectSoon(); };
        _cleanerForm.Show();
        _cleanerForm.Activate();
    }

    private Features.SearchForm? _searchForm;

    /// <summary>Arama penceresini açar (zaten açıksa öne getirir).</summary>
    public void OpenSearch()
    {
        if (_searchForm is { IsDisposed: false })
        {
            if (_searchForm.WindowState == FormWindowState.Minimized)
                _searchForm.WindowState = FormWindowState.Normal;
            _searchForm.Activate();
            return;
        }

        _searchForm = new Features.SearchForm(Bounds, _menu!.Icon);
        _searchForm.WorkingChanged += working => _brain?.SetWorking(working);
        _searchForm.FormClosed += (_, _) => { _searchForm = null; CollectSoon(); }; // WinForms kendisi Dispose eder
        _searchForm.Show();
        _searchForm.Activate();
    }

    /// <summary>Kullanıcının gizle/göster isteği (menü veya tepsi ikonundan).</summary>
    public void SetUserHidden(bool hidden)
    {
        _userHidden = hidden;
        _menu?.UpdateHiddenText(hidden);
        UpdateVisibility();
    }

    /// <summary>Gizliyken penguen tamamen durur (timer yok → CPU %0).</summary>
    private void UpdateVisibility()
    {
        bool shouldShow = !_userHidden && !(_fullscreen && _settings.HideInFullscreen);
        if (shouldShow == Visible)
            return;

        if (shouldShow)
        {
            Show();
            _brain?.Resume();
            if (_settings.BatteryEstimates) _batteryLog.Start();
        }
        else
        {
            _brain?.Pause();
            _batteryLog.Stop(); // gizliyken / tam ekranda hiçbir şey çalışmasın
            Hide();
        }
    }

    /// <summary>Bir kareyi çizer. Pencerenin konumuna dokunmaz (sürüklemeyle çakışmasın).</summary>
    public void Draw(IntPtr hBitmap)
    {
        if (_memDc == IntPtr.Zero)
            return;

        Native.SelectObject(_memDc, hBitmap);

        int s = _sprites!.Size;
        var size = new Native.SIZE(s, s);
        var src = new Native.POINT(0, 0);
        var blend = new Native.BLENDFUNCTION
        {
            BlendOp = Native.AC_SRC_OVER,
            SourceConstantAlpha = 255,
            AlphaFormat = Native.AC_SRC_ALPHA,
        };

        Native.UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref size, _memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
    }

    // Sol tık: sürükle-bırak. Taşımayı Windows yapar (timer yok, ekstra CPU yok).
    // Fare hiç kıpırdamadan bırakıldıysa bu bir "tıklama"dır.
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _brain is null)
            return;

        var before = _pos;

        Native.ReleaseCapture();
        Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, Native.HTCAPTION, IntPtr.Zero); // bırakılana kadar döner

        Native.GetWindowRect(Handle, out var r);
        _pos = new Point(r.Left, r.Top);

        bool moved = Math.Abs(_pos.X - before.X) > 3 || Math.Abs(_pos.Y - before.Y) > 3;
        if (moved)
        {
            _brain.OnDragEnd();
        }
        else
        {
            _brain.OnClick();
            _menu?.ShowAbove(Bounds);
        }
    }

    // Sağ tık da aynı menüyü açar.
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right)
        {
            _brain?.OnClick();
            _menu?.ShowAbove(Bounds);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_appBarRegistered)
            {
                var abd = NewAppBarData();
                Native.SHAppBarMessage(Native.ABM_REMOVE, ref abd);
                _appBarRegistered = false;
            }
            _batteryLog.Dispose();
            _selectionCopier?.Dispose();
            _screenshotCopier?.Dispose();
            _menu?.Dispose();
            _brain?.Dispose();
            if (_memDc != IntPtr.Zero)
            {
                Native.SelectObject(_memDc, _origBitmap);
                Native.DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
            }
            _sprites?.Dispose();
        }
        base.Dispose(disposing);
    }
}
