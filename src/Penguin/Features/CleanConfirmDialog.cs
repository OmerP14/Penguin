using System.Drawing.Drawing2D;

namespace Penguin.Features;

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
        Text = L.T("Temizliği onayla", "Confirm cleanup");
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
            _lines.Add((Theme.Safe, L.T($"Çöp Kutusu'na taşınacak: {recycle.Count} öğe, {Cleaner.Format(recycle.Sum(SizeOf))}", $"To the Recycle Bin: {recycle.Count} items, {Cleaner.Format(recycle.Sum(SizeOf))}"),
                L.T("Program artıkları, kırık kısayollar ve seçtiysen ekran görüntüleri. Pişman olursan Çöp Kutusu'ndan geri alabilirsin.", "Program leftovers, broken shortcuts and, if selected, screenshots. You can restore them from the Recycle Bin.")));
        if (permanent.Count > 0)
            _lines.Add((Theme.Beak, L.T($"Kalıcı silinecek: {permanent.Count} konum, {Cleaner.Format(permanent.Sum(SizeOf))}", $"Deleted permanently: {permanent.Count} locations, {Cleaner.Format(permanent.Sum(SizeOf))}"),
                L.T("Geçici dosyalar, hata raporları ve önbelleklerin İÇİ. Klasörlerin kendisi kalır; kullanımdaki dosyalar atlanır.", "The CONTENTS of temporary files, error reports and caches. The folders stay; files in use are skipped.")));
        if (bin != null)
            _lines.Add((Theme.Danger, L.T($"Geri Dönüşüm Kutusu boşaltılacak: {Cleaner.Format(bin.Size)}", $"The Recycle Bin will be emptied: {Cleaner.Format(bin.Size)}"),
                L.T("İçindekiler kalıcı olarak silinir, geri alınamaz.", "Its contents are deleted permanently and can't be restored.")));
        if (admin > 0)
            _lines.Add((Theme.Mist, L.T($"{admin} öğe için Windows yönetici izni isteyecek", $"Windows will ask for admin rights for {admin} items"),
                L.T("ProgramData / Program Files / Windows altındakiler. İzin vermezsen sadece onlar atlanır.", "Items under ProgramData / Program Files / Windows. If you say no, only those are skipped.")));

        _total = Cleaner.Format(items.Sum(SizeOf));

        var ok = new PillButton { Text = L.T("Temizle", "Clean"), Primary = true, Size = new Size(S(130), S(38)) };
        var cancel = new PillButton { Text = L.T("Vazgeç", "Cancel"), Size = new Size(S(110), S(38)) };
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
        TextRenderer.DrawText(g, L.T($"{_total} temizlemek üzeresin", $"You're about to clean {_total}"), Theme.Title, new Rectangle(x, y, w, S(30)), Theme.Snow,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        y += S(34);
        TextRenderer.DrawText(g, L.T("Neyin nereye gideceği aşağıda. Her şey log.txt dosyasına yazılır.", "Here's where everything goes. Everything is written to log.txt."), Theme.Small,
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
