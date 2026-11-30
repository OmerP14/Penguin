using System.Drawing.Drawing2D;

namespace Penguin;

/// <summary>Windows 11 tarzı aç/kapa anahtarı (tema renkleriyle). Tıklama ve Boşluk tuşuyla değişir.</summary>
internal sealed class ToggleSwitch : Control
{
    private bool _checked;

    public event EventHandler? CheckedChanged;

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        TabStop = true;
        BackColor = Theme.Night;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Focus();
        Checked = !Checked;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            Checked = !Checked;
            e.Handled = true;
        }
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        int h = Math.Min(Height - 6, LogicalToDeviceUnits(22));
        int w = h * 2;
        var track = new Rectangle((Width - w) / 2, (Height - h) / 2, w, h);

        using (var path = Theme.RoundRect(track, h / 2))
        {
            if (_checked)
            {
                using var fill = new SolidBrush(Theme.Beak);
                g.FillPath(fill, path);
            }
            else
            {
                using var fill = new SolidBrush(Theme.Ice);
                using var border = new Pen(Theme.Mist, LogicalToDeviceUnits(1));
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
        }

        int pad = LogicalToDeviceUnits(4);
        int knob = h - pad * 2;
        int kx = _checked ? track.Right - pad - knob : track.Left + pad;
        using (var knobBrush = new SolidBrush(_checked ? Theme.Night : Theme.Snow))
            g.FillEllipse(knobBrush, kx, track.Top + pad, knob, knob);

        // Klavye odağı görünür olsun.
        if (Focused && ShowFocusCues)
        {
            var focus = Rectangle.Inflate(track, LogicalToDeviceUnits(3), LogicalToDeviceUnits(3));
            using var path = Theme.RoundRect(focus, focus.Height / 2);
            using var pen = new Pen(Theme.Snow, LogicalToDeviceUnits(1));
            g.DrawPath(pen, path);
        }
    }
}
