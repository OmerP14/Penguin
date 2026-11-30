namespace Pati;

/// <summary>
/// Ayarlar penceresi. Her satır: başlık, kısa açıklama, aç/kapa anahtarı.
/// Değişiklik anında uygulanır ve kaydedilir (Kaydet butonu yok).
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly Settings _settings;
    private readonly Action _apply;
    private readonly TableLayoutPanel _rows = new();

    public SettingsForm(Settings settings, Action apply, Icon icon)
    {
        _settings = settings;
        _apply = apply;

        AutoScaleMode = AutoScaleMode.None;
        Theme.ApplyWindow(this);
        Text = "Ayarlar";
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        _rows.Dock = DockStyle.Fill;
        _rows.ColumnCount = 2;
        _rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(72)));
        _rows.Padding = new Padding(S(24), S(16), S(16), S(16));
        _rows.BackColor = Theme.Night;
        Controls.Add(_rows);

        AddSection("Penguen");
        AddToggle(
            "Pencerelerin üstünde dursun",
            "Kapatırsan penguen pencerelerin arkasında kalır; ekranı kaplayan pencereler açıkken görünmez, " +
            "masaüstüne dönünce görünür. Menüye her zaman tepsi ikonundan ulaşabilirsin.",
            () => _settings.AlwaysOnTop, v => _settings.AlwaysOnTop = v);
        AddToggle(
            "Tam ekran video ve oyunlarda gizlen",
            "YouTube'u tam ekran yaptığında ya da bir oyun açtığında penguen kaybolur ve tamamen durur; çıkınca geri gelir.",
            () => _settings.HideInFullscreen, v => _settings.HideInFullscreen = v);

        AddSection("Cihaz şarjları");
        AddToggle(
            "Şarj süresi tahmini",
            "Şarj olurken ne zaman dolacağını, pildeyken ne kadar yeteceğini tahmin eder. Bunun için penguen 30 dakikada bir " +
            "cihazlarına sessizce sorar. Kapatırsan piller sadece Cihaz şarjları penceresini açınca okunur.",
            () => _settings.BatteryEstimates, v => _settings.BatteryEstimates = v);

        AddSection("Kopyalama");
        AddToggle(
            "Seçtiğim metni otomatik kopyala",
            "Fareyle bir metni seçtiğinde (sürükleyerek ya da çift tıklayarak) panoya kendiliğinden kopyalanır. " +
            "Terminal pencerelerinde çalışmaz; orada Ctrl+C çalışan programı durdurabilir.",
            () => _settings.CopyOnSelect, v => _settings.CopyOnSelect = v);
        AddToggle(
            "Ekran görüntülerini panoya al",
            "Win+PrtSc ya da Xbox Game Bar ile aldığın görüntü hemen panoya gelir; Ctrl+V ile yapıştırabilirsin.",
            () => _settings.CopyScreenshots, v => _settings.CopyScreenshots = v);

        // Son satır kalan boşluğu doldursun (satırlar üste yaslı kalsın).
        _rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _rows.Controls.Add(new Panel { Height = 1, BackColor = Theme.Night }, 0, _rows.RowCount);
        _rows.RowCount++;

        ClientSize = new Size(S(540), S(660));
    }

    private int S(int logical) => LogicalToDeviceUnits(logical);

    private void AddSection(string title)
    {
        var label = new Label
        {
            Text = title,
            Font = Theme.Title,
            ForeColor = Theme.Snow,
            AutoSize = true,
            Margin = new Padding(0, _rows.Controls.Count == 0 ? 0 : S(8), 0, S(10)),
        };
        _rows.Controls.Add(label, 0, _rows.RowCount);
        _rows.SetColumnSpan(label, 2);
        _rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _rows.RowCount++;
    }

    private void AddToggle(string title, string description, Func<bool> get, Action<bool> set)
    {
        var text = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Night, Margin = new Padding(0, 0, S(12), S(16)) };
        var titleLabel = new Label
        {
            Text = title, Font = Theme.Strong, ForeColor = Theme.Snow,
            AutoSize = true, Location = new Point(0, 0),
        };
        var descLabel = new Label
        {
            Text = description, Font = Theme.Small, ForeColor = Theme.Mist,
            AutoSize = true, MaximumSize = new Size(S(400), 0), Location = new Point(0, S(24)),
        };
        text.Controls.Add(titleLabel);
        text.Controls.Add(descLabel);
        text.Height = S(24) + descLabel.PreferredHeight + S(4);

        var toggle = new ToggleSwitch
        {
            Checked = get(),
            Size = new Size(S(64), S(32)),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Margin = new Padding(0, S(2), 0, 0),
            AccessibleName = title,
        };
        toggle.CheckedChanged += (_, _) =>
        {
            set(toggle.Checked);
            _settings.Save();
            _apply();
        };
        // Başlığa tıklamak da anahtarı değiştirsin.
        titleLabel.Cursor = Cursors.Hand;
        titleLabel.Click += (_, _) => toggle.Checked = !toggle.Checked;

        _rows.Controls.Add(text, 0, _rows.RowCount);
        _rows.Controls.Add(toggle, 1, _rows.RowCount);
        _rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _rows.RowCount++;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
