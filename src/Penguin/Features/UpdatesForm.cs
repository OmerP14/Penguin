using System.Drawing.Drawing2D;
using System.Globalization;

namespace Penguin.Features;

/// <summary>
/// Güncellemeler penceresi — iki sekme, sade dil:
///  • Güncellemeler: "Önerilenler" (işaretli) ve "İsteğe bağlı" (sürücüler, önizlemeler; işaretsiz).
///    Teknik başlıklar anlaşılır adlara çevrilir; asıl başlık altta küçük durur.
///  • Bilgisayarım: donanım ve sürücü bilgisi (sadece okuma, çevrimdışı).
/// İnternet sadece "Güncellemeleri kontrol et" ile; asla kendiliğinden yeniden başlatmaz.
/// </summary>
internal sealed class UpdatesForm : Form
{
    private enum Phase { NotChecked, Checking, Results, Installing, Done }
    private enum Tab { Updates, Computer }

    private sealed class Group
    {
        public required string Title { get; init; }
        public required string Note { get; init; }
        public List<UpdateItem>? Updates { get; init; }
        public List<SysItem>? Info { get; init; }
        public bool AllOn { get; set; }
    }

    private sealed record Slot(Group Group, UpdateItem? Update, SysItem? Info, int Y, int H)
    {
        public bool IsHeader => Update is null && Info is null;
    }

    private sealed class Canvas : Panel
    {
        public Canvas()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            AutoScroll = true;
        }
    }

    private readonly Panel _header = new();
    private readonly PillButton _check = new();
    private readonly Panel _tabs = new();
    private readonly Canvas _canvas = new();
    private readonly Panel _footer = new();
    private readonly PillButton _install = new();

    private readonly List<Group> _updateGroups = new();
    private readonly List<Group> _infoGroups = new();
    private readonly List<Slot> _slots = new();
    private readonly Bitmap _penguinSmall, _penguinBig, _penguinBusy, _penguinHappy;

    private Phase _phaseValue = Phase.NotChecked;

    // Kontrol / kurulum sürerken başlıktaki penguen paytaklar ve sürücülerde "Bakılıyor…" noktaları ilerler.
    // Bu zamanlayıcı SADECE o sırada çalışır; bitince durur.
    private readonly System.Windows.Forms.Timer _busyTimer = new() { Interval = 160 };
    private int _busyFrame;
    private Bitmap[] _walkSmall = Array.Empty<Bitmap>();

    private Phase _phase
    {
        get => _phaseValue;
        set
        {
            _phaseValue = value;
            bool busy = value is Phase.Checking or Phase.Installing;
            if (busy && !_busyTimer.Enabled) _busyTimer.Start();
            if (!busy && _busyTimer.Enabled) { _busyTimer.Stop(); _header.Invalidate(); _canvas.Invalidate(); }
        }
    }
    private Tab _tab = Tab.Updates;
    private string _headline = L.T("Güncellemeleri henüz kontrol etmedim", "I haven't checked for updates yet");
    private string _sub = L.T("Kontrol için internete bağlanırım; sadece sen bastığında. İş bitince bağlantı kapanır.", "I go online only when you press the button, and disconnect when done.");
    private int _hover = -1;
    private Point _mouse;
    private Rectangle _tabUpdatesRect, _tabComputerRect;
    private List<UpdateItem>? _driverUpdates;   // asıl kontrol bittiyse: Windows Update'in önerdiği sürücüler

    public event Action<bool>? WorkingChanged;
    /// <summary>Asıl kontrol bitti (önerilen, isteğe bağlı) ve kurulum bitti (kurulan, yeniden başlatma) — penguen konuşsun diye.</summary>
    public event Action<int, int>? Checked;
    public event Action<int, bool>? Installed;

    // Dil değişince yeniden kurulma: kurulum / kontrol sürerken yapılmaz; kontrol edildiyse tekrarlanır, sekme korunur.
    public bool CanRecreate => _phase is not (Phase.Checking or Phase.Installing);
    public bool WasChecked => _phase is Phase.Results or Phase.Done;
    public bool OnComputerTab => _tab == Tab.Computer;
    public void RestoreState(bool check, bool computerTab)
    {
        if (computerTab) SwitchTab(Tab.Computer);
        if (check) StartCheck();
        if (computerTab) SwitchTab(Tab.Computer); // StartCheck sekmeyi değiştirir
    }

    public UpdatesForm(Icon icon)
    {
        AutoScaleMode = AutoScaleMode.None;
        Theme.ApplyWindow(this);
        Text = L.T("Güncellemeler", "Updates");
        Icon = icon;
        ClientSize = new Size(S(820), S(640));
        MinimumSize = new Size(S(620), S(460));
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        DoubleBuffered = true;

        int px = Math.Max(1, (int)Math.Round(DeviceDpi / 96.0));
        _penguinSmall = Sprites.RenderFrame(Anim.Idle, 0, px);
        _walkSmall = Enumerable.Range(0, Sprites.FrameCount(Anim.Walk)).Select(i => Sprites.RenderFrame(Anim.Walk, i, px)).ToArray();
        _busyTimer.Tick += (_, _) =>
        {
            _busyFrame++;
            _header.Invalidate(new Rectangle(0, 0, S(80), _header.Height));
            if (_tab == Tab.Computer && _phase == Phase.Checking) _canvas.Invalidate();
        };
        _penguinBig = Sprites.RenderFrame(Anim.Idle, 0, 2 * px);
        _penguinBusy = Sprites.RenderFrame(Anim.Walk, 1, 2 * px);
        _penguinHappy = Sprites.RenderFrame(Anim.Happy, 2, 2 * px);

        // Başlık: durum cümlesi + tek ana düğme
        _header.Dock = DockStyle.Top;
        _header.Height = S(92);
        _header.Paint += PaintHeader;
        _check.Text = L.T("Güncellemeleri kontrol et", "Check for updates");
        _check.Primary = true;
        _check.Size = new Size(S(210), S(38));
        _check.Click += (_, _) => StartCheck();
        _header.Controls.Add(_check);
        _header.Resize += (_, _) => _check.Location = new Point(_header.Width - _check.Width - S(20), (_header.Height - _check.Height) / 2);

        // Sekmeler
        _tabs.Dock = DockStyle.Top;
        _tabs.Height = S(52);
        _tabs.Paint += PaintTabs;
        _tabs.MouseClick += (_, e) =>
        {
            if (_tabUpdatesRect.Contains(e.Location)) SwitchTab(Tab.Updates);
            else if (_tabComputerRect.Contains(e.Location)) SwitchTab(Tab.Computer);
        };
        _tabs.MouseMove += (_, e) => _tabs.Cursor = _tabUpdatesRect.Contains(e.Location) || _tabComputerRect.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        typeof(Panel).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(_tabs, true);

        // İçerik
        _canvas.Dock = DockStyle.Fill;
        _canvas.BackColor = Theme.Night;
        _canvas.Paint += PaintCanvas;
        _canvas.MouseMove += (_, e) =>
        {
            _mouse = e.Location;
            int i = SlotAt(e.Y);
            SetHover(i);
            if (_tab == Tab.Computer && i >= 0)
            {
                // "Güncelle →" düğmesi üzerinde el imleci + vurgu
                bool overChip = _slots[i].Info is { Group: SystemInfo.DriverGroup } inf && MatchingUpdates(inf).Count > 0 && DriverChipRect(SlotRect(i)).Contains(e.Location);
                _canvas.Cursor = overChip ? Cursors.Hand : Cursors.Default;
                _canvas.Invalidate(SlotRect(i));
            }
        };
        _canvas.MouseLeave += (_, _) => SetHover(-1);
        _canvas.MouseClick += OnCanvasClick;
        _canvas.Scroll += (_, _) => _canvas.Invalidate();
        _canvas.MouseWheel += (_, _) => _canvas.Invalidate();
        _canvas.Resize += (_, _) => _canvas.Invalidate();
        Theme.DarkScrollbars(_canvas);

        // Alt çubuk
        _footer.Dock = DockStyle.Bottom;
        _footer.Height = S(64);
        _footer.Paint += PaintFooter;
        _install.Text = L.T("Seçilenleri kur", "Install selected");
        _install.Primary = true;
        _install.Size = new Size(S(160), S(38));
        _install.Enabled = false;
        _install.Click += (_, _) => StartInstall();
        _footer.Controls.Add(_install);
        _footer.Resize += (_, _) => _install.Location = new Point(_footer.Width - _install.Width - S(20), (_footer.Height - _install.Height) / 2);

        Controls.Add(_canvas);
        Controls.Add(_footer);
        Controls.Add(_tabs);
        Controls.Add(_header);

        // Bilgisayarım (çevrimdışı)
        var sys = SystemInfo.Read();
        _infoGroups.Add(new Group { Title = L.T("Donanım", "Hardware"), Note = "", Info = sys.Where(s => s.Group == SystemInfo.HardwareGroup).ToList() });
        var drivers = sys.Where(s => s.Group == SystemInfo.DriverGroup).ToList();
        _infoGroups.Add(new Group
        {
            Title = L.T("Sürücüler", "Drivers"),
            Note = L.T("Sürücü, Windows'un bir donanımla konuşmasını sağlayan küçük programdır. Güncel olup olmadığını \"Güncellemeleri kontrol et\" ile öğrenirsin; Penguin sürücüleri sadece Windows Update üzerinden ve sen onaylarsan günceller.", "A driver is a small program that lets Windows talk to a piece of hardware. Use \"Check for updates\" to see if it's current; Penguin updates drivers only through Windows Update, and only when you approve."),
            Info = drivers,
        });

        Relayout();
    }

    private int S(int v) => LogicalToDeviceUnits(v);

    // ───────────── Sade adlar ─────────────

    /// <summary>Windows Update'in teknik başlığını herkesin anlayacağı bir ada çevirir.</summary>
    private static string FriendlyTitle(UpdateItem u)
    {
        if (u.Source == UpdateSource.Program) return u.Title;
        string t = u.Title;
        if (u.Source == UpdateSource.Driver)
        {
            // "Razer Inc - Razer Device - 10.0.15063.0" → "Razer sürücüsü"
            string vendor = t.Split(" - ")[0].Replace(" Inc", "").Replace(" Corporation", "").Replace(" Ltd.", "").Trim();
            return L.T($"{vendor} sürücüsü", $"{vendor} driver");
        }
        if (t.Contains("Defender", StringComparison.OrdinalIgnoreCase)) return L.T("Virüs koruması güncellemesi", "Virus protection update");
        if (t.Contains("Kötü Amaçlı", StringComparison.OrdinalIgnoreCase) || t.Contains("Malicious Software", StringComparison.OrdinalIgnoreCase)) return L.T("Zararlı yazılım temizleme aracı", "Malicious software removal tool");
        if (t.Contains(".NET", StringComparison.OrdinalIgnoreCase)) return L.T(".NET güncellemesi", ".NET update");
        if (t.Contains("Toplu", StringComparison.OrdinalIgnoreCase) || t.Contains("Cumulative", StringComparison.OrdinalIgnoreCase)) return L.T("Windows toplu güncellemesi", "Windows cumulative update");
        if (t.Contains("Önizleme", StringComparison.OrdinalIgnoreCase) || t.Contains("Preview", StringComparison.OrdinalIgnoreCase)) return L.T("Windows önizleme güncellemesi", "Windows preview update");
        return L.T("Windows güncellemesi", "Windows update");
    }

    private static string Chip(UpdateItem u) => u.Source switch
    {
        UpdateSource.Program => "Program",
        UpdateSource.Driver => L.T("Sürücü", "Driver"),
        _ => "Windows",
    };

    // ───────────── Kontrol ─────────────

    private void StartCheck()
    {
        if (_phase is Phase.Checking or Phase.Installing) return;
        _phase = Phase.Checking;
        _check.Enabled = false;
        _install.Enabled = false;
        _headline = L.T("Kontrol ediyorum…", "Checking…");
        _sub = L.T("Windows Update'e ve programlara bakıyorum. Bu yarım dakika kadar sürebilir.", "Looking at Windows Update and your programs. This can take about half a minute.");
        SwitchTab(Tab.Updates);
        _header.Invalidate();
        WorkingChanged?.Invoke(true);

        Task.Run(async () =>
        {
            // 1) Hızlı: Windows Update'in bilgisayardaki son taraması + winget, AYNI ANDA (1-2 sn).
            string? wgErr = null, wuCacheErr = null;
            var wgTask = Task.Run(() => UpdateChecker.SearchWinget(out wgErr));
            var cacheTask = Task.Run(() => UpdateChecker.SearchWindows(out wuCacheErr, online: false));
            await Task.WhenAll(wgTask, cacheTask);
            var wg = wgTask.Result;
            Post(() => ShowResults(cacheTask.Result, wuCacheErr, wg, wgErr, final: false));

            // 2) Asıl kontrol: Microsoft sunucularına sor; bitince liste kendiliğinden güncellenir.
            var wu = UpdateChecker.SearchWindows(out string? wuErr, online: true);
            Post(() => ShowResults(wu ?? cacheTask.Result, wu is null ? wuErr : null, wg, wgErr, final: true));
        });
    }

    private void ShowResults(List<UpdateItem>? wu, string? wuErr, List<UpdateItem>? wg, string? wgErr, bool final)
    {
        // Kullanıcı ilk listede seçimi değiştirdiyse son listede koru.
        var previous = _updateGroups.SelectMany(g => g.Updates!).ToDictionary(u => u.Id, u => u.Checked);
        var all = (wu ?? new()).Concat(wg ?? new()).ToList();
        foreach (var u in all)
            if (previous.TryGetValue(u.Id, out bool c)) u.Checked = c;
        _updateGroups.Clear();
        _driverUpdates = final ? all.Where(u => u.Source == UpdateSource.Driver).ToList() : null;

        // Önerilenler: işaretli gelenler (Windows + programlar). İsteğe bağlı: sürücüler ve önizlemeler.
        var recommended = all.Where(u => u.Checked).OrderBy(u => u.Source == UpdateSource.Program).ToList();
        var optional = all.Where(u => !u.Checked).ToList();
        if (recommended.Count > 0)
            _updateGroups.Add(new Group { Title = L.T("Önerilenler", "Recommended"), Note = L.T("Güvenlik ve programlarının yeni sürümleri. Kurman iyi olur.", "Security fixes and new versions of your programs. Worth installing."), Updates = recommended, AllOn = true });
        if (optional.Count > 0)
            _updateGroups.Add(new Group
            {
                Title = L.T("İsteğe bağlı", "Optional"),
                Note = L.T("Sürücüler ve önizlemeler. Bir sorun yaşamıyorsan kurmana gerek yok; Windows bazen eski sürücü önerir.", "Drivers and previews. No need to install them unless something is wrong; Windows sometimes offers older drivers."),
                Updates = optional,
            });

        var problems = new List<string>();
        if (wuErr != null) problems.Add(L.T("Windows Update'e ulaşılamadı.", "Couldn't reach Windows Update."));
        if (wgErr != null) problems.Add(wgErr);

        if (!final)
        {
            // İlk (hızlı) sonuç: göster ama kurmayı asıl kontrol bitene kadar beklet.
            _phase = Phase.Checking;
            _headline = all.Count == 0 ? L.T("Şimdilik güncelleme görünmüyor", "No updates so far") : L.T($"{recommended.Count} önerilen güncelleme var", $"{recommended.Count} recommended updates");
            _sub = L.T("Windows Update'e son bir kez soruyorum; liste birazdan kendiliğinden güncellenecek.", "Asking Windows Update one last time; the list will update on its own in a moment.");
            Relayout();
            UpdateFooter();
            _header.Invalidate();
            _tabs.Invalidate();
            return;
        }

        if (all.Count == 0)
        {
            _phase = Phase.Done;
            _headline = L.T("Her şey güncel", "Everything is up to date");
            _sub = problems.Count > 0 ? string.Join(" ", problems) : L.T("Kurulacak bir şey yok. İstediğin zaman tekrar kontrol edebilirsin.", "Nothing to install. You can check again any time.");
        }
        else
        {
            _phase = Phase.Results;
            _headline = recommended.Count > 0
                ? L.T($"{recommended.Count} önerilen güncelleme var", $"{recommended.Count} recommended updates")
                : L.T("Sadece isteğe bağlı güncellemeler var", "Only optional updates");
            _sub = (optional.Count > 0 ? L.T($"Ayrıca {optional.Count} isteğe bağlı güncelleme var. ", $"There are also {optional.Count} optional updates. ") : "")
                 + L.T("İşaretlileri kurmak için alttaki düğmeye bas.", "Press the button below to install the checked ones.")
                 + (problems.Count > 0 ? " " + string.Join(" ", problems) : "");
        }

        _check.Enabled = true;
        _check.Text = L.T("Yeniden kontrol et", "Check again");
        Checked?.Invoke(recommended.Count, optional.Count);
        _check.Primary = false;
        Relayout();
        UpdateFooter();
        _header.Invalidate();
        _tabs.Invalidate();
        WorkingChanged?.Invoke(false);
    }

    // ───────────── Kurulum ─────────────

    private void StartInstall()
    {
        var selected = _updateGroups.SelectMany(g => g.Updates!).Where(u => u.Checked).ToList();
        if (selected.Count == 0 || _phase != Phase.Results) return;

        _phase = Phase.Installing;
        _check.Enabled = false;
        _install.Enabled = false;
        var windows = selected.Where(u => u.Source != UpdateSource.Program).ToList();
        var programs = selected.Where(u => u.Source == UpdateSource.Program).ToList();
        _headline = L.T($"{selected.Count} güncellemeyi kuruyorum…", $"Installing {selected.Count} updates…");
        _sub = (windows.Count > 0 ? L.T("Windows bir kez izin isteyecek. ", "Windows will ask for permission once. ") : "") + L.T("Bitene kadar pencereyi kapatma; sırayla kuruyorum.", "Don't close the window until it's done; I'm installing them one by one.");
        _header.Invalidate();
        _footer.Invalidate();
        WorkingChanged?.Invoke(true);

        Task.Run(() =>
        {
            int ok = 0, fail = 0;
            bool reboot = false, denied = false;

            if (windows.Count > 0)
            {
                foreach (var u in windows) u.Status = L.T("İndiriliyor ve kuruluyor…", "Downloading and installing…");
                Post(() => _canvas.Invalidate());
                var r = UpdateChecker.InstallWindows(windows.Select(w => w.Id).ToList(), out denied);
                string status = denied ? L.T("İzin verilmedi", "Permission denied") : r is null ? L.T("Kurulamadı", "Failed") : r.Failed == 0 ? L.T("Kuruldu", "Installed") : L.T("Bir kısmı kurulamadı", "Partly failed");
                foreach (var u in windows) u.Status = status;
                if (r != null) { ok += r.Installed; fail += r.Failed; reboot = r.RebootRequired; }
                else fail += windows.Count;
                Post(() => _canvas.Invalidate());
            }

            foreach (var p in programs)
            {
                p.Status = L.T("Kuruluyor…", "Installing…");
                Post(() => _canvas.Invalidate());
                bool success = UpdateChecker.UpgradeWinget(p.Id);
                p.Status = success ? L.T("Kuruldu", "Installed") : L.T("Kurulamadı", "Failed");
                if (success) ok++; else fail++;
                Post(() => _canvas.Invalidate());
            }

            Post(() =>
            {
                _phase = Phase.Done;
                _headline = fail == 0 && !denied ? L.T($"{ok} güncelleme kuruldu", $"{ok} updates installed") : L.T($"{ok} kuruldu, {fail} kurulamadı", $"{ok} installed, {fail} failed");
                _sub = (denied ? L.T("Windows güncellemeleri için izin verilmedi. ", "Permission for Windows updates wasn't given. ") : "")
                     + (reboot ? L.T("Bitirmek için bilgisayarı yeniden başlatman gerekiyor; kendim başlatmam.", "Restart the computer to finish; I won't restart it myself.") : L.T("Yeniden başlatmana gerek yok.", "No restart needed."));
                _check.Enabled = true;
                Installed?.Invoke(ok, reboot);
                _header.Invalidate();
                UpdateFooter();
                _canvas.Invalidate();
                WorkingChanged?.Invoke(false);
            });
        });
    }

    private void Post(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(() => { if (!IsDisposed) a(); }); } catch (InvalidOperationException) { }
    }

    // ───────────── Yerleşim ─────────────

    private void SwitchTab(Tab t)
    {
        _tab = t;
        _canvas.AutoScrollPosition = Point.Empty;
        Relayout();
        _tabs.Invalidate();
        UpdateFooter();
    }

    private void Relayout()
    {
        _slots.Clear();
        int y = S(8);
        if (_tab == Tab.Updates)
        {
            foreach (var g in _updateGroups)
            {
                _slots.Add(new Slot(g, null, null, y, S(62))); y += S(62);
                foreach (var u in g.Updates!) { _slots.Add(new Slot(g, u, null, y, S(66))); y += S(66); }
                y += S(10);
            }
        }
        else
        {
            foreach (var g in _infoGroups)
            {
                int h = string.IsNullOrEmpty(g.Note) ? S(44) : S(84);
                _slots.Add(new Slot(g, null, null, y, h)); y += h;
                foreach (var i in g.Info!) { _slots.Add(new Slot(g, null, i, y, S(58))); y += S(58); }
                y += S(10);
            }
        }
        _canvas.AutoScrollMinSize = new Size(0, y + S(8));
        _hover = -1;
        _canvas.Invalidate();
    }

    private void UpdateFooter()
    {
        int sel = _updateGroups.SelectMany(g => g.Updates!).Count(u => u.Checked);
        _install.Visible = _tab == Tab.Updates && _phase is Phase.Results or Phase.Installing;
        _install.Enabled = _phase == Phase.Results && sel > 0;
        _footer.Invalidate();
    }

    // ───────────── Çizim ─────────────

    private void PaintHeader(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Night);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        bool busy = _phase is Phase.Checking or Phase.Installing;
        var img = busy && _walkSmall.Length > 0 ? _walkSmall[(_busyFrame / 2) % _walkSmall.Length] : _penguinSmall;
        g.DrawImage(img, S(20), (_header.Height - img.Height) / 2);

        int tx = S(20) + _penguinSmall.Width + S(14);
        int tw = _check.Left - tx - S(16);
        TextRenderer.DrawText(g, _headline, Theme.Title, new Rectangle(tx, S(18), tw, S(28)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, _sub, Theme.Small, new Rectangle(tx, S(48), tw, S(38)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private void PaintTabs(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Night);
        int count = _updateGroups.Sum(x => x.Updates!.Count);
        string t1 = count > 0 ? L.T($"Güncellemeler ({count})", $"Updates ({count})") : L.T("Güncellemeler", "Updates");
        string t2 = L.T("Bilgisayarım", "My computer");

        int x = S(20), h = S(34), y = (_tabs.Height - h) / 2 - S(2);
        int w1 = TextRenderer.MeasureText(t1, Theme.Strong).Width + S(32);
        int w2 = TextRenderer.MeasureText(t2, Theme.Strong).Width + S(32);
        _tabUpdatesRect = new Rectangle(x, y, w1, h);
        _tabComputerRect = new Rectangle(x + w1 + S(6), y, w2, h);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var (rect, text, tab) in new[] { (_tabUpdatesRect, t1, Tab.Updates), (_tabComputerRect, t2, Tab.Computer) })
        {
            bool on = _tab == tab;
            if (on)
            {
                using var path = Theme.RoundRect(rect, S(8));
                using var b = new SolidBrush(Theme.Ice);
                g.FillPath(b, path);
            }
            TextRenderer.DrawText(g, text, Theme.Strong, rect, on ? Theme.Snow : Theme.Mist,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            if (on)
            {
                using var accent = new SolidBrush(Theme.Beak);
                g.FillRectangle(accent, rect.X + S(14), rect.Bottom - S(3), rect.Width - S(28), S(3));
            }
        }
        g.SmoothingMode = SmoothingMode.None;
        using var line = new Pen(Theme.Line);
        g.DrawLine(line, 0, _tabs.Height - 1, _tabs.Width, _tabs.Height - 1);
    }

    private void PaintFooter(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Night);
        using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, 0, 0, _footer.Width, 0);

        string main, note;
        if (_tab == Tab.Computer)
        {
            main = L.T("Bu sekme bilgi içindir.", "This tab is for information.");
            note = _driverUpdates is { Count: > 0 } ? L.T("Yanında \"Güncelle\" yazan sürücüye tıklarsan seni güncellemesine götürürüm.", "Click \"Update\" next to a driver and I'll take you to its update.") : L.T("Burada hiçbir şey değişmez; güncellemeler diğer sekmede.", "Nothing changes here; updates are in the other tab.");
        }
        else
        {
            int sel = _updateGroups.SelectMany(x => x.Updates!).Count(u => u.Checked);
            main = _phase switch
            {
                Phase.NotChecked or Phase.Checking => L.T("Güncellemeleri görmek için yukarıdaki düğmeye bas.", "Press the button above to see updates."),
                Phase.Installing => L.T("Kuruluyor…", "Installing…"),
                Phase.Done => L.T("Bitti.", "Done."),
                _ => sel == 0 ? L.T("Hiçbir şey seçili değil.", "Nothing selected.") : L.T($"{sel} güncelleme kurulacak", $"{sel} updates will be installed"),
            };
            note = _phase == Phase.Results
                ? L.T("Satıra tıklayarak seçimi değiştirebilirsin. Bilgisayar kendiliğinden yeniden başlamaz.", "Click a row to change the selection. The computer won't restart on its own.")
                : L.T("Her şey log.txt dosyasına yazılır.", "Everything is written to log.txt.");
        }
        int w = (_install.Visible ? _install.Left : _footer.Width) - S(40);
        TextRenderer.DrawText(g, main, Theme.Strong, new Rectangle(S(20), S(12), w, S(22)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, note, Theme.Small, new Rectangle(S(20), S(34), w, S(20)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private void PaintCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Night);

        // Güncellemeler sekmesi boşken: penguenli durum ekranı
        if (_tab == Tab.Updates && _updateGroups.Count == 0)
        {
            var (img, title, sub) = _phase switch
            {
                Phase.Checking => (_penguinBusy, L.T("Kontrol ediyorum…", "Checking…"), L.T("Windows Update'e ve programlara bakıyorum.", "Looking at Windows Update and your programs.")),
                Phase.Done => (_penguinHappy, L.T("Her şey güncel", "Everything is up to date"), L.T("Kurulacak bir güncelleme yok.", "No updates to install.")),
                _ => (_penguinBig, L.T("Henüz kontrol etmedim", "Not checked yet"), L.T("Yukarıdaki \"Güncellemeleri kontrol et\" düğmesine bas. Bilgisayarının bilgileri \"Bilgisayarım\" sekmesinde.", "Press \"Check for updates\" above. Your computer's details are in the \"My computer\" tab.")),
            };
            int w = _canvas.ClientSize.Width;
            int y = Math.Max(S(20), (_canvas.ClientSize.Height - img.Height - S(90)) / 2);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(img, (w - img.Width) / 2, y);
            y += img.Height + S(14);
            int tw = Math.Min(w - S(48), S(480));
            TextRenderer.DrawText(g, title, Theme.Title, new Rectangle((w - tw) / 2, y, tw, S(28)), Theme.Snow,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, sub, Theme.Body, new Rectangle((w - tw) / 2, y + S(30), tw, S(48)), Theme.Mist,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }

        int oy = _canvas.AutoScrollPosition.Y;
        for (int i = 0; i < _slots.Count; i++)
        {
            var s = _slots[i];
            var r = new Rectangle(0, s.Y + oy, _canvas.ClientSize.Width, s.H);
            if (!r.IntersectsWith(e.ClipRectangle)) continue;
            if (s.IsHeader) DrawGroupHeader(g, s.Group, r, i == _hover);
            else if (s.Update != null) DrawUpdate(g, s.Update, r, i == _hover);
            else DrawInfo(g, s.Info!, r);
        }
    }

    private int BoxX => S(30);
    private Rectangle GroupCheckHit(Rectangle r) => new(r.X, r.Y, r.Width, r.Height); // başlığın tamamı

    private void DrawGroupHeader(Graphics g, Group grp, Rectangle r, bool hover)
    {
        int tx = S(30);
        if (grp.Updates != null)
        {
            int on = grp.Updates.Count(u => u.Checked);
            var state = on == 0 ? CheckState.Unchecked : on == grp.Updates.Count ? CheckState.Checked : CheckState.Indeterminate;
            var box = new Rectangle(BoxX, r.Y + S(14), S(18), S(18));
            DrawCheck(g, box, state, hover && _phase == Phase.Results);
            tx = box.Right + S(14);
        }
        int tw = r.Width - tx - S(30);
        TextRenderer.DrawText(g, grp.Title, Theme.Title, new Rectangle(tx, r.Y + S(8), tw, S(28)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        if (!string.IsNullOrEmpty(grp.Note))
            TextRenderer.DrawText(g, grp.Note, Theme.Small, new Rectangle(tx, r.Y + S(36), tw, S(46)), Theme.Mist,
                TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private void DrawUpdate(Graphics g, UpdateItem u, Rectangle b, bool hover)
    {
        var card = new Rectangle(b.X + S(16), b.Y + S(3), b.Width - S(32), b.Height - S(6));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.RoundRect(card, S(8)))
        using (var fill = new SolidBrush(hover && _phase == Phase.Results ? Theme.IceHover : Theme.Ice))
            g.FillPath(fill, path);

        var box = new Rectangle(BoxX, b.Y + (b.Height - S(18)) / 2, S(18), S(18));
        DrawCheck(g, box, u.Checked ? CheckState.Checked : CheckState.Unchecked, false);

        // Tür ikonu (renkli yuvarlak): Windows / kalkan / program kutusu / sürücü çipi
        var (icon, iconColor) = u.Source switch
        {
            UpdateSource.Program => (IconKind.Package, Theme.Safe),
            UpdateSource.Driver => (IconKind.Driver, Theme.Caution),
            _ when u.Title.Contains("Defender", StringComparison.OrdinalIgnoreCase) => (IconKind.Shield, Theme.Snow),
            _ => (IconKind.Windows, Theme.Snow),
        };
        var iconBox = new Rectangle(box.Right + S(14), b.Y + (b.Height - S(36)) / 2, S(36), S(36));
        Icons.DrawBadge(g, icon, iconBox, iconColor, Theme.Night, S);
        g.SmoothingMode = SmoothingMode.None;

        // Ad + ayrıntı
        int rightW = S(150);
        int tx = iconBox.Right + S(12);
        int nameW = card.Right - S(16) - rightW - tx;
        TextRenderer.DrawText(g, FriendlyTitle(u), Theme.Strong, new Rectangle(tx, b.Y + S(12), nameW, S(22)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

        string detail = u.Source == UpdateSource.Program
            ? L.T($"{Chip(u)}, sürüm {u.Current} → {u.Available}", $"{Chip(u)}, version {u.Current} → {u.Available}")
            : $"{Chip(u)}: {u.Title}"; // asıl teknik başlık, küçük
        TextRenderer.DrawText(g, detail, Theme.Small, new Rectangle(tx, b.Y + S(36), nameW, S(18)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

        // Sağ: durum ya da boyut
        string right = u.Status ?? (u.Size > 0 ? L.T($"En fazla {Cleaner.Format(u.Size)}", $"Up to {Cleaner.Format(u.Size)}") : "");
        Color rc = u.Status is null ? Theme.Mist : u.Status == L.T("Kuruldu", "Installed") ? Theme.Safe : u.Status.EndsWith('…') ? Theme.Beak : Theme.Danger;
        TextRenderer.DrawText(g, right, u.Status is null ? Theme.Small : Theme.Strong, new Rectangle(card.Right - S(16) - rightW, b.Y, rightW, b.Height), rc,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    private void DrawInfo(Graphics g, SysItem item, Rectangle b)
    {
        int x = S(30), rightW = S(170);
        // "Ekran kartı: NVIDIA GeForce…" → üst satır tür, alt satır ad + sürüm
        string title = item.Title, detail = item.Detail;
        int colon = title.IndexOf(": ", StringComparison.Ordinal);
        if (colon > 0) { detail = $"{title[(colon + 2)..]}  ({item.Detail})"; title = title[..colon]; }

        var iconBox = new Rectangle(x, b.Y + (b.Height - S(36)) / 2, S(36), S(36));
        Icons.DrawBadge(g, IconFor(title), iconBox, Theme.Snow, Theme.Ice, S);

        int tx = iconBox.Right + S(14);
        int tw = b.Width - tx - rightW - S(30);
        TextRenderer.DrawText(g, title, Theme.Small, new Rectangle(tx, b.Y + S(6), tw, S(18)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, detail, Theme.Body, new Rectangle(tx, b.Y + S(24), tw, S(22)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

        // Sağ taraf: sürücüler için açık bir durum (kontrolden sonra), yoksa tarih.
        if (item.Group == SystemInfo.DriverGroup)
        {
            var (text, color) = DriverStatus(item);
            var tag = DriverChipRect(b);
            if (color is Color c)
            {
                bool action = text.StartsWith(L.T("Güncelle ", "Update "), StringComparison.Ordinal); // tıklanabilir düğme
                bool hot = action && tag.Contains(_mouse);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = Theme.RoundRect(tag, S(12)))
                {
                    if (action)
                    {
                        using var fill = new SolidBrush(hot ? ControlPaint.Light(c, 0.15f) : c);
                        g.FillPath(fill, path);
                    }
                    else
                    {
                        using var pen = new Pen(c);
                        g.DrawPath(pen, path);
                    }
                }
                g.SmoothingMode = SmoothingMode.None;
                TextRenderer.DrawText(g, text, action ? Theme.Strong : Theme.Small, tag, action ? Theme.Night : c,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
            else
            {
                TextRenderer.DrawText(g, text, Theme.Small, new Rectangle(b.Right - S(30) - rightW, b.Y, rightW, b.Height), Theme.Mist,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
        else if (item.DriverDate is DateTime d)
        {
            TextRenderer.DrawText(g, L.T(d.ToString("MMM yyyy", L.Culture) + " tarihli", "Dated " + d.ToString("MMM yyyy", L.Culture)), Theme.Small, new Rectangle(b.Right - S(30) - rightW, b.Y, rightW, b.Height), Theme.Mist,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
        using var line = new Pen(Theme.Line);
        g.DrawLine(line, tx, b.Bottom - 1, b.Right - S(30), b.Bottom - 1);
    }

    // Başlıklar seçili dilde gelir; ikisini de tanı.
    private static IconKind IconFor(string title) => title switch
    {
        "Windows" => IconKind.Windows,
        "İşlemci" or "Processor" => IconKind.Cpu,
        "Bellek (RAM)" or "Memory (RAM)" => IconKind.Memory,
        "Anakart" or "Motherboard" => IconKind.Board,
        "BIOS" => IconKind.Bios,
        "Ekran kartı" or "Graphics card" => IconKind.Gpu,
        "Ağ" or "Network" => IconKind.Network,
        "Bluetooth" => IconKind.Bluetooth,
        "Ses" or "Audio" => IconKind.Audio,
        "Depolama" or "Storage" => IconKind.Storage,
        _ => IconKind.Info,
    };

    /// <summary>
    /// Sürücü için sade durum: kontrol edilmediyse tarih; edildiyse Windows Update'te bu üreticinin
    /// önerilen bir sürücüsü varsa "Güncelleme var", yoksa "Güncel".
    /// </summary>
    private (string Text, Color? Color) DriverStatus(SysItem item)
    {
        string date = item.DriverDate is DateTime d ? L.T(d.ToString("MMM yyyy", L.Culture) + " tarihli", "Dated " + d.ToString("MMM yyyy", L.Culture)) : "";
        if (_phase == Phase.Checking) return (L.T("Bakılıyor", "Checking") + new string('.', 1 + (_busyFrame / 3) % 3), Theme.Dim);
        if (_driverUpdates is null) return (date, null);
        return MatchingUpdates(item).Count > 0 ? (L.T("Güncelle  →", "Update  →"), Theme.Beak) : (L.T("Güncel", "Up to date"), Theme.Safe);
    }

    /// <summary>Bu sürücünün üreticisine ait, Windows Update'in önerdiği sürücü güncellemeleri.</summary>
    private List<UpdateItem> MatchingUpdates(SysItem item)
    {
        if (_driverUpdates is null) return new();
        string provider = item.Detail.Split(',')[0].Trim();
        string firstWord = provider.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? provider;
        if (firstWord.Length < 3) return new();
        return _driverUpdates.Where(u => u.Title.Contains(firstWord, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private Rectangle DriverChipRect(Rectangle b) =>
        new(b.Right - S(30) - S(130), b.Y + (b.Height - S(24)) / 2, S(130), S(24));

    /// <summary>"Güncelle →": Güncellemeler sekmesine geç, o sürücüyü işaretle ve göster.</summary>
    private void GoToDriverUpdate(SysItem item)
    {
        var updates = MatchingUpdates(item);
        if (updates.Count == 0) return;
        foreach (var u in updates) u.Checked = true;
        foreach (var grp in _updateGroups)
            if (grp.Updates!.All(x => x.Checked)) grp.AllOn = true;
        SwitchTab(Tab.Updates);
        int i = _slots.FindIndex(s => s.Update == updates[0]);
        if (i >= 0) _canvas.AutoScrollPosition = new Point(0, Math.Max(0, _slots[i].Y - S(80)));
        _canvas.Invalidate();
        _sub = L.T($"\"{FriendlyTitle(updates[0])}\" işaretlendi. Kurmak için alttaki \"Seçilenleri kur\" düğmesine bas.", $"\"{FriendlyTitle(updates[0])}\" is checked. Press \"Install selected\" below to install it.");
        _header.Invalidate();
    }

    private void DrawCheck(Graphics g, Rectangle box, CheckState state, bool hover)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.RoundRect(box, S(4));
        if (state == CheckState.Unchecked)
        {
            using var pen = new Pen(hover ? Theme.Snow : Theme.Mist, S(1));
            g.DrawPath(pen, path);
        }
        else
        {
            using (var f = new SolidBrush(Theme.Beak)) g.FillPath(f, path);
            using var mark = new Pen(Theme.Night, S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (state == CheckState.Checked)
                g.DrawLines(mark, new[] { new Point(box.X + S(4), box.Y + S(9)), new Point(box.X + S(8), box.Y + S(13)), new Point(box.X + S(14), box.Y + S(5)) });
            else
                g.DrawLine(mark, box.X + S(5), box.Y + box.Height / 2, box.Right - S(5), box.Y + box.Height / 2);
        }
        g.SmoothingMode = SmoothingMode.None;
    }

    // ───────────── Etkileşim ─────────────

    private int SlotAt(int mouseY)
    {
        int y = mouseY - _canvas.AutoScrollPosition.Y;
        for (int i = 0; i < _slots.Count; i++)
            if (y >= _slots[i].Y && y < _slots[i].Y + _slots[i].H) return i;
        return -1;
    }

    private Rectangle SlotRect(int i) => new(0, _slots[i].Y + _canvas.AutoScrollPosition.Y, _canvas.ClientSize.Width, _slots[i].H);

    private void SetHover(int i)
    {
        if (i == _hover) return;
        if (_hover >= 0 && _hover < _slots.Count) _canvas.Invalidate(SlotRect(_hover));
        _hover = i;
        if (i >= 0 && i < _slots.Count) _canvas.Invalidate(SlotRect(i));
        bool clickable = i >= 0 && _phase == Phase.Results && _tab == Tab.Updates;
        if (_tab == Tab.Computer) return; // imleç MouseMove'da düğmeye göre ayarlanır
        _canvas.Cursor = clickable ? Cursors.Hand : Cursors.Default;
    }

    private void OnCanvasClick(object? sender, MouseEventArgs e)
    {
        // Bilgisayarım sekmesi: "Güncelle →" düğmesi
        if (e.Button == MouseButtons.Left && _tab == Tab.Computer && _phase == Phase.Results)
        {
            int k = SlotAt(e.Y);
            if (k >= 0 && _slots[k].Info is { Group: SystemInfo.DriverGroup } info
                && DriverChipRect(SlotRect(k)).Contains(e.Location) && MatchingUpdates(info).Count > 0)
                GoToDriverUpdate(info);
            return;
        }
        if (e.Button != MouseButtons.Left || _phase != Phase.Results || _tab != Tab.Updates) return;
        int i = SlotAt(e.Y);
        if (i < 0) return;
        var s = _slots[i];
        if (s.IsHeader && s.Group.Updates != null)
        {
            // Grup başlığına tıklamak: hepsini seç / hepsini kaldır (tek basış).
            s.Group.AllOn = !s.Group.AllOn;
            foreach (var u in s.Group.Updates) u.Checked = s.Group.AllOn;
        }
        else if (s.Update != null)
        {
            s.Update.Checked = !s.Update.Checked;
            var items = s.Group.Updates!;
            if (items.All(x => x.Checked)) s.Group.AllOn = true;
            else if (items.All(x => !x.Checked)) s.Group.AllOn = false;
        }
        else return;
        _canvas.Invalidate();
        UpdateFooter();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && _phase != Phase.Installing) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_phase == Phase.Installing && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true; // yarım kalan kurulum sorun çıkarabilir
            _sub = L.T("Kurulum bitene kadar pencereyi kapatamazsın.", "You can't close the window until installing finishes.");
            _header.Invalidate();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        WorkingChanged?.Invoke(false);
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _penguinSmall.Dispose();
            _busyTimer.Dispose();
            foreach (var b in _walkSmall) b.Dispose();
            _penguinBig.Dispose();
            _penguinBusy.Dispose();
            _penguinHappy.Dispose();
        }
        base.Dispose(disposing);
    }
}
