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

    public PenguinWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Text = "Pati";
    }

    public Sprites Sprites => _sprites!;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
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
        _brain.Start();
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
            _brain.OnDragEnd();
        else
            _brain.OnClick();
    }

    // GEÇİCİ (Aşama 3'te menü + tepsi ikonu gelene kadar): sağ tık → kapat.
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right)
            Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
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
