using System.Drawing.Drawing2D;

namespace Penguin.Features;

/// <summary>
/// Cihaz şarjları penceresi. Pil bilgisi sadece açılışta ve "Yenile"ye basınca okunur (arka planda takip yok).
/// Her satır: cihaz simgesi, ad, bağlantı, büyük yüzde ve renkli pil göstergesi (şarjda şimşek).
/// </summary>
internal sealed class DevicesForm : Form
{
    private enum Mode { Loading, Results, Empty }

    private readonly Panel _header = new();
    private readonly PillButton _refresh = new();
    private readonly Panel _body = new();
    private readonly Bitmap _penguinSmall, _penguinBusy, _penguinIdle;
    private List<DeviceBatteryInfo> _devices = new();
    private Mode _mode = Mode.Loading;
    private DateTime _readAt;
    private CancellationTokenSource? _cts;

    public event Action<bool>? WorkingChanged;

    private const int RowH = 100;

    private readonly bool _estimateOn;

    public DevicesForm(Rectangle penguinBounds, Icon icon, bool estimates)
    {
        _estimateOn = estimates;
        AutoScaleMode = AutoScaleMode.None;
        Theme.ApplyWindow(this);
        Text = L.T("Cihaz şarjları", "Device batteries");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        DoubleBuffered = true;

        int px = Math.Max(1, (int)Math.Round(DeviceDpi / 96.0));
        _penguinSmall = Sprites.RenderFrame(Anim.Idle, 0, px);
        _penguinBusy = Sprites.RenderFrame(Anim.Walk, 1, 2 * px);
        _penguinIdle = Sprites.RenderFrame(Anim.Idle, 3, 2 * px);

        _header.Dock = DockStyle.Top;
        _header.Height = S(84);
        _header.Paint += PaintHeader;
        _refresh.Text = L.T("Yenile", "Refresh");
        _refresh.Size = new Size(S(96), S(34));
        _refresh.Click += (_, _) => Read();
        _liveTimer.Tick += (_, _) => Read(silent: true);
        _header.Controls.Add(_refresh);
        _header.Resize += (_, _) => _refresh.Location = new Point(_header.Width - _refresh.Width - S(20), (_header.Height - _refresh.Height) / 2);

        _body.Dock = DockStyle.Fill;
        _body.BackColor = Theme.Night;
        _body.Paint += PaintBody;
        typeof(Panel).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(_body, true);

        Controls.Add(_body);
        Controls.Add(_header);
        ClientSize = new Size(S(600), S(84) + S(220));

        var wa = Screen.FromRectangle(penguinBounds).WorkingArea;
        Location = new Point(Math.Clamp(penguinBounds.Right - Width, wa.Left, wa.Right - Width),
                             Math.Clamp(penguinBounds.Top - Height - S(8), wa.Top, wa.Bottom - Height));
    }

    private int S(int v) => LogicalToDeviceUnits(v);

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Read();
    }

    // Pencere açık ve bir cihaz şarjdayken 20 sn.de bir sessizce yenile (tahmin için). Kapanınca durur.
    private readonly System.Windows.Forms.Timer _liveTimer = new() { Interval = 20_000 };
    private Dictionary<string, string?> _estimates = new();

    private void Read() => Read(silent: false);

    private void Read(bool silent)
    {
        _cts?.Cancel();
        _cts?.Dispose();
        var cts = new CancellationTokenSource();
        _cts = cts;
        if (!silent)
        {
            _mode = Mode.Loading;
            _refresh.Enabled = false;
            _body.Invalidate();
            _header.Invalidate();
            WorkingChanged?.Invoke(true);
        }

        Task.Run(() =>
        {
            var list = DeviceBattery.ReadAll(cts.Token);
            if (cts.IsCancellationRequested || IsDisposed) return;
            // Tahmin kapalıysa geçmiş tutulmaz, tahmin yapılmaz.
            var history = _estimateOn ? BatteryHistory.Record(list) : null;
            var estimates = list.ToDictionary(d => d.Name, d => history is null ? null : BatteryHistory.Estimate(d, history));
            try
            {
                BeginInvoke(() =>
                {
                    if (cts.IsCancellationRequested || IsDisposed) return;
                    _devices = list;
                    _estimates = estimates;
                    _readAt = DateTime.Now;
                    _mode = list.Count == 0 ? Mode.Empty : Mode.Results;
                    _refresh.Enabled = true;
                    bool anyCharging = _estimateOn && list.Any(d => d.Charging && d.Percent < 100);
                    if (anyCharging && !_liveTimer.Enabled) _liveTimer.Start();
                    if (!anyCharging) _liveTimer.Stop();
                    // Pencere yüksekliği cihaz sayısına göre
                    int rows = Math.Max(1, list.Count);
                    int bodyH = _mode == Mode.Results ? rows * S(RowH) + S(24) : S(220);
                    int oldBottom = Bottom;
                    ClientSize = new Size(ClientSize.Width, _header.Height + bodyH);
                    Top = Math.Max(Screen.FromControl(this).WorkingArea.Top, oldBottom - Height);
                    _body.Invalidate();
                    _header.Invalidate();
                    if (!silent) WorkingChanged?.Invoke(false);
                });
            }
            catch (InvalidOperationException) { }
        });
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
        int tw = _refresh.Left - tx - S(12);
        TextRenderer.DrawText(g, L.T("Cihaz şarjları", "Device batteries"), Theme.Title, new Rectangle(tx, S(16), tw, S(28)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        string sub = _mode == Mode.Loading ? L.T("Cihazlara soruyorum…", "Asking your devices…")
                   : L.T($"{_readAt:HH:mm} itibarıyla. Sadece bu pencereyi açınca okunur.", $"As of {_readAt:HH:mm}. Read only when this window is open.");
        TextRenderer.DrawText(g, sub, Theme.Small, new Rectangle(tx, S(46), tw, S(20)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

        using var pen = new Pen(Theme.Line);
        g.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
    }

    private void PaintBody(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Night);

        if (_mode != Mode.Results)
        {
            var (img, title, sub) = _mode == Mode.Loading
                ? (_penguinBusy, L.T("Cihazlara soruyorum…", "Asking your devices…"), L.T("Kablosuz alıcıdaki ve Bluetooth'taki cihazların pilini okuyorum.", "Reading the batteries of devices on wireless receivers and Bluetooth."))
                : (_penguinIdle, L.T("Pil bilgisi veren cihaz bulamadım.", "No device reported its battery."), L.T("Cihazların açık ve bağlı olduğundan emin olup Yenile'ye bas.", "Make sure your devices are on and connected, then press Refresh."));
            int w = _body.Width;
            int y = S(20);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(img, (w - img.Width) / 2, y);
            y += img.Height + S(12);
            TextRenderer.DrawText(g, title, Theme.Strong, new Rectangle(S(24), y, w - S(48), S(24)), Theme.Snow,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, sub, Theme.Small, new Rectangle(S(24), y + S(26), w - S(48), S(36)), Theme.Mist,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }

        int top = S(12);
        foreach (var d in _devices)
        {
            DrawDevice(g, d, new Rectangle(S(12), top, _body.Width - S(24), S(RowH) - S(8)));
            top += S(RowH);
        }
    }

    private void DrawDevice(Graphics g, DeviceBatteryInfo d, Rectangle r)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.RoundRect(r, S(8)))
        using (var fill = new SolidBrush(Theme.Ice))
            g.FillPath(fill, path);

        // Cihaz simgesi
        var iconBox = new Rectangle(r.X + S(16), r.Y + (r.Height - S(40)) / 2, S(40), S(40));
        using (var circle = new SolidBrush(Theme.Night)) g.FillEllipse(circle, iconBox);
        DrawKindIcon(g, d.Kind, iconBox, d.Percent is null ? Theme.Dim : Theme.Snow);

        // Pil göstergesi (sağda)
        Color level = d.Percent switch { null => Theme.Dim, >= 50 => Theme.Safe, >= 20 => Theme.Caution, _ => Theme.Danger };
        var bat = new Rectangle(r.Right - S(16) - S(54), r.Y + (r.Height - S(24)) / 2, S(50), S(24));
        DrawBattery(g, bat, d.Percent, d.Charging, level);
        g.SmoothingMode = SmoothingMode.None;

        // Yüzde (büyük)
        string pct = d.Percent is int p ? $"%{p}" : "—";
        int pctW = S(76);
        TextRenderer.DrawText(g, pct, Theme.Title, new Rectangle(bat.Left - S(12) - pctW, r.Y, pctW, r.Height),
            d.Percent is null ? Theme.Dim : Theme.Snow,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        // Ad + bağlantı
        int tx = iconBox.Right + S(14);
        int tw = bat.Left - S(12) - pctW - S(10) - tx;
        _estimates.TryGetValue(d.Name, out string? estimate);
        int top = estimate is null ? r.Y + S(18) : r.Y + S(12);
        TextRenderer.DrawText(g, d.Name, Theme.Strong, new Rectangle(tx, top, tw, S(22)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        string sub = d.Note ?? d.Connection;
        TextRenderer.DrawText(g, sub, Theme.Small, new Rectangle(tx, top + S(24), tw, S(20)), d.Charging ? Theme.Beak : Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        if (estimate != null)
            TextRenderer.DrawText(g, estimate, Theme.Small, new Rectangle(tx, top + S(44), tw + pctW, S(20)), Theme.Snow,
                TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private void DrawBattery(Graphics g, Rectangle b, int? percent, bool charging, Color level)
    {
        using var outline = new Pen(percent is null ? Theme.Dim : Theme.Mist, S(2));
        if (percent is null) outline.DashStyle = DashStyle.Dash;
        using (var body = Theme.RoundRect(b, S(5))) g.DrawPath(outline, body);
        using (var cap = new SolidBrush(percent is null ? Theme.Dim : Theme.Mist))
            g.FillRectangle(cap, b.Right + S(1), b.Y + b.Height / 2 - S(5), S(3), S(10));

        if (percent is int p)
        {
            var inner = Rectangle.Inflate(b, -S(4), -S(4));
            int w = Math.Max(S(3), inner.Width * Math.Clamp(p, 0, 100) / 100);
            using var path = Theme.RoundRect(new Rectangle(inner.X, inner.Y, w, inner.Height), S(2));
            using var fill = new SolidBrush(level);
            g.FillPath(fill, path);
        }

        if (charging)
        {
            int cx = b.X + b.Width / 2, cy = b.Y + b.Height / 2;
            var bolt = new[]
            {
                new Point(cx + S(2), cy - S(9)), new Point(cx - S(5), cy + S(1)), new Point(cx, cy + S(1)),
                new Point(cx - S(2), cy + S(9)), new Point(cx + S(5), cy - S(1)), new Point(cx, cy - S(1)),
            };
            using var bb = new SolidBrush(Theme.Snow);
            using var bp = new Pen(Theme.Night, S(1));
            g.FillPolygon(bb, bolt);
            g.DrawPolygon(bp, bolt);
        }
    }

    /// <summary>Basit çizgi simgeler: fare, klavye, kulaklık, diğer.</summary>
    private void DrawKindIcon(Graphics g, DeviceKind kind, Rectangle box, Color c)
    {
        using var pen = new Pen(c, S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        int cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;
        switch (kind)
        {
            case DeviceKind.Mouse:
            {
                var m = new Rectangle(cx - S(7), cy - S(11), S(14), S(22));
                using var path = Theme.RoundRect(m, S(7));
                g.DrawPath(pen, path);
                g.DrawLine(pen, cx, m.Y + S(3), cx, m.Y + S(8));
                break;
            }
            case DeviceKind.Keyboard:
            {
                var k = new Rectangle(cx - S(13), cy - S(8), S(26), S(16));
                using var path = Theme.RoundRect(k, S(3));
                g.DrawPath(pen, path);
                using var dot = new SolidBrush(c);
                for (int row = 0; row < 2; row++)
                    for (int col = 0; col < 4; col++)
                        g.FillRectangle(dot, k.X + S(4) + col * S(5), k.Y + S(3) + row * S(4), S(2), S(2));
                g.DrawLine(pen, k.X + S(7), k.Bottom - S(4), k.Right - S(7), k.Bottom - S(4));
                break;
            }
            case DeviceKind.Headset:
                g.DrawArc(pen, cx - S(11), cy - S(11), S(22), S(22), 180, 180);
                g.DrawRectangle(pen, cx - S(12), cy, S(5), S(9));
                g.DrawRectangle(pen, cx + S(7), cy, S(5), S(9));
                break;
            default:
                g.DrawEllipse(pen, cx - S(9), cy - S(9), S(18), S(18));
                break;
        }
    }

    // Pencere açıkken bir cihaz takılır / çıkarılırsa Windows haber verir (olay tabanlı, sürekli kontrol yok).
    // Arka arkaya gelen bildirimleri 1,5 sn bekleyip tek bir yenilemeye çeviririz.
    private readonly System.Windows.Forms.Timer _deviceChanged = new() { Interval = 1500 };
    private bool _deviceHooked;

    protected override void WndProc(ref Message m)
    {
        const int WM_DEVICECHANGE = 0x0219, DBT_DEVNODES_CHANGED = 0x0007;
        if (m.Msg == WM_DEVICECHANGE && (int)m.WParam == DBT_DEVNODES_CHANGED && _mode != Mode.Loading)
        {
            if (!_deviceHooked) { _deviceChanged.Tick += (_, _) => { _deviceChanged.Stop(); Read(silent: true); }; _deviceHooked = true; }
            _deviceChanged.Stop();
            _deviceChanged.Start();
        }
        base.WndProc(ref m);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        if (keyData == Keys.F5) { Read(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _liveTimer.Stop();
        _cts?.Cancel();
        WorkingChanged?.Invoke(false);
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cts?.Dispose();
            _liveTimer.Dispose();
            _deviceChanged.Dispose();
            _penguinSmall.Dispose();
            _penguinBusy.Dispose();
            _penguinIdle.Dispose();
        }
        base.Dispose(disposing);
    }
}
