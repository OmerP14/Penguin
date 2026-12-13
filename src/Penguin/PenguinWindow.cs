namespace Penguin;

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
        Text = "Penguin";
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

        _settings = Settings.Load();

        // Boyut ayarı (1 küçük, 2 orta, 3 büyük), yüksek DPI ekranlarda tam sayı katına yuvarlanır (piksel-art bozulmasın).
        _sprites = new Sprites(ScaleFor(_settings.PenguinSize));
        int size = _sprites.Size;

        // Yer: hatırlanan yer bir ekranın içindeyse orası, değilse sağ alt (görev çubuğunun üstü).
        _pos = DefaultPosition(size);
        if (_settings.RememberPosition && _settings.PositionX is int sx && _settings.PositionY is int sy)
        {
            var saved = new Rectangle(sx, sy, size, size);
            // Üstte duruyorsa ekranla kesişmesi yeter; üstte durmuyorsa görev çubuğunun arkasında
            // kalıp tıklanamaz hâle gelmesin diye tamamen çalışma alanının (görev çubuğu hariç) içinde olmalı.
            bool ok = _settings.AlwaysOnTop
                ? Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(saved))
                : Screen.AllScreens.Any(s => s.WorkingArea.Contains(saved));
            if (ok) _pos = new Point(sx, sy);
        }

        // WinForms'un kendi Location/Size değerini de ayarla; yoksa Show() pencereyi (0,0)'a taşır.
        Bounds = new Rectangle(_pos, new Size(size, size));

        _memDc = Native.CreateCompatibleDC(IntPtr.Zero);
        _origBitmap = Native.SelectObject(_memDc, _sprites.Get(Anim.Idle, 0));

        _brain = new PenguinBrain(this);

        // Pil geçmişi: 30 dakikada bir sessizce kaydet (kalan süre tahmini için). Hafif okuma:
        // cihaza deneme sorusu gitmez (art arda sorular fare/klavyeyi anlık donduruyordu).
        _batteryLog.Tick += (_, _) => Task.Run(() =>
        {
            try
            {
                var devices = Features.DeviceBattery.ReadAll(CancellationToken.None, background: true);
                Features.BatteryHistory.Record(devices);
                // Düşük pil: %15 altına inen ve şarjda olmayan cihaz için BİR KEZ söyle (şarj edilene kadar tekrar yok).
                foreach (var d in devices)
                {
                    if (d.Percent is not int p) continue;
                    if (d.Charging || p > 30) { _lowWarned.Remove(d.Name); continue; }
                    if (p <= 15 && _lowWarned.Add(d.Name))
                        BeginInvoke(() => Say(L.T($"{d.Name}: şarj %{p} kaldı.", $"{d.Name}: {p}% battery left.")));
                }
            }
            catch { }
        });
        // (başlatma ApplySettings'te: ayar kapalıysa hiç çalışmaz)
        _brain.Start();

        _menu = new PenguinMenu(this);

        _selectionCopier = new Features.SelectionCopier();
        _screenshotCopier = new Features.ScreenshotCopier(this);
        _screenshotCopier.Copied += () => Say(L.T("Ekran görüntüsü panoda; Ctrl+V ile yapıştır.", "Screenshot copied; paste it with Ctrl+V."));
        ApplySettings();

        // Tam ekran algılama: appbar olarak kaydol (yer ayırmadan). Windows, tam ekran bir
        // uygulama açılıp kapandığında ABN_FULLSCREENAPP gönderir → sürekli kontrol yok, CPU %0.
        var abd = NewAppBarData();
        _appBarRegistered = Native.SHAppBarMessage(Native.ABM_NEW, ref abd) != IntPtr.Zero;

        // Yedek: Windows tam ekran "kapandı" haberini bazen göndermiyor (oyun çöküp kapanınca, tarayıcıda
        // tam ekran video vb.). O zaman penguen gizli ve "seçince kopyala" kapalı kalıyordu. Ön plan penceresi
        // her değiştiğinde durumu kendimiz de doğrularız. Olay tabanlı: pencere değişmedikçe hiçbir şey çalışmaz.
        _foregroundProc = (_, _, hwnd, _, _, _, _) => RecheckFullscreen(hwnd);
        _foregroundHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _foregroundProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
    }

    private Native.WinEventDelegate? _foregroundProc; // GC toplamasın diye alanda
    private IntPtr _foregroundHook;
    private bool _fullscreenApp;  // herhangi bir ekranda tam ekran uygulama var mı (kancayı askıya alan durum)

    private void RecheckFullscreen(IntPtr fg)
    {
        if (IsDisposed || fg == Handle) return;
        bool fs = Native.IsFullscreenWindow(fg);
        if (fs != _fullscreenApp) OnFullscreenChanged(fs);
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
        if (m.Msg == Native.WM_POWERBROADCAST && (int)m.WParam == Native.PBT_APMRESUMEAUTOMATIC)
        {
            // Uykudan uyandı: tam ekran durumu eskimiş olabilir; internet gelsin diye 60 sn sonra güncellemeye bak.
            RecheckFullscreen(Native.GetForegroundWindow());
            MaybeAutoUpdateCheck(60_000);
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
            _fullscreenApp = true;
            _selectionCopier?.SetSuspended(true);

            // Başka bir monitördeki tam ekran uygulama penguene engel değil.
            if (Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST) !=
                Native.MonitorFromWindow(Handle, Native.MONITOR_DEFAULTTONEAREST))
                return;
        }
        else
        {
            _fullscreenApp = false;
            _selectionCopier?.SetSuspended(false);
            MaybeAutoUpdateCheck(10_000); // oyundayken ertelenen güncelleme kontrolü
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
        // Açılıştaki derlemenin (JIT) kullandığı belleği birkaç saniye sonra bir kez bırak.
        var startupTrim = new System.Windows.Forms.Timer { Interval = 8000 };
        startupTrim.Tick += (_, _) => { startupTrim.Stop(); startupTrim.Dispose(); ReleaseMemory(); };
        startupTrim.Start();
        Features.SelfUpdate.CleanupOldDownloads();
        MaybeAutoUpdateCheck(15_000);
        if (!_settings.Welcomed)
        {
            _settings.Welcomed = true;
            _settings.Save();
            BeginInvoke(() => Say(L.T("Merhaba, ben Penguin! Bir şey lazım olursa bana tıkla.", "Hi, I'm Penguin! Click me whenever you need something.")));
        }
    }

    private bool _updateCheckPending;

    /// <summary>
    /// Otomatik güncelleme açıksa ve son bakıştan 24 saat geçtiyse, <paramref name="delayMs"/> sonra BİR KEZ bakar.
    /// Sadece olaylarla çağrılır: açılış, uykudan uyanma, tam ekran uygulamanın kapanması.
    /// (Eskiden sadece açılışta bakılıyordu: bilgisayar hiç kapatılmayıp uyku/uyan ile kullanılınca güncelleme gelmiyordu.)
    /// </summary>
    private void MaybeAutoUpdateCheck(int delayMs)
    {
        if (_updateCheckPending || !_settings.AutoUpdate) return;
        if (_settings.LastUpdateCheck is { } last && (DateTime.Now - last).TotalHours < 24) return;
        _updateCheckPending = true;
        var updateCheck = new System.Windows.Forms.Timer { Interval = delayMs }; // tek seferlik, sonra atılır
        updateCheck.Tick += async (_, _) =>
        {
            updateCheck.Stop(); updateCheck.Dispose();
            _updateCheckPending = false;
            await CheckSelfUpdateAsync();
        };
        updateCheck.Start();
    }

    /// <summary>GitHub'da Penguin'in yeni sürümü var mı? Varsa sorar, onaylanırsa indirip kurar ve kapanır.</summary>
    private bool _checkingSelfUpdate;

    /// <param name="manual">Ayarlar'daki "Şimdi denetle": tam ekran/gizli olsa da bakar ve sonucu söyler.</param>
    private async Task CheckSelfUpdateAsync(bool manual = false)
    {
        if (_checkingSelfUpdate) return;
        if (!manual && (_fullscreen || _userHidden)) return; // oyundayken / gizliyken sorma; bir sonraki açılışta yine bakar
        _checkingSelfUpdate = true;
        try { await CheckSelfUpdateCoreAsync(manual); }
        finally { _checkingSelfUpdate = false; }
    }

    private async Task CheckSelfUpdateCoreAsync(bool manual)
    {
        if (manual) Say(L.T("Yeni sürüm var mı bakıyorum…", "Checking for a new version…"));
        var release = await Features.SelfUpdate.CheckAsync();
        _settings.LastUpdateCheck = DateTime.Now;
        _settings.Save();
        ReleaseMemory();
        if (IsDisposed) return;
        if (release is null)
        {
            if (manual) Say(L.T($"Güncelim! (sürüm {Features.SelfUpdate.Current})", $"I'm up to date! (version {Features.SelfUpdate.Current})"));
            return;
        }

        using (var dlg = new ConfirmDialog(
                   L.T($"Penguin'in yeni sürümü var ({release.Tag})", $"A new Penguin is available ({release.Tag})"),
                   L.T($"Şu an {Features.SelfUpdate.Current} kullanıyorsun. İndirip kurayım mı? Birkaç saniye kapanıp yeniden açılırım; ayarların kalır.",
                       $"You're on {Features.SelfUpdate.Current}. Download and install it? I'll close and reopen in a few seconds; your settings stay."),
                   L.T("Güncelle", "Update"), _menu?.Icon))
        {
            dlg.StartPosition = FormStartPosition.CenterScreen;
            dlg.TopMost = true; // Penguin öndeki uygulama değilken de görünsün, pencerelerin arkasında kalmasın
            dlg.ShowInTaskbar = true;
            dlg.Shown += (_, _) => dlg.Activate();
            if (dlg.ShowDialog() != DialogResult.OK) return;
        }

        Say(L.T("Yeni sürümü indiriyorum…", "Downloading the new version…"));
        var (ok, error) = await Features.SelfUpdate.DownloadAndStartAsync(release);
        if (ok) { Application.Exit(); return; }
        Features.Cleaner.Log($"Penguin     güncelleme başarısız: {error}");
        Say(L.T($"Güncelleyemedim: {error}", $"Couldn't update: {error}"));
    }

    private void ApplySettings()
    {
        if (_selectionCopier != null) _selectionCopier.Enabled = _settings.CopyOnSelect;
        if (_screenshotCopier != null) _screenshotCopier.Enabled = _settings.CopyScreenshots;
        bool logBattery = _settings.BatteryEstimates && !_userHidden && !(_fullscreen && _settings.HideInFullscreen);
        if (logBattery != _batteryLog.Enabled) _batteryLog.Enabled = logBattery;
        if (TopMost != _settings.AlwaysOnTop) TopMost = _settings.AlwaysOnTop;
        EnsureReachable(); // üstte durmuyorsa görev çubuğunun arkasında kalmasın
        if (_sprites != null && _sprites.Scale != ScaleFor(_settings.PenguinSize)) ChangeScale(ScaleFor(_settings.PenguinSize));
        _settings.ApplyStartWithWindows();
        bool wasEn = L.En;
        L.Apply(_settings.Language);
        if (wasEn != L.En)
        {
            _menu?.Rebuild(); // dil değişti: menü hemen yeni dilde
            // Açık pencereler de hemen: ayar olayı bitince (Ayarlar penceresi kendi olayının içinde kapanmasın).
            if (IsHandleCreated) BeginInvoke(RelocalizeWindows);
        }
        if (_shown) UpdateVisibility(); // "tam ekranda gizlen" değişmiş olabilir
    }

    /// <summary>
    /// Dil değişince açık pencereleri aynı yerde, aynı boyutta yeni dille yeniden kurar ve durumlarını korur
    /// (arama metni, Güncellemeler sekmesi / kontrolü, Ayarlar kaydırması). Bir iş sürüyorsa (silme, kurulum,
    /// kaldırma) o pencereye dokunulmaz; yeniden açıldığında yeni dilde gelir.
    /// </summary>
    private void RelocalizeWindows()
    {
        static Rectangle? Close(Form? f)
        {
            if (f is not { IsDisposed: false }) return null;
            var b = f.WindowState == FormWindowState.Normal ? f.Bounds : f.RestoreBounds;
            f.Close();
            return b;
        }
        static void Place(Form? f, Rectangle? b) { if (f != null && b is { } r) f.Bounds = r; }

        if (_searchForm is { IsDisposed: false } search)
        {
            string q = search.Query;
            var b = Close(search);
            OpenSearch();
            Place(_searchForm, b);
            if (_searchForm != null && q.Length > 0) _searchForm.Query = q;
        }
        if (_cleanerForm is { IsDisposed: false, CanRecreate: true } cleaner)
        {
            var b = Close(cleaner);
            OpenCleaner();
            Place(_cleanerForm, b);
        }
        if (_uninstallForm is { IsDisposed: false, CanRecreate: true } uninstall)
        {
            var b = Close(uninstall);
            OpenUninstall();
            Place(_uninstallForm, b);
        }
        if (_devicesForm is { IsDisposed: false } devices)
        {
            var b = Close(devices);
            OpenDevices();
            Place(_devicesForm, b);
        }
        if (_updatesForm is { IsDisposed: false, CanRecreate: true } updates)
        {
            bool check = updates.WasChecked, computer = updates.OnComputerTab;
            var b = Close(updates);
            OpenUpdates();
            Place(_updatesForm, b);
            _updatesForm?.RestoreState(check, computer);
        }
        // Ayarlar en son: kullanıcı oradayken en üstte kalsın.
        if (_settingsForm is { IsDisposed: false } settings)
        {
            int scroll = settings.ScrollOffset;
            var b = Close(settings);
            OpenSettings();
            Place(_settingsForm, b);
            if (_settingsForm != null) _settingsForm.ScrollOffset = scroll;
        }
    }

    /// <summary>Varsayılan yer: ana ekranın sağ altı, görev çubuğunun hemen üstü.</summary>
    private static Point DefaultPosition(int size)
    {
        var wa = Screen.PrimaryScreen!.WorkingArea;
        return new Point(wa.Right - size - 120, wa.Bottom - size);
    }

    /// <summary>
    /// "Pencerelerin üstünde dursun" kapalıyken penguen görev çubuğuna ya da ekran dışına taşıyorsa
    /// (orada başka pencerelerin arkasında kalıp tıklanamaz) varsayılan yerine döner. Taşındıysa true.
    /// </summary>
    private bool EnsureReachable()
    {
        if (_settings.AlwaysOnTop || _sprites is null || !IsHandleCreated) return false;
        var rect = new Rectangle(_pos, new Size(_sprites.Size, _sprites.Size));
        if (Screen.AllScreens.Any(s => s.WorkingArea.Contains(rect))) return false;
        MoveTo(DefaultPosition(_sprites.Size));
        return true;
    }

    private void MoveTo(Point p)
    {
        _pos = p;
        Bounds = new Rectangle(p, Bounds.Size);
        if (_settings.RememberPosition) { _settings.PositionX = p.X; _settings.PositionY = p.Y; _settings.Save(); }
    }

    private SpeechBubble? _bubble;
    private DateTime _lastSearchSay;
    private readonly HashSet<string> _lowWarned = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Penguenin üstünde kısa bir konuşma balonu gösterir ve penguen bir zıplar.
    /// Penguen gizliyse / tam ekrandaysa hiçbir şey göstermez. Balon kapanınca tamamen bırakılır.
    /// </summary>
    public void Say(string text)
    {
        if (!_settings.SpeechBubbles || !Visible || _userHidden || _fullscreen || string.IsNullOrWhiteSpace(text)) return;
        if (_bubble is not { IsDisposed: false })
        {
            _bubble = new SpeechBubble();
            _bubble.FormClosed += (_, _) => { _bubble?.Dispose(); _bubble = null; };
        }
        _bubble.ShowAbove(Bounds, text, DeviceDpi);
        _brain?.OnClick();
    }

    /// <summary>Tepsiden "Pengueni yerine getir": görünür yap, varsayılan yere al, öne getir.</summary>
    public void ResetPosition()
    {
        if (_userHidden) SetUserHidden(false);
        if (_sprites != null) MoveTo(DefaultPosition(_sprites.Size));
        BringToFront();
        _brain?.OnClick(); // buradayım diye bir zıplasın
    }

    /// <summary>Boyut ayarı → piksel-art katı (DPI'a göre tam sayıya yuvarlanır).</summary>
    private int ScaleFor(int size) => Math.Max(1, (int)Math.Round(Math.Clamp(size, 1, 3) * DeviceDpi / 96.0));

    /// <summary>Penguen boyutunu değiştirir; ayakları aynı yerde kalır (alt-orta nokta sabit).</summary>
    private void ChangeScale(int scale)
    {
        var old = _sprites!;
        int oldSize = old.Size;
        var fresh = new Sprites(scale);

        Native.SelectObject(_memDc, _origBitmap); // eski kareleri bırakmadan önce DC'den çıkar
        _sprites = fresh;
        old.Dispose();

        int size = fresh.Size;
        _pos = new Point(_pos.X + (oldSize - size) / 2, _pos.Y + (oldSize - size));
        Bounds = new Rectangle(_pos, new Size(size, size));
        Draw(fresh.Get(Anim.Idle, 0));
        _brain?.OnClick(); // yeni boyutunu göstersin diye bir zıplasın
        if (_settings.RememberPosition) { _settings.PositionX = _pos.X; _settings.PositionY = _pos.Y; _settings.Save(); }
    }

    /// <summary>Ayarlar penceresini açar (zaten açıksa öne getirir).</summary>
    public void OpenSettings()
    {
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.Activate();
            return;
        }
        _settingsForm = new SettingsForm(_settings, ApplySettings, _menu!.Icon) { CheckForUpdate = () => _ = CheckSelfUpdateAsync(manual: true) };
        _settingsForm.FormClosed += (_, _) => { _settingsForm = null; CollectSoon(); };
        _settingsForm.Show();
        _settingsForm.Activate();
    }

    /// <summary>Bir pencere kapandıktan sonra belleği bir kez toplayıp Windows'a geri ver.</summary>
    private void CollectSoon() => BeginInvoke(ReleaseMemory);

    /// <summary>
    /// Boşa çıkınca belleği bırak: .NET çöp toplama + kullanılmayan sayfaları Windows'a geri ver.
    /// Açık bir pencere varsa sadece çöp toplanır (açık pencere hemen yavaşlamasın).
    /// </summary>
    public void ReleaseMemory()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers(); // COM nesneleri (arama) serbest kalsın
        GC.Collect();
        bool anyWindow = Application.OpenForms.Cast<Form>().Any(f => f != this && f is not SpeechBubble && f.Visible);
        if (!anyWindow) Native.TrimWorkingSet();
    }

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
            Say(L.T($"{app.Name} kaldırıldı. Artıklarına bakıyorum.", $"{app.Name} removed. Looking for leftovers."));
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
        _updatesForm.Checked += (rec, opt) => Say(rec > 0 ? L.T($"{rec} önerilen güncelleme var.", $"{rec} recommended updates.") : L.T("Her şey güncel!", "Everything is up to date!"));
        _updatesForm.Installed += (ok, reboot) => Say(reboot ? L.T("Kurdum; bitirmek için yeniden başlat.", "Installed; restart to finish.") : L.T($"{ok} güncelleme kurdum!", $"Installed {ok} updates!"));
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
        _cleanerForm.Cleaned += bytes => { if (bytes > 0) Say(L.T($"{Features.Cleaner.Format(bytes)} temizledim!", $"Cleaned {Features.Cleaner.Format(bytes)}!")); };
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
        _searchForm.Finished += n =>
        {
            // Her tuşta değil: sadece sonuç varsa ve 15 sn.de bir.
            if (n > 0 && (DateTime.Now - _lastSearchSay).TotalSeconds > 15) { _lastSearchSay = DateTime.Now; Say(L.T($"Buldum! {n} sonuç", $"Found it! {n} results")); }
        };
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

        _brain.Interrupt(); // eğlence animasyonundaysa bıraksın
        var before = _pos;
        _bubble?.Close(); // sürüklerken balon arkada kalmasın

        Native.ReleaseCapture();
        Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, Native.HTCAPTION, IntPtr.Zero); // bırakılana kadar döner

        Native.GetWindowRect(Handle, out var r);
        _pos = new Point(r.Left, r.Top);

        bool moved = Math.Abs(_pos.X - before.X) > 3 || Math.Abs(_pos.Y - before.Y) > 3;
        if (moved)
        {
            _brain.OnDragEnd();
            if (!EnsureReachable() && _settings.RememberPosition) { _settings.PositionX = _pos.X; _settings.PositionY = _pos.Y; _settings.Save(); }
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
            _bubble?.Dispose();
            if (_foregroundHook != IntPtr.Zero) { Native.UnhookWinEvent(_foregroundHook); _foregroundHook = IntPtr.Zero; }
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
