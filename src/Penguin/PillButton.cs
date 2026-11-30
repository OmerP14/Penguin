using System.Drawing.Drawing2D;

namespace Penguin;

/// <summary>Tema renklerinde yuvarlak köşeli buton. Primary: gaga turuncusu (sayfada tek ana eylem).</summary>
internal sealed class PillButton : Control
{
    private bool _hover, _pressed;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Primary { get; set; }

    public PillButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable |
                 ControlStyles.SupportsTransparentBackColor, true);
        Cursor = Cursors.Hand;
        Font = Theme.Strong;
        BackColor = Theme.Night;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _pressed = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _pressed = true; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter && Enabled)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Night);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        Color fill, text, border;
        if (!Enabled)
        {
            fill = Theme.Ice; text = Theme.Dim; border = Theme.Line;
        }
        else if (Primary)
        {
            fill = _pressed ? ControlPaint.Dark(Theme.Beak, 0.05f) : _hover ? ControlPaint.Light(Theme.Beak, 0.15f) : Theme.Beak;
            text = Theme.Night; border = fill;
        }
        else
        {
            fill = _pressed ? Theme.Selected : _hover ? Theme.IceHover : Theme.Ice;
            text = Theme.Snow; border = Theme.Line;
        }

        using (var path = Theme.RoundRect(r, LogicalToDeviceUnits(6)))
        using (var b = new SolidBrush(fill))
        using (var p = new Pen(border))
        {
            g.FillPath(b, path);
            g.DrawPath(p, path);
        }

        if (Focused && ShowFocusCues && Enabled)
        {
            var fr = Rectangle.Inflate(r, -LogicalToDeviceUnits(3), -LogicalToDeviceUnits(3));
            using var path = Theme.RoundRect(fr, LogicalToDeviceUnits(4));
            using var p = new Pen(Primary ? Theme.Night : Theme.Snow) { DashStyle = DashStyle.Dot };
            g.DrawPath(p, path);
        }

        TextRenderer.DrawText(g, Text, Font, r, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
}
