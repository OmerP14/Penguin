using System.Drawing.Drawing2D;
using System.Globalization;

namespace Pati.Features;

/// <summary>
/// Güncellemeler penceresi.
///  - Açılışta: çevrimdışı sistem raporu (donanım + sürücü sürümleri/yaşları). İnternet YOK.
///  - "Güncellemeleri kontrol et": Windows Update (Windows + sürücüler) ve winget (programlar). Sadece bu düğmeyle.
///  - "Seçilenleri kur": Windows güncellemeleri yönetici yardımcısında (UAC bir kez), programlar winget ile sırayla.
/// Asla kendiliğinden yeniden başlatmaz, arka planda kontrol etmez.
/// </summary>
internal sealed class UpdatesForm : Form
{
    private enum Phase { Report, Checking, Results, Installing, Done }

    private sealed class Group
    {
        public required string Title { get; init; }
        public required string Note { get; init; }
        public List<SysItem>? Info { get; init; }
        public List<UpdateItem>? Updates { get; init; }
        public bool Collapsed { get; set; }
        public bool AllOn { get; set; }
        public int Count => Info?.Count ?? Updates?.Count ?? 0;
    }

    private sealed record Slot(Group Group, SysItem? Info, UpdateItem? Update, int Y, int H)
    {
        public bool IsHeader => Info is null && Update is null;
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
    private readonly Canvas _canvas = new();
    private readonly Panel _footer = new();
    private readonly PillButton _install = new();
    private readonly List<Group> _groups = new();
    private readonly List<Slot> _slots = new();
    private readonly Bitmap _penguinSmall;
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    private Phase _phase = Phase.Report;
    private string _summary = "Bilgisayarının donanımı ve sürücüleri. Güncellemeleri görmek için kontrol et.";
    private string _footerText = "";
    private int _hover = -1;
    private Point _mouse;

    public event Action<bool>? WorkingChanged;

    public UpdatesForm(Icon icon)
    {
        AutoScaleMode = AutoScaleMode.None;
        Theme.ApplyWindow(this);
        Text = "Güncellemeler";
        Icon = icon;
        ClientSize = new Size(S(860), S(640));
        MinimumSize = new Size(S(620), S(420));
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        DoubleBuffered = true;
        _penguinSmall = Sprites.RenderFrame(Anim.Idle, 0, Math.Max(1, (int)Math.Round(DeviceDpi / 96.0)));

        // Başlık
        _header.Dock = DockStyle.Top;
        _header.Height = S(88);
        _header.Paint += PaintHeader;
        _check.Text = "Güncellemeleri kontrol et";
        _check.Primary = true;
        _check.Size = new Size(S(210), S(36));
        _check.Click += (_, _) => StartCheck();
        _header.Controls.Add(_check);
        _header.Resize += (_, _) => _check.Location = new Point(_header.Width - _check.Width - S(20), (_header.Height - _check.Height) / 2);

        // Liste
        _canvas.Dock = DockStyle.Fill;
        _canvas.BackColor = Theme.Night;
        _canvas.Paint += PaintCanvas;
        _canvas.MouseMove += (_, e) => { _mouse = e.Location; SetHover(SlotAt(e.Y)); };
        _canvas.MouseLeave += (_, _) => SetHover(-1);
        _canvas.MouseClick += OnClick;
        _canvas.Scroll += (_, _) => _canvas.Invalidate();
        _canvas.MouseWheel += (_, _) => _canvas.Invalidate();
        Theme.DarkScrollbars(_canvas);

        // Alt çubuk
        _footer.Dock = DockStyle.Bottom;
        _footer.Height = S(64);
        _footer.Paint += PaintFooter;
        _install.Text = "Seçilenleri kur";
        _install.Size = new Size(S(160), S(38));
        _install.Enabled = false;
        _install.Click += (_, _) => StartInstall();
        _footer.Controls.Add(_install);
        _footer.Resize += (_, _) => _install.Location = new Point(_footer.Width - _install.Width - S(20), (_footer.Height - _install.Height) / 2);

        Controls.Add(_canvas);
        Controls.Add(_footer);
        Controls.Add(_header);

        // Çevrimdışı rapor hemen
        var sys = SystemInfo.Read();
        _groups.Add(new Group
        {
            Title = "Bilgisayarın", Note = "Donanım ve Windows sürümü.",
            Info = sys.Where(s => s.Group == SystemInfo.HardwareGroup).ToList(),
        });
        var drivers = sys.Where(s => s.Group == SystemInfo.DriverGroup).ToList();
        int old = drivers.Count(d => d.IsOld);
        _groups.Add(new Group
        {
            Title = "Sürücüler", Note = old > 0 ? $"{old} tanesi 2 yıldan eski." : "Hepsi son 2 yıl içinde güncellenmiş.",
            Info = drivers,
        });
        _footerText = "Kontrol etmek için internete bağlanılır; sadece sen bastığında. İş bitince bağlantı kapanır.";
        Relayout();
    }

    private int S(int v) => LogicalToDeviceUnits(v);

    // ───────────── Kontrol ─────────────

    private void StartCheck()
    {
        if (_phase is Phase.Checking or Phase.Installing) return;
        _phase = Phase.Checking;
        _check.Enabled = false;
        _install.Enabled = false;
        _summary = "Windows Update'e ve winget'e soruyorum… Bu 1-2 dakika sürebilir.";
        _header.Invalidate();
        WorkingChanged?.Invoke(true);

        Task.Run(() =>
        {
            var wu = UpdateChecker.SearchWindows(out string? wuErr);
            var wg = UpdateChecker.SearchWinget(out string? wgErr);
            Post(() => ShowResults(wu, wuErr, wg, wgErr));
        });
    }

    private void ShowResults(List<UpdateItem>? wu, string? wuErr, List<UpdateItem>? wg, string? wgErr)
    {
        _groups.RemoveAll(g => g.Updates != null);
        foreach (var g in _groups) g.Collapsed = true; // rapor kapanır, güncellemeler öne çıkar

        void Add(string title, string note, List<UpdateItem> items)
        {
            if (items.Count == 0) return;
            _groups.Add(new Group { Title = title, Note = note, Updates = items, AllOn = items.All(i => i.Checked) });
        }
        if (wu != null)
        {
            Add("Windows güncellemeleri", "Güvenlik ve sistem güncellemeleri.", wu.Where(u => u.Source == UpdateSource.Windows).ToList());
            Add("Sürücü güncellemeleri", "Windows Update'in önerdiği sürücüler. Şu anki sürücün sorunsuzsa gerek yok; bazen eski sürüm önerilir.",
                wu.Where(u => u.Source == UpdateSource.Driver).ToList());
        }
        if (wg != null)
            Add("Program güncellemeleri", "Yüklü programların yeni sürümleri (winget).", wg);

        int total = (wu?.Count ?? 0) + (wg?.Count ?? 0);
        var problems = new List<string>();
        if (wuErr != null) problems.Add($"Windows Update'e ulaşılamadı ({wuErr}).");
        if (wgErr != null) problems.Add(wgErr);
        _summary = total == 0 ? "Her şey güncel görünüyor." : $"{total} güncelleme buldum. Önerdiklerimi işaretledim.";
        if (problems.Count > 0) _summary += " " + string.Join(" ", problems);
        if (_groups.Any(g => g.Title.StartsWith("Sürücü") && g.Info != null)
            && _groups.First(g => g.Info != null && g.Title == "Sürücüler").Info!.Any(d => d.Title.Contains("NVIDIA") || d.Title.Contains("AMD") || d.Title.Contains("Radeon")))
            _footerText = "Not: Ekran kartının en yeni sürücüsü Windows Update'e geç düşebilir; üreticinin uygulamasında daha yenisi olabilir.";
        else
            _footerText = "";

        _phase = total == 0 ? Phase.Done : Phase.Results;
        _check.Enabled = true;
        _check.Text = "Yeniden kontrol et";
        Relayout();
        UpdateFooter();
        WorkingChanged?.Invoke(false);
    }

    // ───────────── Kurulum ─────────────

    private void StartInstall()
    {
        var selected = _groups.Where(g => g.Updates != null).SelectMany(g => g.Updates!).Where(u => u.Checked).ToList();
        if (selected.Count == 0 || _phase != Phase.Results) return;

        _phase = Phase.Installing;
        _check.Enabled = false;
        _install.Enabled = false;
        _summary = "Kuruyorum… Pencereyi kapatma. Windows bir kez yönetici izni isteyecek.";
        _header.Invalidate();
        WorkingChanged?.Invoke(true);

        var windows = selected.Where(u => u.Source != UpdateSource.Program).ToList();
        var programs = selected.Where(u => u.Source == UpdateSource.Program).ToList();

        Task.Run(() =>
        {
            int ok = 0, fail = 0;
            bool reboot = false, denied = false;

            if (windows.Count > 0)
            {
                foreach (var u in windows) u.Status = "İndiriliyor ve kuruluyor…";
                Post(() => _canvas.Invalidate());
                var r = UpdateChecker.InstallWindows(windows.Select(w => w.Id).ToList(), out denied);
                string status = denied ? "İzin verilmedi" : r is null ? "Kurulamadı" : r.Failed == 0 ? "Kuruldu" : "Bir kısmı kurulamadı";
                foreach (var u in windows) u.Status = status;
                if (r != null) { ok += r.Installed; fail += r.Failed; reboot = r.RebootRequired; }
                else fail += windows.Count;
                Post(() => _canvas.Invalidate());
            }

            foreach (var p in programs)
            {
                p.Status = "Kuruluyor…";
                Post(() => _canvas.Invalidate());
                bool success = UpdateChecker.UpgradeWinget(p.Id);
                p.Status = success ? "Kuruldu" : "Kurulamadı";
                if (success) ok++; else fail++;
                Post(() => _canvas.Invalidate());
            }

            Post(() =>
            {
                _phase = Phase.Done;
                _summary = $"{ok} güncelleme kuruldu" + (fail > 0 ? $", {fail} kurulamadı" : "") + "."
                         + (denied ? " Windows güncellemeleri için izin verilmedi." : "")
                         + (reboot ? " Bitirmek için bilgisayarı yeniden başlatman gerekiyor (kendim başlatmam)." : "");
                _check.Enabled = true;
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

    // ───────────── Yerleşim ve çizim ─────────────

    private void Relayout()
    {
        _slots.Clear();
        int y = S(6);
        foreach (var g in _groups)
        {
            _slots.Add(new Slot(g, null, null, y, S(50)));
            y += S(50);
            if (!g.Collapsed)
            {
                if (g.Info != null)
                    foreach (var i in g.Info) { _slots.Add(new Slot(g, i, null, y, S(58))); y += S(58); }
                if (g.Updates != null)
                    foreach (var u in g.Updates) { _slots.Add(new Slot(g, null, u, y, S(62))); y += S(62); }
            }
            y += S(6);
        }
        _canvas.AutoScrollMinSize = new Size(0, y + S(8));
        _hover = -1;
        _canvas.Invalidate();
        _header.Invalidate();
    }

    private void UpdateFooter()
    {
        var sel = _groups.Where(g => g.Updates != null).SelectMany(g => g.Updates!).Count(u => u.Checked);
        _install.Primary = true;
        _install.Enabled = _phase == Phase.Results && sel > 0;
        _footer.Invalidate();
    }

    private void PaintHeader(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Night);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_penguinSmall, S(20), (_header.Height - _penguinSmall.Height) / 2);
        int tx = S(20) + _penguinSmall.Width + S(14);
        int tw = _check.Left - tx - S(16);
        TextRenderer.DrawText(g, "Güncellemeler", Theme.Title, new Rectangle(tx, S(16), tw, S(28)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, _summary, Theme.Small, new Rectangle(tx, S(44), tw, S(40)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        using var pen = new Pen(Theme.Line);
        g.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
    }

    private void PaintFooter(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Night);
        using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, 0, 0, _footer.Width, 0);
        var updates = _groups.Where(x => x.Updates != null).SelectMany(x => x.Updates!).ToList();
        int sel = updates.Count(u => u.Checked);
        string main = _phase switch
        {
            Phase.Report or Phase.Checking => "Henüz kontrol edilmedi.",
            Phase.Installing => "Kuruluyor…",
            Phase.Done when updates.Count == 0 => "Güncel.",
            Phase.Done => "Bitti.",
            _ => sel == 0 ? "Hiçbir şey seçili değil." : $"Seçili: {sel} güncelleme",
        };
        int w = _install.Left - S(40);
        TextRenderer.DrawText(g, main, Theme.Strong, new Rectangle(S(20), S(12), w, S(22)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, _footerText, Theme.Small, new Rectangle(S(20), S(34), w, S(20)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private void PaintCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Night);
        int oy = _canvas.AutoScrollPosition.Y;
        for (int i = 0; i < _slots.Count; i++)
        {
            var s = _slots[i];
            var r = new Rectangle(0, s.Y + oy, _canvas.ClientSize.Width, s.H);
            if (!r.IntersectsWith(e.ClipRectangle)) continue;
            if (s.IsHeader) DrawHeader(g, s.Group, r, i == _hover);
            else if (s.Info != null) DrawInfo(g, s.Info, r);
            else DrawUpdate(g, s.Update!, r, i == _hover);
        }
    }

    private int BoxX => S(26);
    private Rectangle GroupCheckHit(Rectangle r) => new(r.X, r.Y, BoxX + S(32), r.Height);
    private Rectangle ChevronRect(Rectangle r) => new(r.Right - S(50), r.Y + (r.Height - S(30)) / 2, S(30), S(30));

    private void DrawHeader(Graphics g, Group grp, Rectangle r, bool hover)
    {
        using (var line = new Pen(Theme.Line)) g.DrawLine(line, S(10), r.Y, r.Right - S(10), r.Y);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int tx;
        if (grp.Updates != null)
        {
            int on = grp.Updates.Count(u => u.Checked);
            var state = on == 0 ? CheckState.Unchecked : on == grp.Updates.Count ? CheckState.Checked : CheckState.Indeterminate;
            var box = new Rectangle(BoxX, r.Y + (r.Height - S(18)) / 2, S(18), S(18));
            DrawCheck(g, box, state, hover && GroupCheckHit(r).Contains(_mouse) && _phase == Phase.Results);
            tx = box.Right + S(14);
        }
        else tx = BoxX;

        var cr = ChevronRect(r);
        bool chevHover = hover && !GroupCheckHit(r).Contains(_mouse);
        if (chevHover) { using var hb = new SolidBrush(Theme.IceHover); g.FillEllipse(hb, cr); }
        int cx = cr.X + cr.Width / 2, cy = cr.Y + cr.Height / 2;
        using (var pen = new Pen(chevHover ? Theme.Snow : Theme.Mist, S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLines(pen, grp.Collapsed
                ? new[] { new Point(cx - S(5), cy - S(2)), new Point(cx, cy + S(3)), new Point(cx + S(5), cy - S(2)) }
                : new[] { new Point(cx - S(5), cy + S(2)), new Point(cx, cy - S(3)), new Point(cx + S(5), cy + S(2)) });
        g.SmoothingMode = SmoothingMode.None;

        int tw = cr.Left - tx - S(12);
        TextRenderer.DrawText(g, $"{grp.Title} ({grp.Count})", Theme.Strong, new Rectangle(tx, r.Y + S(7), tw, S(22)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, grp.Note, Theme.Small, new Rectangle(tx, r.Y + S(28), tw, S(18)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private void DrawInfo(Graphics g, SysItem item, Rectangle b)
    {
        int tx = BoxX;
        int rightW = S(170);
        int tw = b.Width - tx - rightW - S(30);
        TextRenderer.DrawText(g, item.Title, Theme.Strong, new Rectangle(tx, b.Y + S(8), tw, S(22)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, item.Detail, Theme.Small, new Rectangle(tx, b.Y + S(30), tw, S(18)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

        if (item.DriverDate is DateTime d)
        {
            int rx = b.Right - S(30) - rightW;
            TextRenderer.DrawText(g, d.ToString("d MMM yyyy", Tr), Theme.Small, new Rectangle(rx, b.Y + S(8), rightW, S(20)), Theme.Mist,
                TextFormatFlags.Right | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            if (item.IsOld)
            {
                var tag = new Rectangle(b.Right - S(30) - S(86), b.Y + S(30), S(86), S(20));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = Theme.RoundRect(tag, S(10)))
                using (var pen = new Pen(Theme.Caution))
                    g.DrawPath(pen, path);
                g.SmoothingMode = SmoothingMode.None;
                TextRenderer.DrawText(g, "2+ yıllık", Theme.Small, tag, Theme.Caution,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
    }

    private void DrawUpdate(Graphics g, UpdateItem u, Rectangle b, bool hover)
    {
        var pill = new Rectangle(b.X + S(10), b.Y + S(2), b.Width - S(20), b.Height - S(4));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (hover || u.Checked)
        {
            using var path = Theme.RoundRect(pill, S(6));
            using var fill = new SolidBrush(hover && _phase == Phase.Results ? Theme.IceHover : Theme.Ice);
            g.FillPath(fill, path);
        }
        var box = new Rectangle(BoxX, b.Y + (b.Height - S(18)) / 2, S(18), S(18));
        DrawCheck(g, box, u.Checked ? CheckState.Checked : CheckState.Unchecked, false);
        g.SmoothingMode = SmoothingMode.None;

        int tx = box.Right + S(14);
        int rightW = S(160);
        int tw = pill.Right - S(16) - rightW - tx;
        TextRenderer.DrawText(g, u.Title, Theme.Strong, new Rectangle(tx, b.Y + S(10), tw, S(22)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        string sub = u.Source == UpdateSource.Program
            ? $"{u.Current} → {u.Available}"
            : (u.Size > 0 ? $"En fazla {Cleaner.Format(u.Size)}" : "") + (string.IsNullOrEmpty(u.Severity) ? "" : $", önem: {u.Severity}");
        TextRenderer.DrawText(g, sub.TrimStart(',', ' '), Theme.Small, new Rectangle(tx, b.Y + S(32), tw, S(18)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

        if (u.Status != null)
        {
            Color c = u.Status == "Kuruldu" ? Theme.Safe : u.Status.EndsWith("…") ? Theme.Beak : Theme.Danger;
            TextRenderer.DrawText(g, u.Status, Theme.Small, new Rectangle(pill.Right - S(16) - rightW, b.Y, rightW, b.Height), c,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    private void DrawCheck(Graphics g, Rectangle box, CheckState state, bool hover)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.RoundRect(box, S(4));
        if (state == CheckState.Unchecked)
        {
            using var pen = new Pen(hover ? Theme.Snow : Theme.Mist, S(1));
            g.DrawPath(pen, path);
            return;
        }
        using (var f = new SolidBrush(Theme.Beak)) g.FillPath(f, path);
        using var mark = new Pen(Theme.Night, S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (state == CheckState.Checked)
            g.DrawLines(mark, new[] { new Point(box.X + S(4), box.Y + S(9)), new Point(box.X + S(8), box.Y + S(13)), new Point(box.X + S(14), box.Y + S(5)) });
        else
            g.DrawLine(mark, box.X + S(5), box.Y + box.Height / 2, box.Right - S(5), box.Y + box.Height / 2);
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
        if (i >= 0 && i < _slots.Count && _slots[i].IsHeader) _canvas.Invalidate(SlotRect(i));
        if (i == _hover) return;
        if (_hover >= 0 && _hover < _slots.Count) _canvas.Invalidate(SlotRect(_hover));
        _hover = i;
        if (i >= 0 && i < _slots.Count) _canvas.Invalidate(SlotRect(i));
        bool clickable = i >= 0 && (_slots[i].IsHeader || (_slots[i].Update != null && _phase == Phase.Results));
        _canvas.Cursor = clickable ? Cursors.Hand : Cursors.Default;
    }

    private void OnClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        int i = SlotAt(e.Y);
        if (i < 0) return;
        var s = _slots[i];

        if (s.IsHeader)
        {
            if (s.Group.Updates != null && _phase == Phase.Results && GroupCheckHit(SlotRect(i)).Contains(e.Location))
            {
                s.Group.AllOn = !s.Group.AllOn;
                foreach (var u in s.Group.Updates) u.Checked = s.Group.AllOn;
            }
            else
            {
                s.Group.Collapsed = !s.Group.Collapsed;
                Relayout();
                return;
            }
        }
        else if (s.Update != null && _phase == Phase.Results)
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
        // Kurulum sürerken kapatma: yarım kalan kurulum sorun çıkarabilir.
        if (_phase == Phase.Installing && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            _summary = "Kurulum bitene kadar pencereyi kapatamazsın.";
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
        if (disposing) _penguinSmall.Dispose();
        base.Dispose(disposing);
    }
}
