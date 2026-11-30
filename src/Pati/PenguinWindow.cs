namespace Pati;

/// <summary>
/// Kenarlıksız, her zaman üstte, görev çubuğunda ve Alt+Tab'da görünmeyen
/// katmanlı (per-pixel alpha) pencere. Penguen burada çizilir.
/// </summary>
internal sealed class PenguinWindow : Form
{
    private readonly Sprites _sprites = new();
    private int _scale;

    public PenguinWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Text = "Pati";
    }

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
        _scale = Math.Max(1, (int)Math.Round(2.0 * DeviceDpi / 96.0));
        int size = Sprites.FrameSize * _scale;

        var wa = Screen.PrimaryScreen!.WorkingArea;
        var pos = new Point(wa.Right - size - 120, wa.Bottom - size);

        // WinForms'un kendi Location/Size değerini de ayarla; yoksa Show() pencereyi (0,0)'a taşır.
        Bounds = new Rectangle(pos, new Size(size, size));

        // Aşama 1: sabit tek kare (idle, kare 0).
        using var frame = _sprites.GetFrame(row: 0, col: 0, _scale);
        SetBitmap(frame, pos);
    }

    /// <summary>32 bit ARGB bitmap'i UpdateLayeredWindow ile pencereye basar.</summary>
    private void SetBitmap(Bitmap bitmap, Point position)
    {
        IntPtr screenDc = Native.GetDC(IntPtr.Zero);
        IntPtr memDc = Native.CreateCompatibleDC(screenDc);
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;
        try
        {
            // Color.FromArgb(0) → alpha kanalı korunur (premultiplied DIB).
            hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
            oldBitmap = Native.SelectObject(memDc, hBitmap);

            var size = new Native.SIZE(bitmap.Width, bitmap.Height);
            var src = new Native.POINT(0, 0);
            var dst = new Native.POINT(position.X, position.Y);
            var blend = new Native.BLENDFUNCTION
            {
                BlendOp = Native.AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = Native.AC_SRC_ALPHA,
            };

            Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
        }
        finally
        {
            Native.ReleaseDC(IntPtr.Zero, screenDc);
            if (hBitmap != IntPtr.Zero)
            {
                Native.SelectObject(memDc, oldBitmap);
                Native.DeleteObject(hBitmap);
            }
            Native.DeleteDC(memDc);
        }
    }

    // Sol tıkla sürükle: Windows'a "başlık çubuğundan tutuldu" deriz, taşımayı sistem yapar
    // (timer yok, ekstra CPU yok).
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            Native.ReleaseCapture();
            Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, Native.HTCAPTION, IntPtr.Zero);
        }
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
            _sprites.Dispose();
        base.Dispose(disposing);
    }
}
