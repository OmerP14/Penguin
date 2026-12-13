using System.Runtime.InteropServices;
using System.Text;


namespace Penguin.Features;

/// <summary>
/// "Seçince kopyala": fareyle metin seçilince (sürükleme veya çift/üçlü tıklama) Ctrl+C gönderir.
///
/// Güvenlik / yanlış tetiklenmeye karşı:
///  - Sadece fare BASILDIĞI anda imleç yazı imleciyse (I-beam) devreye girer
///    → pencere taşıma, dosya sürükleme, çizim vb. tetiklemez.
///  - Terminallerde çalışmaz (orada Ctrl+C çalışan programı durdurabilir).
///  - Penguin'in kendi pencerelerinde, Shift/Ctrl/Alt/Win basılıyken çalışmaz.
///  - Kanca sadece özellik açıkken ve tam ekran uygulama yokken kuruludur;
///    fare hareket etmedikçe hiçbir şey çalışmaz (boştayken CPU %0).
/// </summary>
internal sealed class SelectionCopier : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int IDC_IBEAM = 32513;
    private const uint WM_QUIT = 0x0012;
    private const int DragThreshold = 6;     // px; bundan az kıpırdama "tıklama" sayılır

    /// <summary>Ctrl+C'nin tehlikeli olduğu pencere sınıfları (terminaller).</summary>
    private static readonly HashSet<string> TerminalClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ConsoleWindowClass",              // cmd / PowerShell (klasik konsol)
        "CASCADIA_HOSTING_WINDOW_CLASS",   // Windows Terminal
        "mintty",                          // Git Bash
        "PuTTY", "VirtualConsoleClass",    // PuTTY, ConEmu
    };

    private readonly LowLevelMouseProc _proc;   // GC toplamasın diye alan olarak tutulur
    private readonly int _ownPid = Environment.ProcessId;

    // Kanca KENDİ thread'inde çalışır. Eskiden arayüz thread'indeydi: Penguin bir an meşgul olunca
    // (güncelleme kontrolü, tarama…) Windows zaman aşımı yüzünden kancayı sessizce kaldırıyor,
    // "seçince kopyala" bir daha çalışmıyordu. Bu thread GetMessage'da uyur → CPU %0.
    private Thread? _hookThread;
    private uint _hookThreadId;
    private IntPtr _hook;
    private int _copySeq;       // bekleyen kopyalamayı iptal etmek için sayaç
    private bool _enabled;
    private bool _suspended;

    private bool _buttonDown;
    private bool _sawText;      // bu basışta imleç bir an bile yazı imleci oldu mu
    private POINT _downPt;
    private long _lastUpTime;
    private POINT _lastUpPt;
    private int _clickCount;

    public SelectionCopier()
    {
        _proc = HookProc;
    }

    /// <summary>Ayardan aç/kapa.</summary>
    public bool Enabled
    {
        get => _enabled;
        set { _enabled = value; UpdateHook(); }
    }

    /// <summary>Tam ekran uygulama (oyun) açıkken kancayı tamamen kaldır.</summary>
    public void SetSuspended(bool suspended)
    {
        _suspended = suspended;
        UpdateHook();
    }

    private void UpdateHook()
    {
        bool want = _enabled && !_suspended;
        if (want && _hookThread == null)
        {
            using var ready = new ManualResetEventSlim();
            _hookThread = new Thread(() => HookThread(ready)) { IsBackground = true, Name = "Penguin mouse hook" };
            _hookThread.Start();
            ready.Wait(2000);
        }
        else if (!want && _hookThread != null)
        {
            Interlocked.Increment(ref _copySeq); // bekleyen kopyalamayı iptal et
            PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            _hookThread.Join(2000);
            _hookThread = null;
        }
    }

    private void HookThread(ManualResetEventSlim ready)
    {
        _hookThreadId = GetCurrentThreadId();
        _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
        // Mesaj kuyruğunu oluştur ki WM_QUIT ulaşabilsin.
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        ready.Set();
        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private void ScheduleCopy()
    {
        int seq = Interlocked.Increment(ref _copySeq);
        // Uygulama seçimi bitirsin, sonra kopyala. Tek seferlik; sürekli çalışan timer yok.
        _ = Task.Delay(80).ContinueWith(_ =>
        {
            if (Volatile.Read(ref _copySeq) == seq) CopyNow(seq);
        }, TaskScheduler.Default);
    }

    // Kanca her fare olayında çağrılır: olabildiğince kısa tut, asıl iş ScheduleCopy'de.
    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = (int)wParam;
            if (msg == WM_LBUTTONDOWN)
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                _downPt = info.pt;
                _buttonDown = true;
                _sawText = IsTextCursor();
                Interlocked.Increment(ref _copySeq); // yeni basış: bekleyen kopyalamayı iptal et
            }
            else if (msg == WM_MOUSEMOVE)
            {
                // Seçim çoğu zaman metnin yanındaki boşluktan (ok imleci) başlar; sürükleme
                // sırasında imleç metnin üstüne gelince yazı imlecine döner. Sadece tuş basılıyken bakılır.
                if (_buttonDown && !_sawText)
                    _sawText = IsTextCursor();
            }
            else if (msg == WM_LBUTTONUP && _buttonDown && (_sawText || IsTextCursor()))
            {
                _buttonDown = false;
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                bool dragged = Math.Abs(info.pt.X - _downPt.X) > DragThreshold || Math.Abs(info.pt.Y - _downPt.Y) > DragThreshold;

                // Çift/üçlü tıklama (kelime/satır seçimi) takibi
                long now = Environment.TickCount64;
                bool quickRepeat = now - _lastUpTime <= GetDoubleClickTime() &&
                                   Math.Abs(info.pt.X - _lastUpPt.X) <= DragThreshold &&
                                   Math.Abs(info.pt.Y - _lastUpPt.Y) <= DragThreshold;
                _clickCount = quickRepeat ? _clickCount + 1 : 1;
                _lastUpTime = now;
                _lastUpPt = info.pt;

                if (dragged || _clickCount >= 2)
                {
                    ScheduleCopy();
                }
            }
            else if (msg == WM_LBUTTONUP)
            {
                _buttonDown = false;
                _clickCount = 0; // metin dışı tıklama çift tıklama sayılmasın
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private bool IsTextCursor()
    {
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        // Her seferinde taze al: imleç boyutu/teması veya DPI değişince sistem imleçleri yeniden yaratılır.
        return GetCursorInfo(ref ci) && ci.hCursor == LoadCursor(IntPtr.Zero, IDC_IBEAM);
    }

    // Thread havuzunda çalışır (bekleme arayüzü ve kancayı tutmaz).
    private void CopyNow(int seq)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero)
            return;

        GetWindowThreadProcessId(fg, out uint pid);
        if (pid == _ownPid)
            return;

        var cls = new StringBuilder(64);
        GetClassName(fg, cls, cls.Capacity);
        if (TerminalClasses.Contains(cls.ToString()))
            return;

        // Bazı programlar (Office, Electron, ağır web sayfaları) Ctrl+C'yi geç işler ya da ilkini kaçırır;
        // o zaman panoda ESKİ metin kalıyordu. Pano gerçekten değişti mi bak, değişmediyse tekrar dene.
        uint before = GetClipboardSequenceNumber();
        int[] waits = { 0, 150, 350 };
        foreach (int wait in waits)
        {
            if (wait > 0)
            {
                Thread.Sleep(wait);
                if (GetClipboardSequenceNumber() != before) return;            // kopyalandı
            }
            if (Volatile.Read(ref _copySeq) != seq) return;                    // kullanıcı yeniden tıkladı
            if (GetForegroundWindow() != fg) return;                           // başka pencereye geçildi
            // Kullanıcı hâlâ bir tuşa/düğmeye basıyorsa karışma (Ctrl+Shift+C gibi istenmeyen kısayollar olmasın).
            if (IsDown(0x10) || IsDown(0x11) || IsDown(0x12) || IsDown(0x5B) || IsDown(0x5C) || IsDown(0x01))
                return;
            SendCtrlC();
        }
    }

    private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static void SendCtrlC()
    {
        const ushort VK_CONTROL = 0x11, VK_C = 0x43;
        var inputs = new[]
        {
            Key(VK_CONTROL, false), Key(VK_C, false), Key(VK_C, true), Key(VK_CONTROL, true),
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static INPUT Key(ushort vk, bool up) => new()
    {
        type = 1, // INPUT_KEYBOARD
        // Tarama kodu da verilir: bazı programlar sadece sanal tuş kodlu girişi yok sayıyor.
        u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = (ushort)MapVirtualKey(vk, 0), dwFlags = up ? 0x0002u : 0u } },
    };

    public void Dispose()
    {
        _enabled = false;
        UpdateHook();
        // (thread UpdateHook içinde kapatıldı)
    }

    // ───────────── P/Invoke ─────────────

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData, flags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize, flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public MOUSEINPUT mi; // birliğin boyutu doğru olsun diye
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr hInstance, int cursorName);

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CURSORINFO pci);

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam, lParam;
        public uint time;
        public POINT pt;
        public uint lPrivate;
    }

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out MSG msg, IntPtr hWnd, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG msg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG msg);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);
}
