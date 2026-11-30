using System.Diagnostics;
using Timer = System.Windows.Forms.Timer;

namespace Pati.Features;

/// <summary>
/// Küçük arama penceresi. Yazmayı bırakınca (300 ms) veya Enter'a basınca arar.
/// Çift tık / Enter → dosyayı aç; sağ tık → Aç, Klasörde göster, Yolu kopyala.
/// Sadece açıkken kaynak kullanır; kapanınca tamamen bırakılır.
/// </summary>
internal sealed class SearchForm : Form
{
    private readonly TextBox _box = new();
    private readonly ListView _list = new();
    private readonly Label _status = new();
    private readonly Timer _debounce = new() { Interval = 300 };
    private readonly ContextMenuStrip _itemMenu = new();
    private readonly List<SearchHit> _hits = new();

    private CancellationTokenSource? _cts;
    private int _searchId;

    /// <summary>Arama başlayınca true, bitince false (penguen "çalışıyor" animasyonu için).</summary>
    public event Action<bool>? WorkingChanged;

    public SearchForm(Rectangle penguinBounds, Icon icon)
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Text = "Pati — Dosya bul";
        Icon = icon;
        Font = new Font("Segoe UI", 9.5F);
        ClientSize = new Size(760, 440);
        MinimumSize = new Size(420, 260);
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;

        _box.Dock = DockStyle.Top;
        _box.PlaceholderText = "Dosya veya klasör adı yaz…  (birden çok kelime olabilir)";
        _box.Font = new Font("Segoe UI", 12F);
        _box.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        _box.KeyDown += OnBoxKeyDown;

        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.MultiSelect = false;
        _list.HideSelection = false;
        _list.Columns.Add("Ad", 230);
        _list.Columns.Add("Klasör", 300);
        _list.Columns.Add("Boyut", 80, HorizontalAlignment.Right);
        _list.Columns.Add("Değiştirilme", 120);
        _list.DoubleClick += (_, _) => OpenSelected();
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { OpenSelected(); e.Handled = true; } };
        _list.ContextMenuStrip = _itemMenu;

        _itemMenu.ShowImageMargin = false;
        _itemMenu.Items.Add("Aç", null, (_, _) => OpenSelected());
        _itemMenu.Items.Add("Klasörde göster", null, (_, _) => ShowInFolder());
        _itemMenu.Items.Add("Yolu kopyala", null, (_, _) => CopyPath());
        _itemMenu.Opening += (_, e) => e.Cancel = Selected is null;

        _status.Dock = DockStyle.Bottom;
        _status.Height = 24;
        _status.Padding = new Padding(6, 0, 0, 0);
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.Text = "Aramak için yazmaya başla.";

        Controls.Add(_list);
        Controls.Add(_box);
        Controls.Add(_status);

        _debounce.Tick += (_, _) => { _debounce.Stop(); StartSearch(); };

        PlaceNear(penguinBounds);
    }

    /// <summary>Pencereyi penguenin üstüne/yanına, ekrandan taşmayacak şekilde yerleştir.</summary>
    private void PlaceNear(Rectangle penguin)
    {
        var wa = Screen.FromRectangle(penguin).WorkingArea;
        int x = penguin.Right - Width;
        int y = penguin.Top - Height - 8;
        x = Math.Clamp(x, wa.Left, Math.Max(wa.Left, wa.Right - Width));
        y = Math.Clamp(y, wa.Top, Math.Max(wa.Top, wa.Bottom - Height));
        Location = new Point(x, y);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _box.Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
            Close();
    }

    private void OnBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            _debounce.Stop();
            StartSearch();
            e.Handled = e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Down && _list.Items.Count > 0)
        {
            _list.Focus();
            _list.Items[0].Selected = true;
            _list.Items[0].Focused = true;
            e.Handled = true;
        }
    }

    // ───────────── Arama ─────────────

    private void StartSearch()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;

        string query = _box.Text.Trim();
        _hits.Clear();
        _list.Items.Clear();

        var terms = FileSearch.SplitTerms(query);
        if (terms.Length == 0)
        {
            _status.Text = "Aramak için yazmaya başla.";
            WorkingChanged?.Invoke(false);
            return;
        }

        var cts = new CancellationTokenSource();
        _cts = cts;
        int id = ++_searchId;
        var ct = cts.Token;
        var sw = Stopwatch.StartNew();

        _status.Text = "Aranıyor…";
        WorkingChanged?.Invoke(true);

        Task.Run(() =>
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1) Dizin
            var indexHits = FileSearch.SearchIndex(query, ct);
            bool indexOk = indexHits != null;
            if (indexHits != null)
            {
                indexHits = indexHits.Where(h => seen.Add(h.Path)).ToList();
                Post(id, () => AddHits(indexHits));
            }

            // 2) Kullanıcı klasörlerinde tamamlayıcı tarama
            int count = indexHits?.Count ?? 0;
            var batch = new List<SearchHit>();
            foreach (var hit in FileSearch.ScanUserFolders(terms, ct))
            {
                if (count >= FileSearch.MaxResults)
                    break;
                if (!seen.Add(hit.Path))
                    continue;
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
            _list.Items.Add(ToItem(h));
        _list.EndUpdate();
        _status.Text = $"Aranıyor… {_hits.Count} sonuç";
    }

    private void Finish(bool indexOk, long ms)
    {
        // En yeni değiştirilen en üstte.
        var selectedPath = Selected?.Path;
        _hits.Sort((a, b) => b.Modified.CompareTo(a.Modified));
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var h in _hits)
        {
            var item = ToItem(h);
            _list.Items.Add(item);
            if (h.Path == selectedPath) item.Selected = true;
        }
        _list.EndUpdate();

        string source = indexOk ? "Windows dizini + Masaüstü/Belgeler/İndirilenler" : "Masaüstü/Belgeler/İndirilenler (Windows dizini kapalı)";
        string more = _hits.Count >= FileSearch.MaxResults ? " (ilk " + FileSearch.MaxResults + ")" : "";
        _status.Text = _hits.Count == 0
            ? $"Bulunamadı.  —  {source}, {ms} ms"
            : $"{_hits.Count} sonuç{more}  —  {source}, {ms} ms";

        WorkingChanged?.Invoke(false);
    }

    private static ListViewItem ToItem(SearchHit h)
    {
        var item = new ListViewItem(h.Name) { Tag = h };
        item.SubItems.Add(Path.GetDirectoryName(h.Path) ?? "");
        item.SubItems.Add(h.IsFolder ? "Klasör" : FormatSize(h.Size));
        item.SubItems.Add(h.Modified == DateTime.MinValue ? "" : h.Modified.ToString("dd.MM.yyyy HH:mm"));
        return item;
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.#} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.##} GB",
    };

    // ───────────── Sonuç işlemleri ─────────────

    private SearchHit? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as SearchHit : null;

    private void OpenSelected()
    {
        if (Selected is not { } hit)
            return;
        try
        {
            // Gezgin üzerinden aç: açılan program (Chrome, PDF okuyucu…) Pati'nin alt süreci olmaz,
            // Görev Yöneticisi'nde Pati'nin altında gruplanmaz.
            Process.Start("explorer.exe", $"\"{hit.Path}\"")?.Dispose();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Açılamadı:\n{hit.Path}\n\n{ex.Message}", "Pati", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ShowInFolder()
    {
        if (Selected is not { } hit)
            return;
        try
        {
            Process.Start("explorer.exe", $"/select,\"{hit.Path}\"")?.Dispose();
        }
        catch { /* explorer açılamadı: sessizce geç */ }
    }

    private void CopyPath()
    {
        if (Selected is { } hit)
            Clipboard.SetText(hit.Path);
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
        }
        base.Dispose(disposing);
    }
}
