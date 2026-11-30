using System.Diagnostics;
using System.Drawing.Drawing2D;
using Timer = System.Windows.Forms.Timer;

namespace Penguin.Features;

/// <summary>
/// Program kaldır. Yüklü programlar boyut ve (yaklaşık) son kullanımla listelenir;
/// "Uzun süredir açmadıkların" öne çıkar. Kaldırma, programın KENDİ kaldırıcısıyla yapılır
/// (Penguin zorla silmez). Bitince Temizlik açılır ve artıklar gösterilir.
/// Windows bileşenleri, sürücüler, güncellemeler ve başka programların ihtiyaç duyduğu
/// parçalar (Visual C++, .NET Runtime, WebView2) listede gösterilmez.
/// </summary>
internal sealed class UninstallForm : Form
{
    private sealed class AppRow
    {
        public required InstalledApp App { get; init; }
        public DateTime? LastUsed { get; init; }
        public long Size => App.EstimatedSizeKb * 1024L;
        public string? Status { get; set; }
        public bool HasUninstaller { get; init; }
        /// <summary>Kaldırıcı açıldı ama program yüklü kaldı → Penguin kaldırabilir.</summary>
        public bool ForceOffered { get; set; }
        public bool UseSelf => !HasUninstaller || ForceOffered;
    }

    private sealed record Slot(string? Header, string? Note, AppRow? Row, int Y, int H);

    private sealed class Canvas : Panel
    {
        public Canvas()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            AutoScroll = true;
        }
    }

    /// <summary>Kaldırılırsa başka programları bozabilecek ya da sistemin parçası olanlar.</summary>
    private static readonly string[] HiddenNameParts =
    {
        "Redistributable", "Runtime", "WebView2", "Driver", "Sürücü", "Update for", "Hotfix", "Security Update",
        "Microsoft Edge", "Windows App Certification", "Microsoft Update Health", "Microsoft GameInput",
        // Sürücü paketleri (kaldırılırsa donanım çalışmayabilir)
        "Chipset", "Management Engine", "Serial IO", "Rapid Storage", "USB Adapter", "Surround Sound", "Audio Driver",
        "Bluetooth Driver", "Wireless LAN", "Graphics Driver", "HD Audio", "PhysX",
        // Başka programların ihtiyaç duyduğu parçalar
        "CLR Types", "Compatibility Fix", "Visual Studio Installer", "Bootstrapper", "Visual C++",
    };

    private const int UnusedDays = 60;

    private readonly Panel _header = new();
    private readonly TextBox _search = new();
    private readonly Canvas _canvas = new();
    private readonly Panel _footer = new();
    private readonly PillButton _stopWaiting = new();
    private readonly Timer _poll = new() { Interval = 2000 };
    private readonly List<Slot> _slots = new();
    private readonly Bitmap _penguinSmall, _penguinBusy;
    private List<AppRow> _rows = new();
    private bool _loading = true;
    private string _summary = L.T("Yüklü programları okuyorum…", "Reading installed programs…");
    private int _hover = -1;
    private Point _mouse;
    private AppRow? _busy;           // kaldırıcısı açık olan program
    private DateTime _busySince;

    public event Action<bool>? WorkingChanged;

    // Kaldırma sürerken yeniden kurulmaz.
    public bool CanRecreate => _busy is null;
    /// <summary>Bir program kaldırıldı (artıklarını taramak için).</summary>
    public event Action<InstalledApp>? Uninstalled;

    public UninstallForm(Icon icon)
    {
        AutoScaleMode = AutoScaleMode.None;
        Theme.ApplyWindow(this);
        Text = L.T("Program kaldır", "Uninstall programs");
        Icon = icon;
        ClientSize = new Size(S(820), S(640));
        MinimumSize = new Size(S(600), S(420));
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        DoubleBuffered = true;

        int px = Math.Max(1, (int)Math.Round(DeviceDpi / 96.0));
        _penguinSmall = Sprites.RenderFrame(Anim.Idle, 0, px);
        _penguinBusy = Sprites.RenderFrame(Anim.Walk, 1, 2 * px);

        // Başlık + arama
        _header.Dock = DockStyle.Top;
        _header.Height = S(92);
        _header.Paint += PaintHeader;
        _search.BorderStyle = BorderStyle.None;
        _search.BackColor = Theme.Ice;
        _search.ForeColor = Theme.Snow;
        _search.Font = Theme.Body;
        _search.PlaceholderText = L.T("Program ara…", "Search programs…");
        _search.Width = S(220);
        _search.TextChanged += (_, _) => Relayout();
        _header.Controls.Add(_search);
        _header.Resize += (_, _) => _search.Location = new Point(_header.Width - _search.Width - S(32), (_header.Height - _search.Height) / 2);

        // Liste
        _canvas.Dock = DockStyle.Fill;
        _canvas.BackColor = Theme.Night;
        _canvas.Paint += PaintCanvas;
        _canvas.MouseMove += (_, e) =>
        {
            _mouse = e.Location;
            int i = SlotAt(e.Y);
            if (i != _hover) { int old = _hover; _hover = i; InvalidateSlot(old); }
            InvalidateSlot(i);
            _canvas.Cursor = i >= 0 && _slots[i].Row != null && _busy is null && RemoveButton(SlotRect(i)).Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        };
        _canvas.MouseLeave += (_, _) => { int old = _hover; _hover = -1; InvalidateSlot(old); };
        _canvas.MouseClick += OnCanvasClick;
        _canvas.Scroll += (_, _) => _canvas.Invalidate();
        _canvas.MouseWheel += (_, _) => _canvas.Invalidate();
        Theme.DarkScrollbars(_canvas);

        // Alt çubuk
        _footer.Dock = DockStyle.Bottom;
        _footer.Height = S(64);
        _footer.Paint += PaintFooter;
        _stopWaiting.Text = L.T("Beklemeyi bırak", "Stop waiting");
        _stopWaiting.Size = new Size(S(150), S(36));
        _stopWaiting.Visible = false;
        _stopWaiting.Click += (_, _) => StopWaiting(removed: false);
        _footer.Controls.Add(_stopWaiting);
        _footer.Resize += (_, _) => _stopWaiting.Location = new Point(_footer.Width - _stopWaiting.Width - S(20), (_footer.Height - _stopWaiting.Height) / 2);

        _poll.Tick += (_, _) => CheckUninstallDone();

        Controls.Add(_canvas);
        Controls.Add(_footer);
        Controls.Add(_header);
    }

    private int S(int v) => LogicalToDeviceUnits(v);

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        LoadApps();
    }

    // ───────────── Yükleme ─────────────

    private void LoadApps()
    {
        _loading = true;
        _canvas.Invalidate();
        WorkingChanged?.Invoke(true);
        Task.Run(() =>
        {
            // Not: son kullanımı okumadan ÖNCE hiçbir exe'ye dokunmuyoruz (ikon okumak "son erişim"i değiştirir).
            var usage = AppUsage.Read();
            bool lastAccess = AppUsage.LastAccessEnabled();
            var rows = InstalledApps.Read()
                .Where(a => !a.IsSystemComponent)
                // Kaldırıcısı olmayanlar da listelenir (Penguin kaldırabilir), ama en azından bir klasörü olmalı.
                .Where(a => !string.IsNullOrWhiteSpace(a.UninstallString) || Directory.Exists(a.InstallLocation ?? ""))
                .Where(a => !HiddenNameParts.Any(h => a.Name.Contains(h, StringComparison.OrdinalIgnoreCase)))
                .Where(a => !a.Name.Equals("Penguin", StringComparison.OrdinalIgnoreCase))
                .GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                .Select(a => new AppRow
                {
                    App = a,
                    HasUninstaller = ForceRemover.HasUninstaller(a),
                    LastUsed = AppUsage.LastUsed(
                        new[] { a.InstallLocation, InstalledApps.ExeFolder(a.DisplayIcon) }.Where(f => !string.IsNullOrEmpty(f)).Cast<string>(),
                        usage, lastAccess),
                })
                .ToList();
            Post(() =>
            {
                _rows = rows;
                _loading = false;
                int unused = rows.Count(r => IsUnused(r));
                _summary = L.T($"{rows.Count} program yüklü.", $"{rows.Count} programs installed.") + (unused > 0 ? L.T($" {unused} tanesi {UnusedDays / 30} aydan uzun süredir hiç çalışmamış.", $" {unused} haven't run for over {UnusedDays / 30} months.") : "")
                         + (usage.Count < 5 ? L.T(" İpucu: Windows Ayarlar > Gizlilik > Genel'de \"uygulama başlatmalarını izle\" açık olursa bu bilgi daha doğru olur.", " Tip: turning on \"track app launches\" in Windows Settings > Privacy > General makes this more accurate.") : "");
                _header.Invalidate();
                Relayout();
                WorkingChanged?.Invoke(false);
            });
        });
    }

    private static bool IsUnused(AppRow r) => r.LastUsed is DateTime d && (DateTime.Now - d).TotalDays > UnusedDays;

    private void Post(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(() => { if (!IsDisposed) a(); }); } catch (InvalidOperationException) { }
    }

    // ───────────── Yerleşim ─────────────

    private void Relayout()
    {
        _slots.Clear();
        string q = _search.Text.Trim();
        bool Match(AppRow r) => q.Length == 0
            || r.App.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || (r.App.Publisher?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false);

        var unused = _rows.Where(r => IsUnused(r) && Match(r)).OrderByDescending(r => r.Size).ToList();
        var others = _rows.Where(r => !IsUnused(r) && Match(r)).OrderBy(r => r.App.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        int y = S(8);
        void Group(string title, string note, List<AppRow> list)
        {
            if (list.Count == 0) return;
            _slots.Add(new Slot($"{title} ({list.Count})", note, null, y, S(64))); y += S(64);
            foreach (var r in list) { _slots.Add(new Slot(null, null, r, y, S(68))); y += S(68); }
            y += S(10);
        }
        Group(L.T("Uzun süredir çalışmamış olanlar", "Not run for a long time"), L.T("2 aydan uzun süredir hiç çalışmamış; denemek için kurup unuttukların olabilir.", "Haven't run for over 2 months; maybe things you installed to try and forgot."), unused);
        Group(L.T("Diğer programlar", "Other programs"), L.T("\"Son çalışma\" yaklaşıktır; arka planda kendi kendine çalışan programlar da sayılır.", "\"Last run\" is approximate; programs that run on their own in the background count too."), others);

        _canvas.AutoScrollMinSize = new Size(0, y + S(8));
        _hover = -1;
        _canvas.Invalidate();
    }

    // ───────────── Çizim ─────────────

    private void PaintHeader(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Night);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_penguinSmall, S(20), (_header.Height - _penguinSmall.Height) / 2);
        int tx = S(20) + _penguinSmall.Width + S(14);
        int tw = _search.Left - S(24) - tx;
        TextRenderer.DrawText(g, L.T("Program kaldır", "Uninstall programs"), Theme.Title, new Rectangle(tx, S(18), tw, S(28)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, _summary, Theme.Small, new Rectangle(tx, S(48), tw, S(38)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

        // Arama kutusunun çerçevesi
        var box = Rectangle.Inflate(_search.Bounds, S(10), S(8));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.RoundRect(box, S(8)))
        using (var fill = new SolidBrush(Theme.Ice))
        using (var pen = new Pen(_search.Focused ? Theme.Beak : Theme.Line))
        {
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }
        using var line = new Pen(Theme.Line);
        g.DrawLine(line, 0, _header.Height - 1, _header.Width, _header.Height - 1);
    }

    private void PaintFooter(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Night);
        using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, 0, 0, _footer.Width, 0);
        string main = _busy != null ? L.T($"\"{_busy.App.Name}\" kaldırıcısı açık…", $"The \"{_busy.App.Name}\" uninstaller is open…") : L.T("Kaldırmak istediğin programın yanındaki \"Kaldır\"a bas.", "Press \"Uninstall\" next to the program you want to remove.");
        string note = _busy != null
            ? L.T("Kaldırıcı penceresindeki adımları bitir. Bitince artıklarını Temizlik penceresinde göstereceğim.", "Finish the steps in the uninstaller window. Then I'll show what it left behind in Cleanup.")
            : L.T("Programın kendi kaldırıcısı açılır; bitince geride kalan dosyalarına bakarım.", "The program's own uninstaller opens; afterwards I look for files it left behind.");
        int w = (_stopWaiting.Visible ? _stopWaiting.Left : _footer.Width) - S(40);
        TextRenderer.DrawText(g, main, Theme.Strong, new Rectangle(S(20), S(12), w, S(22)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, note, Theme.Small, new Rectangle(S(20), S(34), w, S(20)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private void PaintCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Night);
        if (_loading)
        {
            int w = _canvas.ClientSize.Width;
            int y = Math.Max(S(20), (_canvas.ClientSize.Height - _penguinBusy.Height - S(60)) / 2);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(_penguinBusy, (w - _penguinBusy.Width) / 2, y);
            TextRenderer.DrawText(g, L.T("Yüklü programları okuyorum…", "Reading installed programs…"), Theme.Title, new Rectangle(0, y + _penguinBusy.Height + S(12), w, S(30)), Theme.Snow,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            return;
        }

        int oy = _canvas.AutoScrollPosition.Y;
        for (int i = 0; i < _slots.Count; i++)
        {
            var s = _slots[i];
            var r = new Rectangle(0, s.Y + oy, _canvas.ClientSize.Width, s.H);
            if (!r.IntersectsWith(e.ClipRectangle)) continue;
            if (s.Row is null) DrawHeader(g, s, r);
            else DrawRow(g, s.Row, r, i == _hover);
        }
    }

    private void DrawHeader(Graphics g, Slot s, Rectangle r)
    {
        TextRenderer.DrawText(g, s.Header, Theme.Title, new Rectangle(S(30), r.Y + S(10), r.Width - S(60), S(28)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, s.Note, Theme.Small, new Rectangle(S(30), r.Y + S(38), r.Width - S(60), S(20)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private Rectangle RemoveButton(Rectangle row) => new(row.Right - S(16) - S(16) - S(130), row.Y + (row.Height - S(34)) / 2, S(130), S(34));

    private void DrawRow(Graphics g, AppRow row, Rectangle b, bool hover)
    {
        var card = new Rectangle(b.X + S(16), b.Y + S(3), b.Width - S(32), b.Height - S(6));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.RoundRect(card, S(8)))
        using (var fill = new SolidBrush(hover ? Theme.IceHover : Theme.Ice))
            g.FillPath(fill, path);

        var iconBox = new Rectangle(card.X + S(14), b.Y + (b.Height - S(36)) / 2, S(36), S(36));
        Icons.DrawBadge(g, IconKind.Package, iconBox, IsUnused(row) ? Theme.Caution : Theme.Snow, Theme.Night, S);

        // Kaldır düğmesi
        var btn = RemoveButton(b);
        bool canAct = _busy is null;
        bool hot = canAct && hover && btn.Contains(_mouse);
        using (var path = Theme.RoundRect(btn, S(8)))
        {
            if (row.Status != null) { }
            else if (hot) { using var f = new SolidBrush(Theme.Danger); g.FillPath(f, path); }
            else { using var p = new Pen(canAct ? Theme.Danger : Theme.Line); g.DrawPath(p, path); }
        }
        g.SmoothingMode = SmoothingMode.None;
        if (row.Status != null)
            TextRenderer.DrawText(g, row.Status, Theme.Small, new Rectangle(btn.X - S(60), btn.Y, btn.Width + S(60), btn.Height), Theme.Beak,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        else
            TextRenderer.DrawText(g, row.UseSelf ? L.T("Penguin kaldırsın", "Let Penguin remove") : L.T("Kaldır", "Uninstall"), Theme.Strong, btn, hot ? Theme.Night : canAct ? Theme.Danger : Theme.Dim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        // Boyut + son kullanım
        int infoW = S(150);
        var info = new Rectangle(btn.Left - S(16) - infoW, b.Y, infoW, b.Height);
        TextRenderer.DrawText(g, row.Size > 0 ? Cleaner.Format(row.Size) : L.T("Boyut bilinmiyor", "Size unknown"), Theme.Strong,
            new Rectangle(info.X, b.Y + S(14), infoW, S(22)), row.Size > 0 ? Theme.Snow : Theme.Dim,
            TextFormatFlags.Right | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, LastUsedText(row.LastUsed), Theme.Small, new Rectangle(info.X - S(40), b.Y + S(36), infoW + S(40), S(18)),
            IsUnused(row) ? Theme.Caution : Theme.Mist, TextFormatFlags.Right | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        // Ad + yayıncı
        int tx = iconBox.Right + S(14);
        int tw = info.X - S(10) - tx;
        TextRenderer.DrawText(g, row.App.Name, Theme.Strong, new Rectangle(tx, b.Y + S(14), tw, S(22)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        string pub = string.Join(", ", new[] { row.App.Publisher, row.App.Version is { Length: > 0 } v ? L.T("sürüm ", "version ") + v : null }.Where(x => !string.IsNullOrEmpty(x)));
        TextRenderer.DrawText(g, pub, Theme.Small, new Rectangle(tx, b.Y + S(36), tw, S(18)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private static string LastUsedText(DateTime? d)
    {
        if (d is not DateTime t) return L.T("Son çalışma bilinmiyor", "Last run unknown");
        var days = (DateTime.Now.Date - t.Date).TotalDays;
        string when = days switch
        {
            < 1 => L.T("bugün", "today"),
            < 2 => L.T("dün", "yesterday"),
            < 7 => L.T($"{(int)days} gün önce", $"{(int)days} days ago"),
            < 30 => L.T($"{(int)(days / 7)} hafta önce", $"{(int)(days / 7)} weeks ago"),
            < 365 => L.T($"{(int)(days / 30)} ay önce", $"{(int)(days / 30)} months ago"),
            _ => L.T("1 yıldan uzun süre önce", "over a year ago"),
        };
        return L.T("Son çalışma: ", "Last run: ") + when;
    }

    // ───────────── Kaldırma ─────────────

    private void OnCanvasClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || _busy != null) return;
        int i = SlotAt(e.Y);
        if (i < 0 || _slots[i].Row is not { } row || !RemoveButton(SlotRect(i)).Contains(e.Location)) return;

        if (row.UseSelf) { ForceRemove(row); return; }

        string size = row.Size > 0 ? $" ({Cleaner.Format(row.Size)})" : "";
        using (var dlg = new ConfirmDialog(L.T($"{row.App.Name} kaldırılsın mı?", $"Uninstall {row.App.Name}?"),
                   L.T($"Programın kendi kaldırıcısı açılacak{size}. Adımları bitirince, geride kalan dosyalarını Temizlik penceresinde göstereceğim.", $"The program's own uninstaller will open{size}. When you finish its steps, I'll show what it left behind in Cleanup."),
                   L.T("Kaldırıcıyı aç", "Open uninstaller"), Icon))
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (!StartUninstaller(row.App, out string? error))
        {
            row.Status = L.T("Kaldırıcı açılamadı", "Couldn't open uninstaller");
            Cleaner.Log($"Kaldırma   {row.App.Name}: kaldırıcı açılamadı ({error})");
            _canvas.Invalidate();
            return;
        }

        Cleaner.Log($"Kaldırma   {row.App.Name}: kaldırıcı açıldı");
        _busy = row;
        _busySince = DateTime.Now;
        row.Status = L.T("Kaldırıcı açık…", "Uninstaller open…");
        _stopWaiting.Visible = true;
        _poll.Start(); // sadece kaldırıcı açıkken, 2 sn'de bir "kayıt silindi mi?" bakılır
        WorkingChanged?.Invoke(true);
        _canvas.Invalidate();
        _footer.Invalidate();
    }

    /// <summary>UninstallString'i güvenle ayırıp çalıştırır. MSI için /I → /X (kur değil, kaldır).</summary>
    private static bool StartUninstaller(InstalledApp app, out string? error)
    {
        error = null;
        string cmd = app.UninstallString!.Trim();
        string exe, args;
        if (cmd.StartsWith('"'))
        {
            int end = cmd.IndexOf('"', 1);
            exe = cmd[1..end];
            args = cmd[(end + 1)..].Trim();
        }
        else
        {
            int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (i < 0) { error = "beklenmeyen komut"; return false; }
            exe = cmd[..(i + 4)];
            args = cmd[(i + 4)..].Trim();
        }
        if (Path.GetFileName(exe).Equals("MsiExec.exe", StringComparison.OrdinalIgnoreCase))
            args = System.Text.RegularExpressions.Regex.Replace(args, @"(?i)/I(\{)", "/X$1");

        try
        {
            Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(exe), args) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    private void CheckUninstallDone()
    {
        if (_busy is null) { _poll.Stop(); return; }
        if (!_busy.App.StillInstalled()) StopWaiting(removed: true);
        else if (DateTime.Now - _busySince > TimeSpan.FromMinutes(20)) StopWaiting(removed: false);
    }

    private void StopWaiting(bool removed)
    {
        _poll.Stop();
        var row = _busy;
        _busy = null;
        _stopWaiting.Visible = false;
        WorkingChanged?.Invoke(false);
        if (row is null) return;

        if (removed)
        {
            Cleaner.Log($"Kaldırma   {row.App.Name}: kaldırıldı");
            _rows.Remove(row);
            _summary = L.T($"\"{row.App.Name}\" kaldırıldı. Geride kalan dosyalarına Temizlik penceresinde bakıyorum.", $"\"{row.App.Name}\" was removed. I'm looking for what it left behind in Cleanup.");
            Relayout();
            Uninstalled?.Invoke(row.App);
        }
        else
        {
            row.Status = null;
            row.ForceOffered = true; // kaldırıcı işe yaramadıysa Penguin kaldırabilir
            _summary = L.T($"\"{row.App.Name}\" hâlâ yüklü görünüyor. Kaldırıcı çalışmadıysa \"Penguin kaldırsın\"a basabilirsin.", $"\"{row.App.Name}\" still looks installed. If the uninstaller didn't work, you can press \"Let Penguin remove\".");
            _canvas.Invalidate();
        }
        _header.Invalidate();
        _footer.Invalidate();
    }

    /// <summary>Kaldırıcısı olmayan / çalışmayan program: Penguin'in kendisi kaldırır (planı gösterip onay alarak).</summary>
    private void ForceRemove(AppRow row)
    {
        Cursor = Cursors.WaitCursor;
        var plan = ForceRemover.Plan(row.App);
        Cursor = Cursors.Default;

        if (plan.Refusal != null)
        {
            using var info = new ConfirmDialog(L.T($"{row.App.Name} kaldırılamıyor", $"Can't remove {row.App.Name}"),
                L.T($"Penguin bunu güvenle kaldıramaz: {plan.Refusal}. Hiçbir şeye dokunmadım.", $"Penguin can't remove this safely: {plan.Refusal}. Nothing was touched."), L.T("Tamam", "OK"), Icon);
            info.ShowDialog(this);
            return;
        }

        var steps = new List<string>();
        if (plan.Folder != null) steps.Add(L.T($"• Program klasörünü Çöp Kutusu'na taşırım ({Cleaner.Format(plan.FolderSize)}):\n   {plan.Folder}", $"• Move the program folder to the Recycle Bin ({Cleaner.Format(plan.FolderSize)}):\n   {plan.Folder}"));
        if (plan.Shortcuts.Count > 0) steps.Add(L.T($"• Başlat menüsündeki {plan.Shortcuts.Count} kısayolunu kaldırırım.", $"• Remove its {plan.Shortcuts.Count} Start menu shortcuts."));
        steps.Add(L.T("• Windows'taki kaldırma kaydını silerim (önce yedeğini alırım).", "• Delete its uninstall entry in Windows (after backing it up)."));
        if (plan.NeedsAdmin) steps.Add(L.T("• Windows bir kez yönetici izni isteyecek.", "• Windows will ask for admin rights once."));
        string msg = (row.HasUninstaller ? L.T("Kaldırıcısı işe yaramadı. ", "Its uninstaller didn't work. ") : L.T("Bu programın kaldırıcısı yok. ", "This program has no uninstaller. "))
                   + L.T("Penguin şunları yapacak:\n\n", "Penguin will:\n\n") + string.Join("\n", steps)
                   + L.T("\n\nKlasör Çöp Kutusu'nda durur; yanlışlık olursa geri alabilirsin.", "\n\nThe folder stays in the Recycle Bin, so you can restore it if needed.");

        using (var dlg = new ConfirmDialog(L.T($"{row.App.Name} Penguin tarafından kaldırılsın mı?", $"Let Penguin remove {row.App.Name}?"), msg, L.T("Kaldır", "Uninstall"), Icon))
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

        _busy = row;
        row.Status = L.T("Penguin kaldırıyor…", "Penguin is removing…");
        WorkingChanged?.Invoke(true);
        _canvas.Invalidate();
        _footer.Invalidate();

        Task.Run(() =>
        {
            bool ok = ForceRemover.Remove(row.App, plan, out bool denied);
            bool gone = ok && !row.App.StillInstalled();
            Post(() =>
            {
                _busy = null;
                WorkingChanged?.Invoke(false);
                if (gone)
                {
                    _rows.Remove(row);
                    _summary = L.T($"\"{row.App.Name}\" kaldırıldı. Geride kalan dosyalarına Temizlik penceresinde bakıyorum.", $"\"{row.App.Name}\" was removed. I'm looking for what it left behind in Cleanup.");
                    Relayout();
                    Uninstalled?.Invoke(row.App);
                }
                else
                {
                    row.Status = null;
                    _summary = denied ? L.T("Yönetici izni verilmediği için hiçbir şey yapılmadı.", "Nothing was done because admin rights weren't given.")
                                      : L.T($"\"{row.App.Name}\" kaldırılamadı (dosyaları kullanımda olabilir). Ayrıntılar log.txt'de.", $"Couldn't remove \"{row.App.Name}\" (its files may be in use). Details are in log.txt.");
                    _canvas.Invalidate();
                }
                _header.Invalidate();
                _footer.Invalidate();
            });
        });
    }

    // ───────────── Yardımcılar ─────────────

    private int SlotAt(int mouseY)
    {
        int y = mouseY - _canvas.AutoScrollPosition.Y;
        for (int i = 0; i < _slots.Count; i++)
            if (y >= _slots[i].Y && y < _slots[i].Y + _slots[i].H) return i;
        return -1;
    }

    private Rectangle SlotRect(int i) => new(0, _slots[i].Y + _canvas.AutoScrollPosition.Y, _canvas.ClientSize.Width, _slots[i].H);

    private void InvalidateSlot(int i)
    {
        if (i >= 0 && i < _slots.Count) _canvas.Invalidate(SlotRect(i));
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        if (keyData == (Keys.Control | Keys.F)) { _search.Focus(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _poll.Stop();
        WorkingChanged?.Invoke(false);
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _poll.Dispose();
            _penguinSmall.Dispose();
            _penguinBusy.Dispose();
        }
        base.Dispose(disposing);
    }
}
