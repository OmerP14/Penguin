// Penguen sprite sheet'ine eğlence animasyonlarını ekler (müzik, kitap, kod, öpücük, arkadaş).
// İlk 4 satır (idle, walk, sleep, happy) tools/penguin.py ile çizilmişti; burada AYNEN korunur ve
// yeni kareler o karelerin üstüne aksesuar çizilerek üretilir → stil birebir aynı kalır.
//
// Çalıştır (proje kökünden):  dotnet run --project tools/SpriteGen [önizleme-klasörü]
// Çıktı: src/Penguin/assets/penguin.png  (40×40 kareler; satırlar: idle, walk, sleep, happy, music, read, code, kiss, friend)
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

const int F = 40;
const int BaseRows = 4;

var OUTLINE = Color.FromArgb(27, 30, 50);
var BODY_D = Color.FromArgb(36, 48, 82);
var BELLY = Color.FromArgb(250, 250, 246);
var EYE = Color.FromArgb(20, 20, 30);
var SHINE = Color.White;
var CHEEK = Color.FromArgb(255, 138, 170);
var BEAK = Color.FromArgb(255, 172, 51);
var BEAK_D = Color.FromArgb(226, 120, 24);

string root = FindRoot();
string sheetPath = Path.Combine(root, "src", "Penguin", "assets", "penguin.png");

Bitmap[] idle;
Bitmap[][] baseRows = new Bitmap[BaseRows][];
using (var old = new Bitmap(sheetPath))
{
    for (int r = 0; r < BaseRows; r++)
    {
        baseRows[r] = new Bitmap[4];
        for (int c = 0; c < 4; c++) baseRows[r][c] = old.Clone(new Rectangle(c * F, r * F, F, F), PixelFormat.Format32bppArgb);
    }
}
idle = baseRows[0]; // idle[0]: normal, idle[1]: nefes (1 px basık), idle[3]: göz kırpma

// ───────────── Müzik: kulaklık, gözler keyifle kapalı, sağa sola sallanır, notalar uçar ─────────────
var music = new Bitmap[4];
(int dx, int b, (int x, int y)[] notes)[] musicPlan =
{
    (-1, 0, new[] { (34, 5) }),
    (0, 1, new[] { (34, 1), (0, 5) }),
    (1, 0, new[] { (0, 1), (34, 5) }),
    (0, 1, new[] { (34, 1), (0, 4) }),
};
for (int i = 0; i < 4; i++)
{
    var (dx, by, notes) = musicPlan[i];
    var f = Copy(idle[by]);
    Eyes(f, by, "happy");
    var deco = Layer();
    using (var g = Graphics.FromImage(deco))
    {
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using var band = new Pen(Color.FromArgb(70, 74, 96), 2);
        g.DrawArc(band, 7, 3 + by, 25, 24, 180, 180);           // başın üstünden geçen bant
        Fill(g, Color.FromArgb(232, 76, 102), 5, 11 + by, 5, 9); // sol kulaklık
        Fill(g, Color.FromArgb(232, 76, 102), 30, 11 + by, 5, 9);// sağ kulaklık
        Fill(g, Color.FromArgb(255, 140, 160), 6, 12 + by, 1, 3);
        Fill(g, Color.FromArgb(255, 140, 160), 31, 12 + by, 1, 3);
    }
    Outline(deco, OUTLINE);
    Over(f, deco);
    f = Shift(f, dx, 0);
    var noteLayer = Layer();
    foreach (var (x, y) in notes) Glyph(noteLayer, NoteGlyph, x, y, BEAK);
    Outline(noteLayer, OUTLINE);
    Over(f, noteLayer);
    music[i] = f;
}

// ───────────── Kitap: kitabı tutar, aşağı bakar, sayfa çevirir ─────────────
var read = new Bitmap[4];
for (int i = 0; i < 4; i++)
{
    int by = i == 1 ? 1 : 0;
    var f = Copy(idle[by]);
    Eyes(f, by, i == 3 ? "blink" : "down");
    var deco = Layer();
    using (var g = Graphics.FromImage(deco))
    {
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        var cover = Color.FromArgb(178, 64, 58);
        var page = Color.FromArgb(250, 243, 224);
        var line = Color.FromArgb(196, 182, 156);
        Fill(g, cover, 9, 21, 23, 11);           // kapak
        Fill(g, page, 10, 22, 10, 8);            // sol sayfa
        Fill(g, page, 21, 22, 10, 8);            // sağ sayfa
        Fill(g, Color.FromArgb(120, 40, 36), 20, 21, 1, 11); // sırt
        for (int y = 24; y <= 28; y += 2)
        {
            Fill(g, line, 12, y, 6, 1);
            if (i != 2 || y > 24) Fill(g, line, 23, y, 6, 1);
        }
        if (i == 2) // sayfa çevriliyor: sağ sayfa kalkmış
        {
            using var b = new SolidBrush(page);
            g.FillPolygon(b, new[] { new Point(21, 22), new Point(27, 15), new Point(30, 17), new Point(30, 22) });
            using var p = new Pen(line);
            g.DrawLine(p, 23, 20, 26, 17);
        }
        using var hand = new SolidBrush(BODY_D);    // kitabı tutan kanatlar
        g.FillEllipse(hand, 6, 23, 6, 7);
        g.FillEllipse(hand, 29, 23, 6, 7);
    }
    Outline(deco, OUTLINE);
    Over(f, deco);
    read[i] = f;
}

// ───────────── Kod: dizüstü bilgisayar, kanatlar sırayla tuşlara basar, "</>" belirir ─────────────
var code = new Bitmap[4];
string[] codeText = { "<", "</", "</>", "</>" };
for (int i = 0; i < 4; i++)
{
    var f = Copy(idle[0]);
    var deco = Layer();
    using (var g = Graphics.FromImage(deco))
    {
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        Fill(g, Color.FromArgb(198, 206, 224), 10, 21, 21, 11);  // kapak (arkası)
        Fill(g, Color.FromArgb(226, 232, 244), 11, 22, 19, 1);   // kenar parlaması
        Fill(g, Color.FromArgb(150, 160, 182), 10, 31, 21, 1);
        Fill(g, BEAK, 19, 25, 3, 3);                              // logo
        Fill(g, Color.FromArgb(150, 160, 182), 7, 32, 27, 2);     // klavye tabanı
        int l = i % 2 == 0 ? -1 : 0, r = i % 2 == 0 ? 0 : -1;    // sırayla tuşlara bas
        using var hand = new SolidBrush(BODY_D);
        g.FillEllipse(hand, 6, 27 + l, 6, 6);
        g.FillEllipse(hand, 29, 27 + r, 6, 6);
    }
    Outline(deco, OUTLINE);
    Over(f, deco);
    var txt = Layer();
    int x = 27;
    foreach (char ch in codeText[i])
    {
        Glyph(txt, ch switch { '<' => LessGlyph, '>' => GreaterGlyph, _ => SlashGlyph }, x, 2, Color.FromArgb(110, 226, 150));
        x += 4;
    }
    Outline(txt, OUTLINE);
    Over(f, txt);
    code[i] = f;
}

var HEART = Color.FromArgb(240, 78, 112);

// ───────────── Öpücük: kanadını gagasına götürür, kalp uçurur ─────────────
var kiss = new Bitmap[4];
(bool hand, (int x, int y)[] hearts)[] kissPlan =
{
    (false, new[] { (22, 16) }),               // gagadan küçük bir kalp
    (false, new[] { (29, 12) }),
    (false, new[] { (31, 7) }),
    (false, new[] { (33, 2), (28, 11) }),
};
for (int i = 0; i < 4; i++)
{
    var f = Copy(baseRows[3][0]); // mutlu gözler
    if (kissPlan[i].hand)
    {
        var deco = Layer();
        using (var g = Graphics.FromImage(deco))
        {
            using var hand = new SolidBrush(BODY_D);
            g.FillEllipse(hand, 20, 16, 7, 6); // kanat gagada
        }
        Outline(deco, OUTLINE);
        Over(f, deco);
    }
    var hl = Layer();
    foreach (var (x, y) in kissPlan[i].hearts) Glyph(hl, HeartGlyph, x, y, HEART);
    Outline(hl, OUTLINE);
    Over(f, hl);
    kiss[i] = f;
}

// ───────────── Arkadaş: küçük mor bir penguen yandan gelir, birbirlerine kalp atarlar ─────────────
// Hepsi penguenin kendi 40×40 karesinin içinde olur; pencere hiç kıpırdamaz.
var friend = new Bitmap[4];
(int mainDx, int friendX, bool happy, (int x, int y)[] hearts)[] friendPlan =
{
    (-3, 30, false, Array.Empty<(int, int)>()),   // arkadaş köşeden bakıyor
    (-6, 22, false, Array.Empty<(int, int)>()),   // geldi
    (-6, 22, true, new[] { (25, 12) }),           // kalp
    (-6, 22, true, new[] { (27, 6) }),
};
var small = Friend(idle[0], false);
var smallHappy = Friend(baseRows[3][0], true);
for (int i = 0; i < 4; i++)
{
    var p = friendPlan[i];
    var f = Shift(Copy(p.happy ? baseRows[3][0] : idle[0]), p.mainDx, 0);
    using (var g = Graphics.FromImage(f))
        g.DrawImageUnscaled(p.happy ? smallHappy : small, p.friendX, F - small.Height);
    var hl = Layer();
    foreach (var (x, y) in p.hearts) Glyph(hl, HeartGlyph, x, y, HEART);
    Outline(hl, OUTLINE);
    Over(f, hl);
    friend[i] = f;
}

// Küçültülmüş, mora boyanmış arkadaş penguen (piksel renkleri paletten gelir → yeniden boyanabilir).
Bitmap Friend(Bitmap src, bool _)
{
    const int s = 22;
    var b = new Bitmap(s, s, PixelFormat.Format32bppArgb);
    for (int y = 0; y < s; y++)
        for (int x = 0; x < s; x++)
        {
            var c = src.GetPixel(x * F / s, y * F / s);
            if (c.A == 0) continue;
            if (c.ToArgb() == Color.FromArgb(36, 48, 82).ToArgb()) c = Color.FromArgb(92, 52, 120);
            else if (c.ToArgb() == Color.FromArgb(55, 75, 122).ToArgb()) c = Color.FromArgb(128, 76, 164);
            else if (c.ToArgb() == Color.FromArgb(92, 118, 176).ToArgb()) c = Color.FromArgb(170, 120, 210);
            b.SetPixel(x, y, c);
        }
    return b;
}

// ───────────── Sheet ─────────────
Bitmap[][] rows = baseRows.Concat(new[] { music, read, code, kiss, friend }).ToArray();
using var sheet = new Bitmap(F * 4, F * rows.Length, PixelFormat.Format32bppArgb);
using (var g = Graphics.FromImage(sheet))
{
    g.CompositingMode = CompositingMode.SourceCopy;
    for (int r = 0; r < rows.Length; r++)
        for (int c = 0; c < rows[r].Length; c++)
            g.DrawImageUnscaled(rows[r][c], c * F, r * F);
}
sheet.Save(sheetPath, ImageFormat.Png);
Console.WriteLine($"ok → {sheetPath} ({rows.Length} satır)");

if (args.Length > 0) // büyütülmüş önizleme
{
    const int S = 6;
    using var prev = new Bitmap(sheet.Width * S, sheet.Height * S);
    using var g = Graphics.FromImage(prev);
    g.Clear(Color.FromArgb(232, 238, 248));
    g.InterpolationMode = InterpolationMode.NearestNeighbor;
    g.PixelOffsetMode = PixelOffsetMode.Half;
    g.DrawImage(sheet, new Rectangle(0, 0, prev.Width, prev.Height));
    prev.Save(Path.Combine(args[0], "penguen_kareler.png"), ImageFormat.Png);
}

// ───────────── Yardımcılar ─────────────
Bitmap Layer() => new(F, F, PixelFormat.Format32bppArgb);
Bitmap Copy(Bitmap b) => b.Clone(new Rectangle(0, 0, F, F), PixelFormat.Format32bppArgb);

static void Fill(Graphics g, Color c, int x, int y, int w, int h)
{
    using var b = new SolidBrush(c);
    g.FillRectangle(b, x, y, w, h);
}

void Over(Bitmap dst, Bitmap src)
{
    using var g = Graphics.FromImage(dst);
    g.CompositingMode = CompositingMode.SourceOver;
    g.DrawImageUnscaled(src, 0, 0);
}

Bitmap Shift(Bitmap b, int dx, int dy)
{
    var n = Layer();
    using var g = Graphics.FromImage(n);
    g.DrawImageUnscaled(b, dx, dy);
    b.Dispose();
    return n;
}

// Saydam olmayan piksellerin dört komşusundaki boş piksellere kontur çizer (penguin.py ile aynı yöntem).
static void Outline(Bitmap b, Color c)
{
    var add = new List<Point>();
    for (int y = 0; y < b.Height; y++)
        for (int x = 0; x < b.Width; x++)
        {
            if (b.GetPixel(x, y).A != 0) continue;
            bool edge = (x > 0 && b.GetPixel(x - 1, y).A > 0) || (x < b.Width - 1 && b.GetPixel(x + 1, y).A > 0)
                     || (y > 0 && b.GetPixel(x, y - 1).A > 0) || (y < b.Height - 1 && b.GetPixel(x, y + 1).A > 0);
            if (edge) add.Add(new Point(x, y));
        }
    foreach (var p in add) b.SetPixel(p.X, p.Y, c);
}

static void Glyph(Bitmap b, string[] rows, int x, int y, Color c)
{
    for (int r = 0; r < rows.Length; r++)
        for (int k = 0; k < rows[r].Length; k++)
            if (rows[r][k] == '#' && x + k is >= 0 and < F && y + r is >= 0 and < F)
                b.SetPixel(x + k, y + r, c);
}

// Gözleri yeniden çizer (penguin.py: göz x = 14 ve 23, y = 12 + basıklık).
void Eyes(Bitmap f, int by, string style)
{
    int ey = 12 + by;
    foreach (int x in new[] { 14, 23 })
    {
        for (int yy = ey; yy <= ey + 4; yy++)
            for (int xx = x; xx <= x + 3; xx++) f.SetPixel(xx, yy, BELLY);
        switch (style)
        {
            case "happy": // ^ ^
                f.SetPixel(x, ey + 2, EYE); f.SetPixel(x + 1, ey + 1, EYE); f.SetPixel(x + 2, ey + 2, EYE);
                f.SetPixel(x - 1, ey + 3, EYE); f.SetPixel(x + 3, ey + 3, EYE);
                break;
            case "down": // aşağı (kitaba) bakar
                for (int yy = ey + 2; yy <= ey + 4; yy++)
                    for (int xx = x; xx <= x + 3; xx++) f.SetPixel(xx, yy, EYE);
                f.SetPixel(x, ey + 4, BELLY); f.SetPixel(x + 3, ey + 4, BELLY);
                f.SetPixel(x + 1, ey + 2, SHINE);
                break;
            case "blink":
                for (int xx = x; xx <= x + 2; xx++) f.SetPixel(xx, ey + 2, EYE);
                break;
        }
    }
    for (int xx = 12; xx <= 14; xx++) f.SetPixel(xx, ey + 4, CHEEK); // yanaklar (gözün altında kalır)
    for (int xx = 26; xx <= 28; xx++) f.SetPixel(xx, ey + 4, CHEEK);
    _ = BEAK_D;
}

static string FindRoot()
{
    var d = new DirectoryInfo(AppContext.BaseDirectory);
    while (d != null && !File.Exists(Path.Combine(d.FullName, "PLAN.md"))) d = d.Parent;
    return d?.FullName ?? Directory.GetCurrentDirectory();
}

partial class Program
{
    static readonly string[] NoteGlyph = { "..##", "..#.#", "..#..", "###..", "###.." };
    static readonly string[] LessGlyph = { "..#", ".#.", "#..", ".#.", "..#" };
    static readonly string[] SlashGlyph = { "..#", "..#", ".#.", "#..", "#.." };
    static readonly string[] GreaterGlyph = { "#..", ".#.", "..#", ".#.", "#.." };
    static readonly string[] HeartGlyph = { ".#.#.", "#####", ".###.", "..#.." };
}
