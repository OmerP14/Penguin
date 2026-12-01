namespace Penguin;

/// <summary>
/// Ayarlar penceresi. Her satır: başlık, kısa açıklama, sağda aç/kapa anahtarı ya da seçenek grubu.
/// Değişiklik anında uygulanır ve kaydedilir (Kaydet butonu yok). Uzunsa kaydırılır.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly Settings _settings;
    private readonly Action _apply;
    private readonly TableLayoutPanel _rows = new();
    private readonly Panel _scroller = new();

    /// <summary>"Şimdi denetle" düğmesi: penguen pencerenin kendini güncelleme denetimini başlatır.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action? CheckForUpdate { get; init; }

    public SettingsForm(Settings settings, Action apply, Icon icon)
    {
        _settings = settings;
        _apply = apply;

        AutoScaleMode = AutoScaleMode.None;
        Theme.ApplyWindow(this);
        Text = L.T("Ayarlar", "Settings");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        // Satırlar kendi boyunu alır (AutoSize); kaydırmayı dıştaki panel yapar → en alttaki satıra kadar iner.
        _rows.Dock = DockStyle.Top;
        _rows.AutoSize = true;
        _rows.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _rows.ColumnCount = 2;
        _rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _rows.Padding = new Padding(S(24), S(16), S(24), S(16));
        _rows.BackColor = Theme.Night;
        _scroller.Dock = DockStyle.Fill;
        _scroller.AutoScroll = true;
        _scroller.BackColor = Theme.Night;
        _scroller.Controls.Add(_rows);
        Controls.Add(_scroller);
        Theme.DarkScrollbars(_scroller);

        AddSection(L.T("Genel", "General"));
        AddChoice(L.T("Dil", "Language"),
            L.T("Değişiklik menüde hemen, açık pencerelerde yeniden açınca görünür.",
                "Applies to the menu right away, and to open windows when you reopen them."),
            new[] { L.T("Otomatik", "Automatic"), "Türkçe", "English" },
            () => _settings.Language switch { "tr" => 1, "en" => 2, _ => 0 },
            i => _settings.Language = i switch { 1 => "tr", 2 => "en", _ => "auto" });
        AddToggle(
            L.T("Windows ile birlikte başlasın", "Start with Windows"),
            L.T("Bilgisayarı açınca Penguin kendiliğinden gelir.", "Penguin appears on its own when you turn on the computer."),
            () => _settings.StartWithWindows, v => _settings.StartWithWindows = v);

        AddSection(L.T("Penguin", "Penguin"));
        AddChoice(L.T("Boyut", "Size"),
            L.T("Penguin'in ekrandaki büyüklüğü.", "How big Penguin is on screen."),
            new[] { L.T("Küçük", "Small"), L.T("Orta", "Medium"), L.T("Büyük", "Large") },
            () => Math.Clamp(_settings.PenguinSize, 1, 3) - 1,
            i => _settings.PenguinSize = i + 1);
        AddToggle(
            L.T("Yerini hatırlasın", "Remember its place"),
            L.T("Sürüklediğin yerde açılır. Kapalıysa hep sağ altta başlar.", "Opens where you last dragged it. If off, it always starts at the bottom right."),
            () => _settings.RememberPosition, v =>
            {
                _settings.RememberPosition = v;
                if (!v) { _settings.PositionX = null; _settings.PositionY = null; }
            });
        AddToggle(
            L.T("Konuşma balonları", "Speech bubbles"),
            L.T("Bir iş bitince Penguin küçük bir balonla haber verir (\"1,2 GB temizledim!\", düşük pil…).",
                "Penguin tells you with a small bubble when something finishes (\"Cleaned 1.2 GB!\", low battery…)."),
            () => _settings.SpeechBubbles, v => _settings.SpeechBubbles = v);
        AddToggle(
            L.T("Pencerelerin üstünde dursun", "Stay on top of windows"),
            L.T("Kapatırsan Penguin pencerelerin arkasında kalır; masaüstüne dönünce görünür. Menüye her zaman tepsi ikonundan ulaşabilirsin.",
                "If off, Penguin stays behind windows and shows when you go back to the desktop. The tray icon always opens the menu."),
            () => _settings.AlwaysOnTop, v => _settings.AlwaysOnTop = v);
        AddToggle(
            L.T("Tam ekran video ve oyunlarda gizlen", "Hide during full-screen video and games"),
            L.T("YouTube'u tam ekran yaptığında ya da bir oyun açtığında Penguin kaybolur ve tamamen durur.",
                "When you go full screen on YouTube or open a game, Penguin disappears and stops completely."),
            () => _settings.HideInFullscreen, v => _settings.HideInFullscreen = v);

        AddSection(L.T("Cihaz şarjları", "Device batteries"));
        AddToggle(
            L.T("Şarj süresi tahmini", "Charge time estimate"),
            L.T("Şarj olurken ne zaman dolacağını, pildeyken ne kadar yeteceğini tahmin eder. Bunun için Penguin 30 dakikada bir cihazlarına sessizce sorar.",
                "Estimates when a device will be full and how long its battery will last. Penguin quietly checks your devices every 30 minutes for this."),
            () => _settings.BatteryEstimates, v => _settings.BatteryEstimates = v);

        AddSection(L.T("Kopyalama", "Copying"));
        AddToggle(
            L.T("Seçtiğim metni otomatik kopyala", "Copy selected text automatically"),
            L.T("Fareyle bir metni seçtiğinde panoya kendiliğinden kopyalanır. Terminal pencerelerinde çalışmaz.",
                "Text you select with the mouse is copied to the clipboard on its own. Doesn't work in terminal windows."),
            () => _settings.CopyOnSelect, v => _settings.CopyOnSelect = v);
        AddToggle(
            L.T("Ekran görüntülerini panoya al", "Put screenshots on the clipboard"),
            L.T("Win+PrtSc ya da Xbox Game Bar ile aldığın görüntü hemen panoya gelir; Ctrl+V ile yapıştırabilirsin.",
                "Screenshots taken with Win+PrtSc or Xbox Game Bar go straight to the clipboard; paste them with Ctrl+V."),
            () => _settings.CopyScreenshots, v => _settings.CopyScreenshots = v);

        AddSection(L.T("Kurulum", "Installation"));
        AddButton(
            L.T($"Penguin {Features.SelfUpdate.Current}", $"Penguin {Features.SelfUpdate.Current}"),
            _settings.LastUpdateCheck is { } last
                ? L.T($"Kurulu sürüm. Son denetim: {last.ToString("d MMMM, HH:mm", L.Culture)}", $"Installed version. Last checked: {last.ToString("MMMM d, HH:mm", L.Culture)}")
                : L.T("Kurulu sürüm. Henüz yeni sürüm denetlenmedi.", "Installed version. Not checked for a new version yet."),
            L.T("Şimdi denetle", "Check now"), primary: false, () => CheckForUpdate?.Invoke());
        AddToggle(
            L.T("Yeni sürümleri kendiliğinden denetle", "Check for new versions automatically"),
            L.T("Açılışta, günde en fazla bir kez GitHub'da Penguin'in yeni sürümüne bakar; varsa kurmadan önce sorar.",
                "On startup, at most once a day, checks GitHub for a new Penguin; asks before installing."),
            () => _settings.AutoUpdate, v => _settings.AutoUpdate = v);
        if (!Installer.IsInstalled)
            AddButton(
                L.T("Bilgisayara kur", "Install on this computer"),
                L.T("Normalde exe açılınca kendiliğinden kurulur; bu sefer kurulamadı. Başlat menüsüne ve Windows'un Yüklü uygulamalar listesine ekler.",
                    "Normally the exe installs itself when opened; this time it couldn't. Adds Penguin to the Start menu and Windows' installed apps."),
                L.T("Kur", "Install"), primary: true, InstallClicked);
        else
            AddButton(
                L.T("Kurulu", "Installed"),
                Installer.InstallDir,
                L.T("Klasörü aç", "Open folder"), primary: false,
                () => System.Diagnostics.Process.Start(SafeFile.WindowsDir("explorer.exe"), $"\"{Installer.InstallDir}\"")?.Dispose());
        AddButton(
            L.T("Penguin'i kaldır", "Uninstall Penguin"),
            L.T("Kısayolu, ayarları, kayıtları ve \"Windows ile başlat\"ı siler. Temizlikte Çöp Kutusu'na taşıdıkların orada kalır.",
                "Removes the shortcut, settings, logs and \"Start with Windows\". Things you moved to the Recycle Bin stay there."),
            L.T("Kaldır", "Uninstall"), primary: false, UninstallClicked);

        var wa = Screen.PrimaryScreen!.WorkingArea;
        ClientSize = new Size(S(640), Math.Min(S(760), wa.Height - S(80)));
    }

    // Dil değişince yeniden kurulurken kaydırma yeri korunur.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int ScrollOffset { get => -_scroller.AutoScrollPosition.Y; set => _scroller.AutoScrollPosition = new Point(0, value); }

    private int S(int logical) => LogicalToDeviceUnits(logical);

    private void Changed()
    {
        _settings.Save();
        _apply();
    }

    private void AddSection(string title)
    {
        var label = new Label
        {
            Text = title, Font = Theme.Title, ForeColor = Theme.Snow, AutoSize = true,
            Margin = new Padding(0, _rows.Controls.Count == 0 ? 0 : S(10), 0, S(10)),
        };
        _rows.Controls.Add(label, 0, _rows.RowCount);
        _rows.SetColumnSpan(label, 2);
        _rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _rows.RowCount++;
    }

    private (Panel Panel, Label Title) TextBlock(string title, string description)
    {
        var text = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Night, Margin = new Padding(0, 0, S(16), S(16)) };
        var titleLabel = new Label { Text = title, Font = Theme.Strong, ForeColor = Theme.Snow, AutoSize = true, Location = new Point(0, 0) };
        var descLabel = new Label
        {
            Text = description, Font = Theme.Small, ForeColor = Theme.Mist, AutoSize = true,
            MaximumSize = new Size(S(270), 0), Location = new Point(0, S(24)),
        };
        text.Controls.Add(titleLabel);
        text.Controls.Add(descLabel);
        text.Height = S(24) + descLabel.PreferredHeight + S(4);
        return (text, titleLabel);
    }

    private void AddToggle(string title, string description, Func<bool> get, Action<bool> set)
    {
        var (text, titleLabel) = TextBlock(title, description);
        var toggle = new ToggleSwitch
        {
            Checked = get(), Size = new Size(S(64), S(32)),
            Anchor = AnchorStyles.Top | AnchorStyles.Right, Margin = new Padding(0, S(2), 0, 0), AccessibleName = title,
        };
        toggle.CheckedChanged += (_, _) => { set(toggle.Checked); Changed(); };
        titleLabel.Cursor = Cursors.Hand;
        titleLabel.Click += (_, _) => toggle.Checked = !toggle.Checked;

        _rows.Controls.Add(text, 0, _rows.RowCount);
        _rows.Controls.Add(toggle, 1, _rows.RowCount);
        _rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _rows.RowCount++;
    }

    private void AddChoice(string title, string description, string[] options, Func<int> get, Action<int> set)
    {
        var (text, _) = TextBlock(title, description);
        var seg = new Segmented
        {
            Options = options, Size = new Size(S(290), S(34)),
            Anchor = AnchorStyles.Top | AnchorStyles.Right, Margin = new Padding(0, S(2), 0, 0), AccessibleName = title,
        };
        seg.Selected = get();
        seg.SelectedChanged += (_, _) => { set(seg.Selected); Changed(); };

        _rows.Controls.Add(text, 0, _rows.RowCount);
        _rows.Controls.Add(seg, 1, _rows.RowCount);
        _rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _rows.RowCount++;
    }

    private void AddButton(string title, string description, string buttonText, bool primary, Action click)
    {
        var (text, _) = TextBlock(title, description);
        var button = new PillButton
        {
            Text = buttonText, Primary = primary, Size = new Size(S(130), S(36)),
            Anchor = AnchorStyles.Top | AnchorStyles.Right, Margin = new Padding(0, S(2), 0, 0),
        };
        button.Click += (_, _) => click();
        _rows.Controls.Add(text, 0, _rows.RowCount);
        _rows.Controls.Add(button, 1, _rows.RowCount);
        _rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _rows.RowCount++;
    }

    private void InstallClicked()
    {
        if (!Installer.Install(out string? error))
        {
            using var fail = new ConfirmDialog(L.T("Kurulamadı", "Install failed"), error ?? "", L.T("Tamam", "OK"), Icon);
            fail.ShowDialog(this);
            return;
        }
        // Kurulan exe'yi başlat; o, bu kopya kapanana kadar bekler (tek kopya kuralı), sonra açılır.
        if (!Installer.RunningFromInstallDir)
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Installer.InstalledExe, "--bekle") { UseShellExecute = true })?.Dispose();
            Application.Exit();
        }
    }

    private void UninstallClicked()
    {
        using (var dlg = new ConfirmDialog(
                   L.T("Penguin kaldırılsın mı?", "Uninstall Penguin?"),
                   L.T("Penguin, ayarları, kayıtları ve Başlat menüsü kısayolu silinecek ve Penguin kapanacak.",
                       "Penguin, its settings, logs and Start menu shortcut will be removed, and Penguin will close."),
                   L.T("Kaldır", "Uninstall"), Icon))
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

        string? portableExe = Installer.Uninstall();
        if (portableExe != null)
        {
            using var info = new ConfirmDialog(L.T("Penguin kaldırıldı", "Penguin was removed"),
                L.T($"Bu exe kurulum klasörü dışında duruyor; istersen kendin silebilirsin:\n{portableExe}",
                    $"This exe is outside the install folder; you can delete it yourself:\n{portableExe}"),
                L.T("Tamam", "OK"), Icon);
            info.ShowDialog(this);
        }
        Application.Exit();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
