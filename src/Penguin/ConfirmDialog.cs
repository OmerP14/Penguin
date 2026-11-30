namespace Penguin;

/// <summary>Tema uyumlu, sade onay penceresi. Varsayılan düğme "Vazgeç" (Enter yanlışlıkla onaylamasın).</summary>
internal sealed class ConfirmDialog : Form
{
    private readonly string _title, _message;

    public ConfirmDialog(string title, string message, string okText, Icon? icon)
    {
        _title = title;
        _message = message;
        AutoScaleMode = AutoScaleMode.None;
        Theme.ApplyWindow(this);
        Text = L.T("Onayla", "Confirm");
        if (icon != null) Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        DoubleBuffered = true;

        int w = S(460);
        int textH = TextRenderer.MeasureText(message, Theme.Body, new Size(w - S(48), 0), TextFormatFlags.WordBreak).Height;
        ClientSize = new Size(w, S(24) + S(32) + textH + S(24) + S(58));

        var ok = new PillButton { Text = okText, Primary = true, Size = new Size(S(140), S(38)) };
        var cancel = new PillButton { Text = L.T("Vazgeç", "Cancel"), Size = new Size(S(110), S(38)) };
        ok.Location = new Point(ClientSize.Width - S(24) - ok.Width, ClientSize.Height - S(20) - ok.Height);
        cancel.Location = new Point(ok.Left - S(10) - cancel.Width, ok.Top);
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(ok);
        Controls.Add(cancel);
        Shown += (_, _) => cancel.Focus();
    }

    private int S(int v) => LogicalToDeviceUnits(v);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int x = S(24), w = ClientSize.Width - S(48);
        TextRenderer.DrawText(e.Graphics, _title, Theme.Title, new Rectangle(x, S(22), w, S(30)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(e.Graphics, _message, Theme.Body, new Rectangle(x, S(58), w, ClientSize.Height - S(58) - S(70)), Theme.Mist,
            TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }
}
