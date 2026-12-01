using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;
using Timer = System.Windows.Forms.Timer;

namespace Penguin.Features;

/// <summary>
/// Dosya bul penceresi (koyu tema). Yazmayı bırakınca (300 ms) veya Enter'a basınca arar.
/// Liste sahibi-çizimli (owner-draw) bir ListBox: gerçek dosya ikonu, ad, okunur yol, göreli tarih, boyut.
/// Sadece açıkken kaynak kullanır; kapanınca tamamen bırakılır.
/// </summary>
internal sealed class SearchForm : Form
{
    private enum Mode { Start, Searching, Results, Empty }

    private readonly Panel _header = new();
    private readonly TextBox _box = new();
    private readonly ListBox _list = new();
    private readonly Panel _emptyView = new();
    private readonly Panel _footer = new();
    private readonly Timer _debounce = new() { Interval = 300 };
    private readonly ContextMenuStrip _itemMenu = new();
    private readonly List<SearchHit> _hits = new();

    // Penguen kareleri (sadece bu pencere açıkken bellekte)
    private readonly Bitmap _penguinSmall;
    private readonly Bitmap _penguinIdle;
    private readonly Bitmap _penguinBusy;
    private readonly Bitmap _penguinBlink;

    private readonly (string Path, string Name)[] _friendlyRoots;

    private CancellationTokenSource? _cts;
    private int _searchId;
    private Mode _mode = Mode.Start;
    private string _lastQuery = "";
    private string _statusText = "";
    private int _hover = -1;

    /// <summary>Arama başlayınca true, bitince false (penguen "çalışıyor" animasyonu için).</summary>
    public event Action<bool>? WorkingChanged;
    /// <summary>Arama bitti (sonuç sayısı) — penguen konuşsun diye.</summary>
    public event Action<int>? Finished;

    // Dil değişince pencere yeniden kurulurken arama metni korunur.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Query { get => _box.Text; set { _box.Text = value; _box.SelectionStart = value.Length; } }

    public SearchForm(Rectangle penguinBounds, Icon icon)
    {
        AutoScaleMode = AutoScaleMode.None; // tüm ölçüler S() ile DPI'a göre elle
        Theme.ApplyWindow(this);
        Text = L.T("Dosya bul", "Find files");
        Icon = icon;
        ClientSize = new Size(S(720), S(480));
        MinimumSize = new Size(S(460), S(300));
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        DoubleBuffered = true;

        int px = Math.Max(1, (int)Math.Round(DeviceDpi / 96.0));
        _penguinSmall = Sprites.RenderFrame(Anim.Idle, 0, px);      // 40 px, başlıkta
        _penguinIdle = Sprites.RenderFrame(Anim.Happy, 2, 2 * px);  // 80 px, açılışta kolları havada "merhaba"
        _penguinBusy = Sprites.RenderFrame(Anim.Walk, 1, 2 * px);
        _penguinBlink = Sprites.RenderFrame(Anim.Idle, 3, 2 * px);

        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _friendlyRoots = new[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), L.T("Masaüstü", "Desktop")),
            (Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), L.T("Belgeler", "Documents")),
            (Path.Combine(user, "Downloads"), L.T("İndirilenler", "Downloads")),
            (user, L.T("Kullanıcı klasörü", "User folder")),
        };

        BuildHeader();
        BuildList();
        BuildEmptyView();
        BuildFooter();
        BuildItemMenu();

        Controls.Add(_list);
        Controls.Add(_emptyView);
        Controls.Add(_footer);
        Controls.Add(_header);

        _debounce.Tick += (_, _) => { _debounce.Stop(); StartSearch(); };

        SetMode(Mode.Start);
        PlaceNear(penguinBounds);
    }

    private int S(int logical) => LogicalToDeviceUnits(logical);

    // ───────────── Arayüz parçaları ─────────────

    private void BuildHeader()
    {
        _header.Dock = DockStyle.Top;
        _header.Height = S(72);
        _header.BackColor = Theme.Night;

        _box.BorderStyle = BorderStyle.None;
        _box.BackColor = Theme.Night;
        _box.ForeColor = Theme.Snow;
        _box.Font = Theme.Input;
        _box.PlaceholderText = L.T("Ne arıyorsun?", "What are you looking for?");
        _box.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        _box.KeyDown += OnBoxKeyDown;
        _box.GotFocus += (_, _) => _header.Invalidate();
        _box.LostFocus += (_, _) => _header.Invalidate();
        _header.Controls.Add(_box);

        _header.Resize += (_, _) => LayoutHeader();
        _header.Paint += (_, e) =>
        {
            var g = e.Graphics;
            int left = S(20);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(_penguinSmall, left, (_header.Height - _penguinSmall.Height) / 2 - S(2));

            // Arama çizgisi: odaktayken gaga turuncusu, değilken sakin.
            int lineY = _box.Bottom + S(6);
            using var pen = new Pen(_box.Focused ? Theme.Beak : Theme.Line, S(2));
            g.DrawLine(pen, _box.Left, lineY, _header.Width - S(20), lineY);
        };
        LayoutHeader();
    }

    private void LayoutHeader()
    {
        int left = S(20) + _penguinSmall.Width + S(14);
        _box.Location = new Point(left, (_header.Height - _box.Height) / 2 - S(2));
        _box.Width = Math.Max(S(100), _header.Width - left - S(20));
        _header.Invalidate();
    }

    private void BuildList()
    {
        _list.Dock = DockStyle.Fill;
        _list.BorderStyle = BorderStyle.None;
        _list.BackColor = Theme.Night;
        _list.ForeColor = Theme.Snow;
        _list.DrawMode = DrawMode.OwnerDrawFixed;
        _list.ItemHeight = Math.Min(255, S(58));
        _list.IntegralHeight = false;
        _list.DrawItem += DrawRow;
        _list.DoubleClick += (_, _) => OpenSelected();
        _list.KeyDown += OnListKeyDown;
        _list.KeyPress += OnListKeyPress;
        _list.MouseMove += (_, e) => SetHover(_list.IndexFromPoint(e.Location));
        _list.MouseLeave += (_, _) => SetHover(-1);
        _list.MouseDown += (_, e) =>
        {
            // Sağ tık da satırı seçsin.
            if (e.Button == MouseButtons.Right)
            {
                int i = _list.IndexFromPoint(e.Location);
                if (i >= 0) _list.SelectedIndex = i;
            }
        };
        _list.ContextMenuStrip = _itemMenu;
        Theme.DarkScrollbars(_list);
    }

    private void BuildEmptyView()
    {
        _emptyView.Dock = DockStyle.Fill;
        _emptyView.BackColor = Theme.Night;
        _emptyView.Paint += (_, e) => PaintEmpty(e.Graphics);
        _emptyView.Resize += (_, _) => _emptyView.Invalidate();
        _emptyView.MouseDown += (_, _) => _box.Focus();
    }

    private void BuildFooter()
    {
        _footer.Dock = DockStyle.Bottom;
        _footer.Height = S(36);
        _footer.BackColor = Theme.Night;
        _footer.Paint += (_, e) =>
        {
            var g = e.Graphics;
            using (var pen = new Pen(Theme.Line))
                g.DrawLine(pen, 0, 0, _footer.Width, 0);

            var r = new Rectangle(S(20), 0, _footer.Width - S(40), _footer.Height);
            const TextFormatFlags vc = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, _statusText, Theme.Small, r, Theme.Mist, vc | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

            // Kısayol ipuçları (sadece yer varsa)
            if (_footer.Width > S(560))
                DrawHints(g, r);
        };
    }

    private void DrawHints(Graphics g, Rectangle r)
    {
        var hints = new (string Key, string Text)[] { ("Enter", L.T("aç", "open")), ("Ctrl+Enter", L.T("klasörde göster", "show in folder")), ("Esc", L.T("kapat", "close")) };
        const TextFormatFlags f = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        int x = r.Right;
        for (int i = hints.Length - 1; i >= 0; i--)
        {
            var (key, text) = hints[i];
            int tw = TextRenderer.MeasureText(g, text, Theme.Small, Size.Empty, f).Width;
            x -= tw;
            TextRenderer.DrawText(g, text, Theme.Small, new Rectangle(x, r.Y, tw, r.Height), Theme.Mist, f);
            x -= S(5);
            int kw = TextRenderer.MeasureText(g, key, Theme.Small, Size.Empty, f).Width;
            x -= kw;
            TextRenderer.DrawText(g, key, Theme.Small, new Rectangle(x, r.Y, kw, r.Height), Theme.Snow, f);
            x -= S(18);
        }
    }

    private void BuildItemMenu()
    {
        _itemMenu.ShowImageMargin = false;
        _itemMenu.Items.Add(L.T("Aç", "Open"), null, (_, _) => OpenSelected());
        _itemMenu.Items.Add(L.T("Klasörde göster", "Show in folder"), null, (_, _) => ShowInFolder());
        _itemMenu.Items.Add(L.T("Yolu kopyala", "Copy path"), null, (_, _) => CopyPath());
        _itemMenu.Opening += (_, e) => e.Cancel = Selected is null;
        Theme.ApplyMenu(_itemMenu);
    }

    private void PlaceNear(Rectangle penguin)
    {
        var wa = Screen.FromRectangle(penguin).WorkingArea;
        int x = penguin.Right - Width;
        int y = penguin.Top - Height - S(8);
        x = Math.Clamp(x, wa.Left, Math.Max(wa.Left, wa.Right - Width));
        y = Math.Clamp(y, wa.Top, Math.Max(wa.Top, wa.Bottom - Height));
        Location = new Point(x, y);
    }

    // ───────────── Çizim ─────────────

    private void DrawRow(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _hits.Count)
            return;

        var g = e.Graphics;
        var hit = _hits[e.Index];
        var b = e.Bounds;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        bool hover = e.Index == _hover;

        using (var bg = new SolidBrush(Theme.Night))
            g.FillRectangle(bg, b);

        var pill = new Rectangle(b.X + S(8), b.Y + S(2), b.Width - S(16), b.Height - S(4));
        if (selected || hover)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Theme.RoundRect(pill, S(6));
            using var fill = new SolidBrush(selected ? Theme.Selected : Theme.IceHover);
            g.FillPath(fill, path);
            if (selected)
            {
                using var accent = new SolidBrush(Theme.Beak);
                using var bar = Theme.RoundRect(new Rectangle(pill.X + S(4), pill.Y + S(12), S(3), pill.Height - S(24)), 1);
                g.FillPath(accent, bar);
            }
            g.SmoothingMode = SmoothingMode.None;
        }

        int iconX = pill.X + S(16);
        ShellIcons.Draw(g, hit.Path, hit.IsFolder, iconX, b.Y + (b.Height - ShellIcons.Size) / 2);

        int textX = iconX + ShellIcons.Size + S(14);
        int rightW = S(110);
        int textW = pill.Right - S(16) - rightW - textX;
        int mid = b.Y + b.Height / 2;

        const TextFormatFlags line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.Left;
        TextRenderer.DrawText(g, hit.Name, Theme.Strong,
            new Rectangle(textX, mid - S(21), textW, S(22)), Theme.Snow, line | TextFormatFlags.EndEllipsis | TextFormatFlags.Bottom);
        TextRenderer.DrawText(g, FriendlyFolder(hit.Path), Theme.Small,
            new Rectangle(textX, mid + S(1), textW, S(20)), Theme.Mist, line | TextFormatFlags.PathEllipsis | TextFormatFlags.Top);

        var rightRect = new Rectangle(pill.Right - S(16) - rightW, 0, rightW, 0);
        const TextFormatFlags right = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.Right;
        TextRenderer.DrawText(g, RelativeDate(hit.Modified), Theme.Small,
            new Rectangle(rightRect.X, mid - S(21), rightW, S(22)), Theme.Snow, right | TextFormatFlags.Bottom);
        TextRenderer.DrawText(g, hit.IsFolder ? L.T("Klasör", "Folder") : FormatSize(hit.Size), Theme.Small,
            new Rectangle(rightRect.X, mid + S(1), rightW, S(20)), Theme.Mist, right | TextFormatFlags.Top);
    }

    private void PaintEmpty(Graphics g)
    {
        var (img, title, sub) = _mode switch
        {
            Mode.Searching => (_penguinBusy, L.T("Arıyorum…", "Searching…"), L.T("Windows dizinine ve Masaüstü, Belgeler, İndirilenler klasörlerine bakıyorum.", "Looking in the Windows index and in your Desktop, Documents and Downloads folders.")),
            Mode.Empty => (_penguinBlink, L.T($"“{_lastQuery}” adında bir şey bulamadım.", $"Nothing named “{_lastQuery}” found."), L.T("Daha kısa ya da farklı bir kelime dene. Birden çok kelime yazdıysan hepsi adda geçmeli.", "Try a shorter or different word. If you typed several words, all of them must be in the name.")),
            _ => (_penguinIdle, L.T("Dosya ya da klasör adının bir kısmını yaz.", "Type part of a file or folder name."), L.T("Yazmayı bıraktığında ararım. Birden çok kelime yazabilirsin: cv pdf", "I search when you stop typing. You can type several words: cv pdf")),
        };

        int w = _emptyView.Width, h = _emptyView.Height;
        int blockH = img.Height + S(16) + S(28) + S(44);
        int y = Math.Max(S(12), (h - blockH) / 2 - S(10));

        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(img, (w - img.Width) / 2, y);
        y += img.Height + S(16);

        int textW = Math.Min(w - S(48), S(460));
        int textX = (w - textW) / 2;
        const TextFormatFlags c = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;
        TextRenderer.DrawText(g, title, Theme.Title, new Rectangle(textX, y, textW, S(28)), Theme.Snow, c | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        y += S(30);
        TextRenderer.DrawText(g, sub, Theme.Body, new Rectangle(textX, y, textW, S(48)), Theme.Mist, c);
    }

    private void SetHover(int index)
    {
        if (index == _hover) return;
        int old = _hover;
        _hover = index;
        if (old >= 0 && old < _list.Items.Count) _list.Invalidate(_list.GetItemRectangle(old));
        if (index >= 0 && index < _list.Items.Count) _list.Invalidate(_list.GetItemRectangle(index));
    }

    private void SetMode(Mode mode)
    {
        _mode = mode;
        bool showList = mode == Mode.Results || (mode == Mode.Searching && _hits.Count > 0);
        _list.Visible = showList;
        _emptyView.Visible = !showList;
        _emptyView.Invalidate();
    }

    private void SetStatus(string text)
    {
        _statusText = text;
        _footer.Invalidate();
    }

    /// <summary>"C:\Users\x\Desktop\Ömer\CV\a.pdf" → "Masaüstü › Ömer › CV"</summary>
    private string FriendlyFolder(string path)
    {
        string dir = Path.GetDirectoryName(path) ?? path;
        foreach (var (root, name) in _friendlyRoots)
        {
            if (string.IsNullOrEmpty(root)) continue;
            if (dir.Equals(root, StringComparison.OrdinalIgnoreCase))
                return name;
            if (dir.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
                return name + " › " + dir[(root.Length + 1)..].Replace("\\", " › ");
        }
        return dir.Replace("\\", " › ");
    }

    private static string RelativeDate(DateTime d)
    {
        if (d == DateTime.MinValue) return "";
        var today = DateTime.Today;
        if (d.Date == today) return L.T("Bugün ", "Today ") + d.ToString("HH:mm", L.Culture);
        if (d.Date == today.AddDays(-1)) return L.T("Dün ", "Yesterday ") + d.ToString("HH:mm", L.Culture);
        if (d.Year == today.Year) return d.ToString("d MMM", L.Culture);
        return d.ToString("d MMM yyyy", L.Culture);
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.#} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.##} GB",
    };

    // ───────────── Klavye ─────────────

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _box.Focus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void OnBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.Handled = e.SuppressKeyPress = true;
            // Aynı arama zaten bittiyse Enter ilk/seçili sonucu açar; değilse hemen arar.
            if (_box.Text.Trim() == _lastQuery && _mode == Mode.Results && _hits.Count > 0)
            {
                if (_list.SelectedIndex < 0) _list.SelectedIndex = 0;
                if (e.Control) ShowInFolder(); else OpenSelected();
            }
            else
            {
                _debounce.Stop();
                StartSearch();
            }
        }
        else if (e.KeyCode == Keys.Down && _list.Visible && _list.Items.Count > 0)
        {
            e.Handled = e.SuppressKeyPress = true;
            _list.Focus();
            if (_list.SelectedIndex < 0) _list.SelectedIndex = 0;
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.Handled = e.SuppressKeyPress = true;
            if (e.Control) ShowInFolder(); else OpenSelected();
        }
        else if (e.KeyCode == Keys.C && e.Control)
        {
            e.Handled = true;
            CopyPath();
        }
        else if (e.KeyCode == Keys.Up && _list.SelectedIndex <= 0)
        {
            e.Handled = true;
            _box.Focus();
            _box.SelectionStart = _box.TextLength;
        }
    }

    // Listedeyken yazmaya başlarsan arama kutusuna geri döner.
    private void OnListKeyPress(object? sender, KeyPressEventArgs e)
    {
        if (char.IsControl(e.KeyChar)) return;
        e.Handled = true;
        _box.Focus();
        _box.AppendText(e.KeyChar.ToString());
    }

    // ───────────── Arama ─────────────

    private void StartSearch()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;

        string query = _box.Text.Trim();
        _lastQuery = query;
        _hits.Clear();
        _list.Items.Clear();
        _hover = -1;

        var terms = FileSearch.SplitTerms(query);
        if (terms.Length == 0)
        {
            _searchId++;
            SetMode(Mode.Start);
            SetStatus("");
            WorkingChanged?.Invoke(false);
            return;
        }

        var cts = new CancellationTokenSource();
        _cts = cts;
        int id = ++_searchId;
        var ct = cts.Token;
        var sw = Stopwatch.StartNew();

        SetMode(Mode.Searching);
        SetStatus(L.T("Aranıyor…", "Searching…"));
        WorkingChanged?.Invoke(true);

        Task.Run(() =>
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1) Windows dizini
            var indexHits = FileSearch.SearchIndex(query, ct);
            bool indexOk = indexHits != null;
            if (indexHits != null)
            {
                indexHits = indexHits.Where(h => seen.Add(h.Path)).ToList();
                if (indexHits.Count > 0)
                    Post(id, () => AddHits(indexHits));
            }

            // 2) Kullanıcı klasörlerinde tamamlayıcı tarama
            int count = indexHits?.Count ?? 0;
            var batch = new List<SearchHit>();
            foreach (var hit in FileSearch.ScanUserFolders(terms, ct))
            {
                if (count >= FileSearch.MaxResults) break;
                if (!seen.Add(hit.Path)) continue;
                batch.Add(hit);
                count++;
                if (batch.Count >= 50)
                {
                    var b = batch;
                    batch = new List<SearchHit>();
                    Post(id, () => AddHits(b));
                }
            }
            if (batch.Count > 0)
                Post(id, () => AddHits(batch));

            Post(id, () => Finish(indexOk, sw.ElapsedMilliseconds));
        }, ct);
    }

    /// <summary>Arka plan thread'inden UI'a güvenli gönderim; eski aramaların sonuçları yok sayılır.</summary>
    private void Post(int id, Action action)
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        try
        {
            BeginInvoke(() =>
            {
                if (id == _searchId && !IsDisposed)
                    action();
            });
        }
        catch (InvalidOperationException) { /* pencere kapanıyor */ }
    }

    private void AddHits(List<SearchHit> hits)
    {
        _hits.AddRange(hits);
        _list.BeginUpdate();
        foreach (var h in hits)
            _list.Items.Add(h);
        _list.EndUpdate();
        SetMode(Mode.Searching);
        SetStatus(L.T($"Aranıyor… {_hits.Count} sonuç", $"Searching… {_hits.Count} results"));
    }

    private void Finish(bool indexOk, long ms)
    {
        // En yeni değiştirilen en üstte.
        var selectedPath = Selected?.Path;
        _hits.Sort((a, b) => b.Modified.CompareTo(a.Modified));
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var h in _hits)
            _list.Items.Add(h);
        if (selectedPath != null)
            _list.SelectedIndex = _hits.FindIndex(h => h.Path == selectedPath);
        _list.EndUpdate();

        SetMode(_hits.Count == 0 ? Mode.Empty : Mode.Results);

        string more = _hits.Count >= FileSearch.MaxResults ? $" (ilk {FileSearch.MaxResults})" : "";
        string where = indexOk ? "" : L.T("  Windows arama dizini kapalı, sadece kullanıcı klasörlerine baktım.", "  The Windows search index is off; I only looked in your user folders.");
        SetStatus(_hits.Count == 0
            ? L.T($"Sonuç yok, {ms} ms içinde.{where}", $"No results, in {ms} ms.{where}")
            : L.T($"{_hits.Count} sonuç{more}, {ms} ms içinde.{where}", $"{_hits.Count} results{more}, in {ms} ms.{where}"));

        WorkingChanged?.Invoke(false);
        Finished?.Invoke(_hits.Count);
    }

    // ───────────── Sonuç işlemleri ─────────────

    private SearchHit? Selected => _list.SelectedIndex >= 0 && _list.SelectedIndex < _hits.Count ? _hits[_list.SelectedIndex] : null;

    private void OpenSelected()
    {
        if (Selected is not { } hit)
            return;
        try
        {
            // Gezgin üzerinden aç: açılan program (Chrome, PDF okuyucu…) Penguin'in alt süreci olmaz,
            // Görev Yöneticisi'nde Penguin'in altında gruplanmaz.
            Process.Start(SafeFile.WindowsDir("explorer.exe"), $"\"{hit.Path}\"")?.Dispose();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L.T($"Açılamadı:\n{hit.Path}\n\n{ex.Message}", $"Couldn't open:\n{hit.Path}\n\n{ex.Message}"), "Penguin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ShowInFolder()
    {
        if (Selected is not { } hit)
            return;
        try { Process.Start(SafeFile.WindowsDir("explorer.exe"), $"/select,\"{hit.Path}\"")?.Dispose(); }
        catch { /* Gezgin açılamadı: sessizce geç */ }
    }

    private void CopyPath()
    {
        if (Selected is not { } hit)
            return;
        Clipboard.SetText(hit.Path);
        SetStatus(L.T("Yol kopyalandı.", "Path copied."));
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _searchId++; // gelmekte olan sonuçları yok say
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
            _debounce.Dispose();
            _itemMenu.Dispose();
            _penguinSmall.Dispose();
            _penguinIdle.Dispose();
            _penguinBusy.Dispose();
            _penguinBlink.Dispose();
        }
        base.Dispose(disposing);
    }
}
