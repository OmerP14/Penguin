using System.Drawing.Drawing2D;

namespace Penguin;

/// <summary>Yan yana seçenekler (ör. Otomatik | Türkçe | English). Tıklama ve ←/→ ile seçilir.</summary>
internal sealed class Segmented : Control
{
    private string[] _options = Array.Empty<string>();
    private int _selected;
    private int _hover = -1;

    public event EventHandler? SelectedChanged;

    public Segmented()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.Night;
        Font = Theme.Body;
        TabStop = true;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string[] Options { get => _options; set { _options = value; Invalidate(); } }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Selected
    {
        get => _selected;
        set
        {
            if (value == _selected || value < 0 || value >= _options.Length) return;
            _selected = value;
            Invalidate();
            SelectedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private Rectangle Segment(int i)
    {
        int w = (Width - 1) / Math.Max(1, _options.Length);
        return new Rectangle(i * w, 0, i == _options.Length - 1 ? Width - 1 - i * w : w, Height - 1);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = Enumerable.Range(0, _options.Length).FirstOrDefault(i => Segment(i).Contains(e.Location), -1);
        if (h != _hover) { _hover = h; Invalidate(); }
        Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        Focus();
        for (int i = 0; i < _options.Length; i++)
            if (Segment(i).Contains(e.Location)) Selected = i;
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Left) Selected = Math.Max(0, _selected - 1);
        if (e.KeyCode == Keys.Right) Selected = Math.Min(_options.Length - 1, _selected + 1);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var all = new Rectangle(0, 0, Width - 1, Height - 1);
        int r = LogicalToDeviceUnits(8);
        using (var path = Theme.RoundRect(all, r))
        using (var fill = new SolidBrush(Theme.Ice))
        using (var pen = new Pen(Focused && ShowFocusCues ? Theme.Snow : Theme.Line))
        {
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }

        for (int i = 0; i < _options.Length; i++)
        {
            var seg = Rectangle.Inflate(Segment(i), -LogicalToDeviceUnits(3), -LogicalToDeviceUnits(3));
            bool on = i == _selected;
            if (on || i == _hover)
            {
                using var path = Theme.RoundRect(seg, r - 2);
                using var fill = new SolidBrush(on ? Theme.Beak : Theme.IceHover);
                g.FillPath(fill, path);
            }
            TextRenderer.DrawText(g, _options[i], on ? Theme.Strong : Font, seg, on ? Theme.Night : Theme.Snow,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }
}
