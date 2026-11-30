using Timer = System.Windows.Forms.Timer;

namespace Penguin;

/// <summary>
/// Penguenin durum makinesi. Penguen kendi kendine YÜRÜMEZ; kullanıcı nereye koyduysa orada kalır.
///
///   Uyuyor ──(tıklama / 10-20 dk sonra)──► Oturuyor
///   Oturuyor ──(2 dk etkileşim yok)──► Uyuyor
///   Herhangi ──(tıklama)──► Mutlu (bir kez zıplar) ──► Oturuyor
///   İş yapıyor (arama vb.) ──► yerinde paytaklama ──(bitti)──► Mutlu ──► Oturuyor
///
/// Tek bir animasyon timer'ı (8 FPS) vardır. Uyurken o timer DURUR; uyandırmayı
/// tek seferlik uzun aralıklı ayrı bir timer yapar → uyurken CPU %0.
/// </summary>
internal sealed class PenguinBrain : IDisposable
{
    private enum State { Sitting, Happy, Sleeping, Working }

    private const int Fps = 8;
    private const int SleepAfterMs = 2 * 60 * 1000;        // 2 dk etkileşim yok → uyku
    private const int WakeMinMs = 10 * 60 * 1000;          // uyurken 10-20 dk sonra kendiliğinden uyan
    private const int WakeMaxMs = 20 * 60 * 1000;
    private const int FallAsleepTicks = 4 * Fps;           // uykuya dalarken ~4 sn Zzz, sonra timer durur

    private static readonly int[] IdleSequence = { 0, 1, 2, 1 }; // nefes alma

    private readonly PenguinWindow _window;
    private Sprites _sprites => _window.Sprites; // boyut değişince yeni kareler gelir
    private readonly Timer _animTimer = new() { Interval = 1000 / Fps };
    private readonly Timer _wakeTimer = new();
    private readonly Random _rng = Random.Shared;

    private State _state;
    private int _tick;               // mevcut durumdaki tick sayacı
    private long _stillSince;        // son etkileşim zamanı (ms)
    private int _blinkTicks;

    public PenguinBrain(PenguinWindow window)
    {
        _window = window;
        _animTimer.Tick += (_, _) => OnTick();
        _wakeTimer.Tick += (_, _) => WakeUp();
    }

    public void Start() => WakeUp();

    /// <summary>Penguen gizlenince: tüm timer'lar durur (CPU %0).</summary>
    public void Pause()
    {
        _animTimer.Stop();
        _wakeTimer.Stop();
    }

    /// <summary>Penguen tekrar görününce uyanık başlar.</summary>
    public void Resume() => WakeUp();

    // ───────────── Dışarıdan gelen olaylar ─────────────

    public void OnClick()
    {
        if (_state == State.Sleeping)
            WakeUp();
        Enter(State.Happy);
    }

    public void OnDragEnd()
    {
        if (_state == State.Sitting)
            _stillSince = Environment.TickCount64; // taşındı → uyku sayacı baştan
    }

    private bool _working;

    /// <summary>Bir iş (arama, tarama…) başladı/bitti. Çalışırken yerinde paytaklar, bitince zıplar.</summary>
    public void SetWorking(bool working)
    {
        if (working == _working)
            return;
        _working = working;

        if (working)
        {
            _wakeTimer.Stop();
            Enter(State.Working);
            _animTimer.Start();
        }
        else if (_state == State.Working)
        {
            Enter(State.Happy); // iş bitti!
        }
    }

    // ───────────── Durumlar ─────────────

    private void WakeUp()
    {
        _wakeTimer.Stop();
        Enter(_working ? State.Working : State.Sitting); // iş sürüyorsa paytaklamaya dön
        _animTimer.Start();
    }

    private void Enter(State state)
    {
        _state = state;
        _tick = 0;
        if (state == State.Sitting)
            _stillSince = Environment.TickCount64;
        Render();
    }

    private void OnTick()
    {
        _tick++;
        switch (_state)
        {
            case State.Sitting: TickSitting(); break;
            case State.Happy: TickHappy(); break;
            case State.Sleeping: TickSleeping(); break;
            case State.Working: Render(); break; // iş bitene kadar paytakla, uyuma
        }
    }

    private void TickSitting()
    {
        if (Environment.TickCount64 - _stillSince >= SleepAfterMs)
        {
            Enter(State.Sleeping);
            return;
        }

        // Ara sıra göz kırp.
        if (_blinkTicks > 0) _blinkTicks--;
        else if (_rng.Next(30) == 0) _blinkTicks = 2;

        Render();
    }

    private void TickHappy()
    {
        // Her kare 2 tick, bir kez zıpla, sonra otur.
        int total = Sprites.FrameCount(Anim.Happy) * 2;
        if (_tick >= total)
        {
            Enter(_working ? State.Working : State.Sitting); // iş sürüyorsa paytaklamaya dön
            return;
        }
        Render();
    }

    private void TickSleeping()
    {
        if (_tick >= FallAsleepTicks)
        {
            // Uykuya daldı: animasyonu dondur, timer'ı durdur → CPU %0.
            _window.Draw(_sprites.Get(Anim.Sleep, 1));
            _animTimer.Stop();
            _window.ReleaseMemory(); // uyurken bellek de en aza insin
            _wakeTimer.Interval = _rng.Next(WakeMinMs, WakeMaxMs);
            _wakeTimer.Start(); // tek seferlik: Tick'te WakeUp() onu durdurur
            return;
        }
        Render();
    }

    private void Render()
    {
        IntPtr bmp = _state switch
        {
            State.Sitting => _sprites.Get(Anim.Idle, _blinkTicks > 0 ? 3 : IdleSequence[(_tick / 3) % IdleSequence.Length]),
            State.Happy => _sprites.Get(Anim.Happy, (_tick / 2) % Sprites.FrameCount(Anim.Happy)),
            State.Working => _sprites.Get(Anim.Walk, _tick % Sprites.FrameCount(Anim.Walk)),
            _ => _sprites.Get(Anim.Sleep, (_tick / 4) % Sprites.FrameCount(Anim.Sleep)),
        };
        _window.Draw(bmp);
    }

    public void Dispose()
    {
        _animTimer.Dispose();
        _wakeTimer.Dispose();
    }
}
