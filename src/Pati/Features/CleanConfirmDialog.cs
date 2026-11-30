using System.Drawing.Drawing2D;

namespace Pati.Features;

/// <summary>
/// Temizlemeden önce son onay: ne Çöp Kutusu'na gidecek (geri alınabilir), ne kalıcı silinecek,
/// yönetici izni gerekecek mi. Varsayılan düğme "Vazgeç" (Enter yanlışlıkla silmesin).
/// </summary>
internal sealed class CleanConfirmDialog : Form
{
    private readonly List<(Color Dot, string Title, string Detail)> _lines = new();
    private readonly string _total;

    public CleanConfirmDialog(IReadOnlyList<Leftover> items, Icon icon)
    {
        AutoScaleMode = AutoScaleMode.None;
        Theme.ApplyWindow(this);
        Text = "Temizliği onayla";
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        DoubleBuffered = true;

        var recycle = items.Where(i => i.ToRecycleBin).ToList();
        var permanent = items.Where(i => !i.ToRecycleBin && i.Category != JunkCategory.RecycleBin).ToList();
        var bin = items.FirstOrDefault(i => i.Category == JunkCategory.RecycleBin);
        int admin = items.Count(i => i.NeedsAdmin);

        if (recycle.Count > 0)
            _lines.Add((Theme.Safe, $"Çöp Kutusu'na taşınacak: {recycle.Count} öğe, {Cleaner.Format(recycle.Sum(SizeOf))}",
                "Program artıkları, kırık kısayollar ve seçtiysen ekran görüntüleri. Pişman olursan Çöp Kutusu'ndan geri alabilirsin."));
        if (permanent.Count > 0)
            _lines.Add((Theme.Beak, $"Kalıcı silinecek: {permanent.Count} konum, {Cleaner.Format(permanent.Sum(SizeOf))}",
                "Geçici dosyalar, hata raporları ve önbelleklerin İÇİ. Klasörlerin kendisi kalır; kullanımdaki dosyalar atlanır."));
        if (bin != null)
            _lines.Add((Theme.Danger, $"Geri Dönüşüm Kutusu boşaltılacak: {Cleaner.Format(bin.Size)}",
                "İçindekiler kalıcı olarak silinir, geri alınamaz."));
        if (admin > 0)
            _lines.Add((Theme.Mist, $"{admin} öğe için Windows yönetici izni isteyecek",
                "ProgramData / Program Files / Windows altındakiler. İzin vermezsen sadece onlar atlanır."));

        _total = Cleaner.Format(items.Sum(SizeOf));

        var ok = new PillButton { Text = "Temizle", Primary = true, Size = new Size(S(130), S(38)) };
        var cancel = new PillButton { Text = "Vazgeç", Size = new Size(S(110), S(38)) };
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(ok);
        Controls.Add(cancel);
        CancelButton = null;

        int height = S(24) + S(34) + S(28) + _lines.Count * S(64) + S(16) + S(58);
        ClientSize = new Size(S(520), height);
        ok.Location = new Point(ClientSize.Width - S(24) - ok.Width, ClientSize.Height - S(20) - ok.Height);
        cancel.Location = new Point(ok.Left - S(10) - cancel.Width, ok.Top);
        Shown += (_, _) => cancel.Focus();
    }

    private static long SizeOf(Leftover i) => Math.Max(0, i.Size);

    private int S(int v) => LogicalToDeviceUnits(v);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        int x = S(24), w = ClientSize.Width - S(48);
        int y = S(22);
        TextRenderer.DrawText(g, $"{_total} temizlemek üzeresin", Theme.Title, new Rectangle(x, y, w, S(30)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        y += S(34);
        TextRenderer.DrawText(g, "Neyin nereye gideceği aşağıda. Her şey log.txt dosyasına yazılır.", Theme.Small,
            new Rectangle(x, y, w, S(20)), Theme.Mist, TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        y += S(28);

        foreach (var (dot, title, detail) in _lines)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, x, y + S(5), S(10), S(10));
            g.SmoothingMode = SmoothingMode.None;
            TextRenderer.DrawText(g, title, Theme.Strong, new Rectangle(x + S(20), y, w - S(20), S(22)), Theme.Snow,
                TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, detail, Theme.Small, new Rectangle(x + S(20), y + S(22), w - S(20), S(38)), Theme.Mist,
                TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            y += S(64);
        }
    }
}
