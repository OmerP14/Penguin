using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace Penguin.Features;

/// <summary>
/// Temizlik penceresi. Aşama 5a: SADECE tarar ve listeler, hiçbir şey silmez.
///
/// Liste kendi çizimimiz (çift tamponlu, sadece görünen satırlar çizilir → akıcı):
///  - Satırın herhangi bir yerine tıklamak işaretler/kaldırır.
///  - Grup başlığına tıklamak grubu açar/kapatır; sağdaki "Tümünü seç" o grubu seçer/kaldırır.
///  - Seçim düğmeleri son yapılanı hatırlar: "seç"ten sonra tek basış hepsini kaldırır.
/// </summary>
internal sealed class CleanerForm : Form
{
    private enum Mode { Scanning, Results, Empty, Cleaning, Done }

    private sealed class Group
    {
        public required string Key { get; init; }
        public required string Title { get; init; }
        public required string Note { get; init; }
        public required List<Leftover> Items { get; init; }
        public bool Collapsed { get; set; }
        public bool AllOn { get; set; }   // düğmenin son durumu (yapışkan)
    }

    /// <summary>Ekrandaki bir satırın yeri.</summary>
    private sealed record Slot(Group Group, Leftover? Item, int Y, int H);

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
    private readonly PillButton _rescan = new();
    private readonly Canvas _canvas = new();
    private readonly Panel _emptyView = new();
    private readonly Panel _footer = new();
    private readonly PillButton _clean = new();
    private readonly ContextMenuStrip _itemMenu = new();

    private readonly List<Group> _groups = new();
    private readonly List<Slot> _slots = new();
    private List<Leftover> _items = new();
    private Leftover? _menuItem;
    private int _hover = -1;
    private Point _mouse;
    private int _hiddenInUse;

    private readonly Bitmap _penguinSmall, _penguinBusy, _penguinHappy;

    private CancellationTokenSource? _cts;
    private Mode _mode = Mode.Scanning;
    private string _summary = "";

    public event Action<bool>? WorkingChanged;

    // Silme sürerken yeniden kurulmaz.
    public bool CanRecreate => _mode != Mode.Cleaning;

    private readonly InstalledApp? _justRemoved;

    /// <param name="justRemoved">Az önce kaldırılan program: artıkları yeni değişmiş olsa da gizlenmez, 🟢 gösterilir.</param>
    public CleanerForm(Icon icon, InstalledApp? justRemoved = null)
    {
        _justRemoved = justRemoved;
        AutoScaleMode = AutoScaleMode.None;
        Theme.ApplyWindow(this);
        Text = L.T("Temizlik", "Cleanup");
        Icon = icon;
        ClientSize = new Size(S(860), S(640));
        MinimumSize = new Size(S(620), S(400));
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        DoubleBuffered = true;

        int px = Math.Max(1, (int)Math.Round(DeviceDpi / 96.0));
        _penguinSmall = Sprites.RenderFrame(Anim.Idle, 0, px);
        _penguinBusy = Sprites.RenderFrame(Anim.Walk, 1, 2 * px);
        _penguinHappy = Sprites.RenderFrame(Anim.Happy, 2, 2 * px);

        BuildHeader();
        BuildCanvas();
        BuildEmptyView();
        BuildFooter();
        BuildItemMenu();

        Controls.Add(_canvas);
        Controls.Add(_emptyView);
        Controls.Add(_footer);
        Controls.Add(_header);
        SetMode(Mode.Scanning);
    }

    private int S(int v) => LogicalToDeviceUnits(v);

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        StartScan();
    }

    // ───────────── Arayüz parçaları ─────────────

    private void BuildHeader()
    {
        _header.Dock = DockStyle.Top;
        _header.Height = S(88);
        _header.BackColor = Theme.Night;

        void Button(PillButton b, string text, int width, EventHandler click)
        {
            b.Text = text;
            b.Size = new Size(S(width), S(34));
            b.Enabled = false;
            b.Click += click;
            _header.Controls.Add(b);
        }
        Button(_rescan, L.T("Yeniden tara", "Scan again"), 116, (_, _) => StartScan());

        _header.Resize += (_, _) =>
        {
            int y = (_header.Height - _rescan.Height) / 2;
            _rescan.Location = new Point(_header.Width - _rescan.Width - S(20), y);
        };

        _header.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            int left = S(20);
            g.DrawImage(_penguinSmall, left, (_header.Height - _penguinSmall.Height) / 2);

            int tx = left + _penguinSmall.Width + S(14);
            int tw = _rescan.Left - tx - S(16);
            TextRenderer.DrawText(g, L.T("Temizlik", "Cleanup"), Theme.Title, new Rectangle(tx, S(16), tw, S(28)), Theme.Snow,
                TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, _summary, Theme.Small, new Rectangle(tx, S(44), tw, S(40)), Theme.Mist,
                TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

            using var pen = new Pen(Theme.Line);
            g.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
        };
    }

    private void BuildCanvas()
    {
        _canvas.Dock = DockStyle.Fill;
        _canvas.BackColor = Theme.Night;
        _canvas.Paint += PaintCanvas;
        _canvas.MouseMove += (_, e) =>
        {
            _mouse = e.Location;
            int i = SlotAt(e.Y);
            SetHover(i);
            if (i >= 0 && _slots[i].Item is null) _canvas.Invalidate(SlotRect(i)); // başlıkta kutu / ok vurgusu
        };
        _canvas.MouseLeave += (_, _) => SetHover(-1);
        _canvas.MouseClick += OnCanvasClick;
        _canvas.Scroll += (_, _) => _canvas.Invalidate();
        _canvas.MouseWheel += (_, _) => _canvas.Invalidate();
        _canvas.Resize += (_, _) => _canvas.Invalidate();
        Theme.DarkScrollbars(_canvas);
    }

    private void BuildEmptyView()
    {
        _emptyView.Dock = DockStyle.Fill;
        _emptyView.BackColor = Theme.Night;
        _emptyView.Paint += (_, e) => PaintEmpty(e.Graphics);
        _emptyView.Resize += (_, _) => _emptyView.Invalidate();
    }

    private void BuildFooter()
    {
        _footer.Dock = DockStyle.Bottom;
        _footer.Height = S(64);
        _footer.BackColor = Theme.Night;

        _clean.Text = L.T("Seçilenleri temizle", "Clean selected");
        _clean.Primary = true;
        _clean.Enabled = false;
        _clean.Size = new Size(S(180), S(38));
        _clean.Click += (_, _) => StartClean();
        _footer.Controls.Add(_clean);
        _footer.Resize += (_, _) => _clean.Location = new Point(_footer.Width - _clean.Width - S(20), (_footer.Height - _clean.Height) / 2);

        _footer.Paint += (_, e) =>
        {
            var g = e.Graphics;
            using (var pen = new Pen(Theme.Line))
                g.DrawLine(pen, 0, 0, _footer.Width, 0);

            var sel = _items.Where(i => i.Checked).ToList();
            long size = sel.Sum(i => Math.Max(0, i.Size));
            string main = _mode == Mode.Cleaning ? L.T("Temizliyorum…", "Cleaning…")
                        : _mode == Mode.Done ? _doneText
                        : sel.Count == 0 ? L.T("Hiçbir şey seçili değil.", "Nothing selected.") : L.T($"Seçili: {sel.Count} öğe, {FormatSize(size)}", $"Selected: {sel.Count} items, {FormatSize(size)}");
            string note = _mode == Mode.Done ? L.T("Ayrıntılar log.txt dosyasında; sağdaki düğmeyle açabilirsin.", "Details are in log.txt; open it with the button on the right.")
                        : L.T("Program artıkları Çöp Kutusu'na gider; geçici dosyalar ve önbellekler kalıcı silinir.", "Program leftovers go to the Recycle Bin; temporary files and caches are deleted permanently.");
            _clean.Enabled = _mode == Mode.Done || (_mode == Mode.Results && sel.Count > 0);

            int w = _clean.Left - S(40);
            TextRenderer.DrawText(g, main, Theme.Strong, new Rectangle(S(20), S(12), w, S(22)), Theme.Snow,
                TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, note, Theme.Small, new Rectangle(S(20), S(34), w, S(20)), Theme.Mist,
                TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        };
    }

    private void BuildItemMenu()
    {
        _itemMenu.ShowImageMargin = false;
        _itemMenu.Items.Add(L.T("Konumu aç", "Open location"), null, (_, _) => OpenLocation(_menuItem));
        _itemMenu.Items.Add(L.T("Yolu kopyala", "Copy path"), null, (_, _) => { if (_menuItem is { } i) Clipboard.SetText(i.Path); });
        Theme.ApplyMenu(_itemMenu);
    }

    // ───────────── Tarama ─────────────

    private void StartScan()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        var cts = new CancellationTokenSource();
        _cts = cts;
        var ct = cts.Token;

        _items = new List<Leftover>();
        _groups.Clear();
        _slots.Clear();
        _hiddenInUse = 0;
        _summary = L.T("Yüklü programları okuyorum ve geride kalan klasörlere bakıyorum…", "Reading installed programs and looking for folders left behind…");
        _header.Invalidate();
        _footer.Invalidate();
        _rescan.Enabled = false;
        SetMode(Mode.Scanning);
        WorkingChanged?.Invoke(true);

        Task.Run(() =>
        {
            var result = LeftoverScanner.Scan(ct);
            if (ct.IsCancellationRequested) return;
            Post(ct, () =>
            {
                _summary = L.T($"{result.InstalledCount} yüklü programı ve {result.FoldersChecked} klasörü kontrol ettim. Boyutlara ve içeriklere bakıyorum…", $"Checked {result.InstalledCount} installed programs and {result.FoldersChecked} folders. Now looking at sizes and contents…");
                _header.Invalidate();
            });

            // Boyut + (sarı program klasörleri için) "bu ne?" analizi. Hepsi bitince bir kerede göster.
            var insights = new Dictionary<Leftover, Insight>();
            foreach (var item in result.Items)
            {
                if (ct.IsCancellationRequested) return;
                if (item.Size < 0)
                {
                    var (size, last) = LeftoverScanner.Measure(item, ct);
                    item.Size = size;
                    item.LastWrite = last;
                }
                if (item.Category == JunkCategory.Program && item.Confidence == Confidence.Medium)
                    insights[item] = FolderInsight.Analyze(item, ct);
            }
            Post(ct, () => ShowResults(result.Items, insights));
        }, ct);
    }

    private void Post(CancellationToken ct, Action a)
    {
        if (IsDisposed || !IsHandleCreated || ct.IsCancellationRequested) return;
        try { BeginInvoke(() => { if (!ct.IsCancellationRequested && !IsDisposed) a(); }); }
        catch (InvalidOperationException) { }
    }

    private void ShowResults(List<Leftover> items, Dictionary<Leftover, Insight> insights)
    {
        // 1) Uzun süredir dokunulmamış sahipsiz klasörler → kesin artık
        LeftoverScanner.PromoteOldOrphans(items);

        // 1b) Az önce kaldırılan programın artıkları: yeni değişmiş olsalar da kesin artıktır.
        // (Bu adaylar zaten hiçbir YÜKLÜ programla eşleşmeyenlerdir; paylaşılan klasörler buraya gelmez.)
        var removedNow = new HashSet<Leftover>();
        if (_justRemoved is { } gone)
        {
            var m = new AppMatcher(new List<InstalledApp> { gone with { Publisher = null } }, Array.Empty<string>());
            foreach (var i in items.Where(i => i.Category == JunkCategory.Program && m.Match(Path.GetFileName(i.Path)) is { Length: > 0 }))
            {
                i.Confidence = Confidence.High;
                i.Checked = !i.NeedsAdmin;
                i.Reason = L.T($"Az önce kaldırdığın \"{gone.Name}\" programından kaldı", $"Left behind by \"{gone.Name}\", which you just removed");
                removedNow.Add(i);
            }
        }

        // 2) Sarı program klasörleri: kullanımda olanları gizle, "bu ne?" analizine göre karar ver
        var recent = DateTime.Now.AddDays(-3);
        var hide = new HashSet<Leftover>();
        foreach (var i in items.Where(i => i.Category == JunkCategory.Program && i.Confidence == Confidence.Medium && !removedNow.Contains(i)))
        {
            if (i.LastWrite > recent) { hide.Add(i); continue; }           // son 3 günde kullanılmış → dokunma
            if (!insights.TryGetValue(i, out var ins)) continue;
            switch (ins.Verdict)
            {
                case Verdict.Keep:
                    hide.Add(i);
                    break;
                case Verdict.Junk:
                    i.Confidence = Confidence.High;
                    i.Checked = true;
                    i.Reason = ins.What;
                    break;
                default:
                    i.Reason = ins.What;
                    break;
            }
        }
        _hiddenInUse = hide.Count;

        // Yönetici izni isteyenler varsayılan işaretsiz: normal temizlikte Windows izin penceresi hiç çıkmaz.
        // Kullanıcı kendisi işaretlerse UAC bir kez sorar.
        foreach (var i in items.Where(i => i.NeedsAdmin))
            i.Checked = false;

        // 3) Temizlenecek bir şeyi olmayan çöp konumlarını gösterme (ör. boş Temp)
        _items = items.Where(i => !hide.Contains(i))
                      .Where(i => i.Category is JunkCategory.Program or JunkCategory.Shortcut || i.Size > 0)
                      .ToList();

        BuildGroups();
        long total = _items.Sum(i => Math.Max(0, i.Size));
        long chosen = _items.Where(i => i.Checked).Sum(i => Math.Max(0, i.Size));
        int unsure = _items.Count(i => i.Confidence == Confidence.Medium && i.Category == JunkCategory.Program);
        _summary = L.T($"{FormatSize(total)} buldum, emin olduğum {FormatSize(chosen)} işaretli.", $"Found {FormatSize(total)}; the {FormatSize(chosen)} I'm sure about is selected.") +
                   (unsure > 0 ? L.T($" {unsure} tanesi senin kararın.", $" {unsure} are up to you.") : "") +
                   (_hiddenInUse > 0 ? L.T($" Kullanımdaki {_hiddenInUse} klasörü gizledim.", $" I hid {_hiddenInUse} folders that are in use.") : "");
        _header.Invalidate();
        _footer.Invalidate();
        SetMode(_items.Count == 0 ? Mode.Empty : Mode.Results);

        _rescan.Enabled = true;
        WorkingChanged?.Invoke(false);
    }

    private void BuildGroups()
    {
        _groups.Clear();
        List<Leftover> Of(JunkCategory c, Confidence? conf = null) => _items
            .Where(i => i.Category == c && (conf is null || i.Confidence == conf))
            .OrderByDescending(i => i.Size).ToList();

        void Add(string key, string title, string note, List<Leftover> list)
        {
            if (list.Count == 0) return;
            _groups.Add(new Group { Key = key, Title = title, Note = note, Items = list, AllOn = list.All(i => i.Checked), Collapsed = true });
        }
        Add("program", L.T("Kaldırılmış programlardan kalanlar", "Left behind by removed programs"), L.T("Hiçbir yüklü programa ait değil.", "Not owned by any installed program."), Of(JunkCategory.Program, Confidence.High));
        Add("temp", L.T("Geçici dosyalar", "Temporary files"), L.T("Sadece içleri temizlenir, klasörler kalır.", "Only their contents are cleaned; the folders stay."), Of(JunkCategory.Temp));
        Add("reports", L.T("Hata raporları ve çökme dökümleri", "Error reports and crash dumps"), L.T("Windows ve programların bıraktığı raporlar.", "Reports left by Windows and programs."), Of(JunkCategory.Reports));
        Add("links", L.T("Kırık kısayollar", "Broken shortcuts"), L.T("Başlat menüsünde artık olmayan programları gösterenler.", "Start menu shortcuts to programs that no longer exist."), Of(JunkCategory.Shortcut));
        Add("shader", L.T("Eski oyun önbellekleri", "Old game caches"), L.T("Sadece 2 aydır kullanılmayanlar; oyunların yavaşlamaz.", "Only ones unused for 2 months; your games won't slow down."), Of(JunkCategory.ShaderCache));
        Add("cache", L.T("Geliştirici önbellekleri", "Developer caches"), L.T("npm, pip gibi; silinirse gerektiğinde yeniden indirilir.", "Like npm and pip; downloaded again when needed."), Of(JunkCategory.Cache));
        Add("unsure", L.T("Senin kararın", "Your call"), L.T("Ne olduklarını yanlarına yazdım.", "I wrote what each one is next to it."), Of(JunkCategory.Program, Confidence.Medium));
        Add("shots", L.T("Eski ekran görüntüleri", "Old screenshots"), L.T("30 günden eski resimler; Çöp Kutusu'na gider.", "Images older than 30 days; they go to the Recycle Bin."), Of(JunkCategory.Screenshots));
        Add("bin", L.T("Geri Dönüşüm Kutusu", "Recycle Bin"), L.T("Boşaltılırsa geri alınamaz.", "Emptying it can't be undone."), Of(JunkCategory.RecycleBin));
        Relayout();
    }

    /// <summary>Satırların yerlerini hesapla (kapalı grupların öğeleri atlanır).</summary>
    private void Relayout()
    {
        _slots.Clear();
        int y = S(6);
        foreach (var g in _groups)
        {
            _slots.Add(new Slot(g, null, y, S(50)));
            y += S(50);
            if (g.Collapsed) continue;
            foreach (var i in g.Items)
            {
                _slots.Add(new Slot(g, i, y, S(74)));
                y += S(74);
            }
            y += S(6);
        }
        _canvas.AutoScrollMinSize = new Size(0, y + S(8));
        _hover = -1;
        _canvas.Invalidate();
    }

    // ───────────── Çizim ─────────────

    private void PaintCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Night);
        int oy = _canvas.AutoScrollPosition.Y;
        int width = _canvas.ClientSize.Width;

        for (int i = 0; i < _slots.Count; i++)
        {
            var s = _slots[i];
            var r = new Rectangle(0, s.Y + oy, width, s.H);
            if (!r.IntersectsWith(e.ClipRectangle)) continue;   // sadece görünenleri çiz
            if (s.Item is null) DrawHeader(g, s.Group, r, i == _hover);
            else DrawItem(g, s.Item, r, i == _hover);
        }
    }

    // Satır içi ölçüler: grup kutusu satırlardaki kutularla AYNI sütunda durur.
    private int BoxX => S(10) + S(16);

    /// <summary>Grup başlığındaki onay kutusunun tıklanabilir alanı (kutu + çevresi).</summary>
    private Rectangle GroupCheckHit(Rectangle r) => new(r.X, r.Y, BoxX + S(18) + S(14), r.Height);

    private Rectangle ChevronRect(Rectangle r) =>
        new(r.Right - S(20) - S(30), r.Y + (r.Height - S(30)) / 2, S(30), S(30));

    private void DrawHeader(Graphics g, Group grp, Rectangle r, bool hover)
    {
        int on = grp.Items.Count(i => i.Checked);
        var state = on == 0 ? CheckState.Unchecked : on == grp.Items.Count ? CheckState.Checked : CheckState.Indeterminate;
        bool boxHover = hover && GroupCheckHit(r).Contains(_mouse);
        bool chevHover = hover && !boxHover;

        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Grup onay kutusu (✓ hepsi, – bir kısmı, boş hiçbiri)
        var box = new Rectangle(BoxX, r.Y + (r.Height - S(18)) / 2, S(18), S(18));
        DrawCheck(g, box, state, boxHover);

        // Güven rengi
        bool green = grp.Items.All(i => i.Confidence == Confidence.High);
        int dot = S(10);
        using (var d = new SolidBrush(green ? Theme.Safe : Theme.Caution))
            g.FillEllipse(d, box.Right + S(14), r.Y + (r.Height - dot) / 2, dot, dot);

        // Aç/kapa: sağda, üzerine gelince yuvarlak vurgu
        var cr = ChevronRect(r);
        if (chevHover)
        {
            using var hb = new SolidBrush(Theme.IceHover);
            g.FillEllipse(hb, cr);
        }
        int cx = cr.X + cr.Width / 2, cy = cr.Y + cr.Height / 2;
        using (var pen = new Pen(chevHover ? Theme.Snow : Theme.Mist, S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            var pts = grp.Collapsed
                ? new[] { new Point(cx - S(5), cy - S(2)), new Point(cx, cy + S(3)), new Point(cx + S(5), cy - S(2)) }  // ⌄ kapalı: aç
                : new[] { new Point(cx - S(5), cy + S(2)), new Point(cx, cy - S(3)), new Point(cx + S(5), cy + S(2)) }; // ⌃ açık: kapat
            g.DrawLines(pen, pts);
        }
        g.SmoothingMode = SmoothingMode.None;

        // Başlık + özet ("3/23 seçili")
        int tx = box.Right + S(14) + dot + S(10);
        int tw = cr.Left - tx - S(12);
        long size = grp.Items.Sum(i => Math.Max(0, i.Size));
        long chosen = grp.Items.Where(i => i.Checked).Sum(i => Math.Max(0, i.Size));
        TextRenderer.DrawText(g, grp.Title, Theme.Strong, new Rectangle(tx, r.Y + S(7), tw, S(22)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        string sub = on == 0
            ? L.T($"{grp.Items.Count} öğe, {FormatSize(size)}. {grp.Note}", $"{grp.Items.Count} items, {FormatSize(size)}. {grp.Note}")
            : L.T($"{on}/{grp.Items.Count} seçili, {FormatSize(chosen)}. {grp.Note}", $"{on}/{grp.Items.Count} selected, {FormatSize(chosen)}. {grp.Note}");
        TextRenderer.DrawText(g, sub, Theme.Small, new Rectangle(tx, r.Y + S(28), tw, S(18)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

        // Gruplar arası ince ayırıcı
        using var line = new Pen(Theme.Line);
        g.DrawLine(line, S(10), r.Y, r.Right - S(10), r.Y);
    }

    private void DrawItem(Graphics g, Leftover item, Rectangle b, bool hover)
    {
        var pill = new Rectangle(b.X + S(10), b.Y + S(2), b.Width - S(20), b.Height - S(4));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (hover || item.Checked)
        {
            using var path = Theme.RoundRect(pill, S(6));
            using var fill = new SolidBrush(hover ? Theme.IceHover : Theme.Ice);
            g.FillPath(fill, path);
        }

        // Onay kutusu (sadece görsel; satırın tamamı tıklanabilir)
        var box = new Rectangle(pill.X + S(16), b.Y + (b.Height - S(18)) / 2, S(18), S(18));
        DrawCheck(g, box, item.Checked);

        int dot = S(10);
        using (var d = new SolidBrush(item.Confidence == Confidence.High ? Theme.Safe : Theme.Caution))
            g.FillEllipse(d, box.Right + S(14), b.Y + S(17), dot, dot);
        g.SmoothingMode = SmoothingMode.None;

        int tx = box.Right + S(14) + dot + S(10);
        int rightW = S(110);
        int tw = pill.Right - S(16) - rightW - tx;
        const TextFormatFlags line = TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

        TextRenderer.DrawText(g, item.Name, Theme.Strong, new Rectangle(tx, b.Y + S(10), tw, S(22)), Theme.Snow, line | TextFormatFlags.EndEllipsis);
        if (item.NeedsAdmin)
        {
            int nw = Math.Min(tw - S(90), TextRenderer.MeasureText(g, item.Name, Theme.Strong).Width);
            var tag = new Rectangle(tx + nw + S(8), b.Y + S(12), S(84), S(18));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Theme.RoundRect(tag, S(9)))
            using (var pen = new Pen(Theme.Line))
                g.DrawPath(pen, path);
            g.SmoothingMode = SmoothingMode.None;
            TextRenderer.DrawText(g, L.T("yönetici izni", "admin rights"), Theme.Small, tag, Theme.Mist,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        TextRenderer.DrawText(g, item.Reason, Theme.Small, new Rectangle(tx, b.Y + S(32), tw, S(18)), Theme.Mist, line | TextFormatFlags.EndEllipsis);
        string where = item.Category == JunkCategory.Program ? $"{item.Location} › {Path.GetFileName(item.Path)}"
                     : item.Kind == LeftoverKind.BrokenShortcut ? item.Location : item.Path;
        TextRenderer.DrawText(g, where, Theme.Small, new Rectangle(tx, b.Y + S(50), tw, S(18)), Theme.Dim, line | TextFormatFlags.PathEllipsis);

        const TextFormatFlags right = TextFormatFlags.Right | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        int rx = pill.Right - S(16) - rightW;
        TextRenderer.DrawText(g, FormatSize(item.Size), Theme.Strong, new Rectangle(rx, b.Y + S(10), rightW, S(22)), Theme.Snow, right);
        if (item.LastWrite > DateTime.MinValue)
            TextRenderer.DrawText(g, item.LastWrite.ToString("d MMM yyyy", L.Culture), Theme.Small,
                new Rectangle(rx, b.Y + S(32), rightW, S(18)), Theme.Mist, right);
    }

    private void DrawCheck(Graphics g, Rectangle box, bool on) =>
        DrawCheck(g, box, on ? CheckState.Checked : CheckState.Unchecked, false);

    private void DrawCheck(Graphics g, Rectangle box, CheckState state, bool hover)
    {
        using var path = Theme.RoundRect(box, S(4));
        if (state == CheckState.Unchecked)
        {
            using var pen = new Pen(hover ? Theme.Snow : Theme.Mist, S(1));
            g.DrawPath(pen, path);
            return;
        }
        using (var f = new SolidBrush(hover ? ControlPaint.Light(Theme.Beak, 0.15f) : Theme.Beak)) g.FillPath(f, path);
        using var mark = new Pen(Theme.Night, S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (state == CheckState.Checked)
            g.DrawLines(mark, new[]
            {
                new Point(box.X + S(4), box.Y + S(9)), new Point(box.X + S(8), box.Y + S(13)), new Point(box.X + S(14), box.Y + S(5)),
            });
        else
            g.DrawLine(mark, box.X + S(5), box.Y + box.Height / 2, box.Right - S(5), box.Y + box.Height / 2); // bir kısmı seçili
    }

    private void PaintEmpty(Graphics g)
    {
        var (img, title, sub) = _mode switch
        {
            Mode.Scanning => (_penguinBusy, L.T("Tarıyorum…", "Scanning…"), L.T("Yüklü programları okuyorum, kalan klasörlerin içine bakıp ne olduklarını anlamaya çalışıyorum. Hiçbir şey silmiyorum.", "Reading installed programs and looking inside leftover folders to understand what they are. Nothing is deleted.")),
            Mode.Cleaning => (_penguinBusy, L.T("Temizliyorum…", "Cleaning…"), L.T("Her öğeyi silmeden önce bir kez daha kontrol ediyorum. Kullanımdaki dosyaları atlıyorum.", "Checking every item once more before deleting. Files in use are skipped.")),
            Mode.Done => (_penguinHappy, _doneTitle, _doneText),
            _ => (_penguinHappy, L.T("Temiz görünüyor.", "Looks clean."), L.T("Temizlenecek bir şey bulamadım.", "Nothing to clean.")),
        };

        int w = _emptyView.Width, h = _emptyView.Height;
        int y = Math.Max(S(12), (h - img.Height - S(90)) / 2);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(img, (w - img.Width) / 2, y);
        y += img.Height + S(16);
        int textW = Math.Min(w - S(48), S(500));
        int textX = (w - textW) / 2;
        TextRenderer.DrawText(g, title, Theme.Title, new Rectangle(textX, y, textW, S(28)), Theme.Snow,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, sub, Theme.Body, new Rectangle(textX, y + S(30), textW, S(48)), Theme.Mist,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }

    // ───────────── Etkileşim ─────────────

    private int SlotAt(int mouseY)
    {
        int y = mouseY - _canvas.AutoScrollPosition.Y;
        for (int i = 0; i < _slots.Count; i++)
            if (y >= _slots[i].Y && y < _slots[i].Y + _slots[i].H) return i;
        return -1;
    }

    private Rectangle SlotRect(int i) =>
        new(0, _slots[i].Y + _canvas.AutoScrollPosition.Y, _canvas.ClientSize.Width, _slots[i].H);

    private void SetHover(int i)
    {
        if (i == _hover) return;
        if (_hover >= 0 && _hover < _slots.Count) _canvas.Invalidate(SlotRect(_hover));
        _hover = i;
        if (i >= 0 && i < _slots.Count) _canvas.Invalidate(SlotRect(i));
        _canvas.Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
    }

    private void OnCanvasClick(object? sender, MouseEventArgs e)
    {
        int i = SlotAt(e.Y);
        if (i < 0) return;
        var s = _slots[i];

        if (e.Button == MouseButtons.Right)
        {
            if (s.Item is null) return;
            _menuItem = s.Item;
            _itemMenu.Show(_canvas, e.Location);
            return;
        }
        if (e.Button != MouseButtons.Left) return;

        if (s.Item is null)
        {
            if (GroupCheckHit(SlotRect(i)).Contains(e.Location))
            {
                // Grup kutusu: son durumun tersi (tümü seçiliyken ya da "tümünü seç"ten sonra tek basış hepsini kaldırır)
                s.Group.AllOn = !s.Group.AllOn;
                foreach (var it in s.Group.Items) it.Checked = s.Group.AllOn;
                SelectionChanged();
            }
            else
            {
                s.Group.Collapsed = !s.Group.Collapsed;
                Relayout();
            }
            return;
        }

        // Satırın herhangi bir yerine tıklamak işaretler/kaldırır.
        s.Item.Checked = !s.Item.Checked;
        // Grup durumu: hepsi seçildiyse "seçili", hiçbiri kalmadıysa "seçili değil"; arada son durum korunur.
        if (s.Group.Items.All(x => x.Checked)) s.Group.AllOn = true;
        else if (s.Group.Items.All(x => !x.Checked)) s.Group.AllOn = false;
        SelectionChanged(SlotRect(i));
    }

    private void SelectionChanged(Rectangle? only = null)
    {
        if (only is { } r)
        {
            _canvas.Invalidate(r);
            // Grup başlıklarındaki "x seçili" sayısı da değişti: sadece başlıkları yeniden çiz.
            for (int i = 0; i < _slots.Count; i++)
                if (_slots[i].Item is null) _canvas.Invalidate(SlotRect(i));
        }
        else
        {
            _canvas.Invalidate();
        }
        _footer.Invalidate();
    }

    private void OpenLocation(Leftover? item)
    {
        if (item is null) return;
        try
        {
            if (item.Kind != LeftoverKind.Folder || File.Exists(item.Path))
                Process.Start(SafeFile.WindowsDir("explorer.exe"), $"/select,\"{item.Path}\"")?.Dispose();
            else
                Process.Start(SafeFile.WindowsDir("explorer.exe"), $"\"{item.Path}\"")?.Dispose();
        }
        catch { }
    }

    private void SetMode(Mode m)
    {
        _mode = m;
        _canvas.Visible = m == Mode.Results;
        _emptyView.Visible = m != Mode.Results;
        _emptyView.Invalidate();
        _clean.Text = m == Mode.Done ? L.T("Kaydı aç", "Open log") : L.T("Seçilenleri temizle", "Clean selected");
        _clean.Primary = m != Mode.Done;
        _footer.Invalidate();
    }

    // ───────────── Temizlik ─────────────

    private string _doneTitle = "", _doneText = "";

    /// <summary>Bitti ekranında düğme "Kaydı aç" olur; yoksa onay alıp temizler.</summary>
    private void StartClean()
    {
        if (_mode == Mode.Done)
        {
            try { Process.Start(SafeFile.System32("notepad.exe"), $"\"{Cleaner.LogPath}\"")?.Dispose(); } catch { }
            return;
        }

        var selected = _items.Where(i => i.Checked).ToList();
        if (selected.Count == 0) return;

        using (var dlg = new CleanConfirmDialog(selected, Icon!))
            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;

        var cts = new CancellationTokenSource();
        _cts?.Dispose();
        _cts = cts;
        var ct = cts.Token;
        SetMode(Mode.Cleaning);
        _rescan.Enabled = false;
        WorkingChanged?.Invoke(true);

        var normal = selected.Where(i => !i.NeedsAdmin).ToList();
        var admin = selected.Where(i => i.NeedsAdmin).ToList();

        Task.Run(() =>
        {
            var a = Cleaner.Run(normal, ct);
            var b = admin.Count > 0 ? Cleaner.RunElevated(admin, ct) : new CleanResult(0, 0, 0, 0);
            Post(ct, () => ShowDone(new CleanResult(a.FreedBytes + b.FreedBytes, a.Done + b.Done, a.Skipped + b.Skipped, b.Denied)));
        }, ct);
    }

    private void ShowDone(CleanResult r)
    {
        Cleaned?.Invoke(r.FreedBytes);
        _doneTitle = r.FreedBytes > 0 ? L.T($"{FormatSize(r.FreedBytes)} temizledim!", $"Cleaned {FormatSize(r.FreedBytes)}!") : L.T("Temizlenecek bir şey kalmamış.", "Nothing left to clean.");
        var parts = new List<string> { L.T($"{r.Done} öğe temizlendi.", $"{r.Done} items cleaned.") };
        if (r.Skipped > 0) parts.Add(L.T($"{r.Skipped} öğe kullanımda ya da artık uygun olmadığı için atlandı.", $"{r.Skipped} items were skipped because they're in use or no longer qualify."));
        if (r.Denied > 0) parts.Add(L.T($"Yönetici izni verilmediği için {r.Denied} öğeye dokunulmadı.", $"{r.Denied} items were left alone because admin rights weren't given."));
        _doneText = string.Join(" ", parts);
        _summary = L.T("Bitti. Yeniden tararsan güncel durumu görürsün.", "Done. Scan again to see the current state.");
        _header.Invalidate();
        _rescan.Enabled = true;
        SetMode(Mode.Done);
        WorkingChanged?.Invoke(false);
    }

    /// <summary>Temizlik bitince kaç bayt temizlendi (penguen sevinsin diye).</summary>
    public event Action<long>? Cleaned;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        < 0 => "…",
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.#} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.##} GB",
    };

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        WorkingChanged?.Invoke(false);
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _itemMenu.Dispose();
            _penguinSmall.Dispose();
            _penguinBusy.Dispose();
            _penguinHappy.Dispose();
        }
        base.Dispose(disposing);
    }
}
