using Timer = System.Windows.Forms.Timer;

namespace Penguin;

/// <summary>
/// Penguenin durum makinesi. Penguen kendi kendine YÜRÜMEZ; kullanıcı nereye koyduysa orada kalır.
///
///   Uyuyor ──(tıklama / 10-20 dk sonra)──► Oturuyor
///   Oturuyor ──(1 dk etkileşim yok)──► Eğleniyor (müzik / kitap / kod / kaçıp geri gelme, birkaç sn) ──► Oturuyor
///   Oturuyor ──(2 dk etkileşim yok)──► Uyuyor
///   Herhangi ──(tıklama)──► Mutlu (bir kez zıplar) ──► Oturuyor
///   İş yapıyor (arama vb.) ──► yerinde paytaklama ──(bitti)──► Mutlu ──► Oturuyor
///
/// Tek bir animasyon timer'ı (8 FPS) vardır. Uyurken o timer DURUR; uyandırmayı
/// tek seferlik uzun aralıklı ayrı bir timer yapar → uyurken CPU %0.
/// Eğlence animasyonları uyanıkken zaten çalışan bu timer'ı kullanır; ek timer / ek iş yoktur.
/// </summary>
internal sealed class PenguinBrain : IDisposable
{
    private enum State { Sitting, Happy, Sleeping, Working, Fun }
    private enum Fun { Music, Read, Code, Run }

    private const int Fps = 8;
    private const int SleepAfterMs = 2 * 60 * 1000;        // 2 dk etkileşim yok → uyku
    private const int FunAfterMs = 60 * 1000;              // 1 dk etkileşim yok → bir eğlence animasyonu
    private const int WakeMinMs = 10 * 60 * 1000;          // uyurken 10-20 dk sonra kendiliğinden uyan
    private const int WakeMaxMs = 20 * 60 * 1000;
    private const int FallAsleepTicks = 4 * Fps;           // uykuya dalarken ~4 sn Zzz, sonra timer durur

    private static readonly int[] IdleSequence = { 0, 1, 2, 1 }; // nefes alma
    private static readonly int[] ReadSequence = { 0, 1, 0, 1, 0, 3, 0, 1, 2, 2, 0, 1, 0, 1, 3, 0 }; // okur, göz kırpar, sayfa çevirir

    private readonly PenguinWindow _window;
    private Sprites _sprites => _window.Sprites; // boyut değişince yeni kareler gelir
    private readonly Timer _animTimer = new() { Interval = 1000 / Fps };
    private readonly Timer _wakeTimer = new();
    private readonly Random _rng = Random.Shared;

    private State _state;
    private int _tick;               // mevcut durumdaki tick sayacı
    private long _stillSince;        // son etkileşim zamanı (ms)
    private int _blinkTicks;

    private Fun _fun;
    private Fun? _lastFun;
    private bool _funDone;           // bu sessiz dönemde eğlence animasyonu oynadı mı
    private int _runDir, _runDistance, _runSpeed, _runOffset;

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
        StopRunning();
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

    /// <summary>Kullanıcı penguene dokundu (sürükleme başlıyor): eğlence animasyonunu bırak, yerine dön.</summary>
    public void Interrupt()
    {
        if (_state == State.Fun)
            Enter(State.Sitting);
    }

    public void OnDragEnd()
    {
        if (_state == State.Sitting)
            _stillSince = Environment.TickCount64; // taşındı → uyku sayacı baştan
        _funDone = false;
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
        if (_state == State.Fun && state != State.Fun) StopRunning();
        _state = state;
        _tick = 0;
        if (state == State.Sitting)
        {
            _stillSince = Environment.TickCount64;
            _funDone = false; // yeni sessiz dönem: 1 dk sonra yine bir eğlence
        }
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
            case State.Fun: TickFun(); break;
            case State.Working: Render(); break; // iş bitene kadar paytakla, uyuma
        }
    }

    private void TickSitting()
    {
        long still = Environment.TickCount64 - _stillSince;
        if (still >= SleepAfterMs)
        {
            Enter(State.Sleeping);
            return;
        }
        if (!_funDone && still >= FunAfterMs)
        {
            StartFun();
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

    // ───────────── Eğlence animasyonları ─────────────

    private void StartFun()
    {
        _funDone = true;
        var choices = Enum.GetValues<Fun>().Where(f => f != _lastFun).ToArray(); // art arda aynısı olmasın
        _fun = choices[_rng.Next(choices.Length)];
        _lastFun = _fun;

        if (_fun == Fun.Run)
        {
            // Daha geniş olan tarafa, en fazla 4 boy kadar koş. Yer yoksa başka bir şey yap.
            int size = _sprites.Size;
            int left = _window.RunRoom(-1), right = _window.RunRoom(1);
            _runDir = right >= left ? 1 : -1;
            _runDistance = Math.Min(Math.Max(left, right), size * 4);
            if (_runDistance < size) _fun = Fun.Music;
            _runSpeed = Math.Max(2, _runDistance / 12); // ~1,5 sn'de varır
            _runOffset = 0;
        }

        // Fun durumuna geçerken uyku sayacı sıfırlanmaz: eğlence bitince ~1 dk sonra uyur.
        _state = State.Fun;
        _tick = 0;
        Render();
    }

    private int FunTicks => _fun switch
    {
        Fun.Music => 7 * Fps,
        Fun.Read => ReadSequence.Length * 4,
        Fun.Code => 6 * Fps,
        _ => int.MaxValue, // koşu: geri dönünce kendisi biter
    };

    private void TickFun()
    {
        if (_fun == Fun.Run)
        {
            TickRun();
            return;
        }
        if (_tick >= FunTicks)
        {
            BackToSitting();
            return;
        }
        Render();
    }

    // Koşu: uzaklaş → biraz dur (arkasına bakıp göz kırpar) → geri gel.
    private int _runPhase, _peekTicks;

    private void TickRun()
    {
        switch (_runPhase)
        {
            case 0:
                _runOffset = Math.Min(_runDistance, _runOffset + _runSpeed);
                if (_runOffset >= _runDistance) { _runPhase = 1; _peekTicks = 0; }
                break;
            case 1:
                if (++_peekTicks >= Fps * 3 / 2) _runPhase = 2;
                break;
            default:
                _runOffset = Math.Max(0, _runOffset - _runSpeed);
                if (_runOffset == 0) { _runPhase = 0; _window.SetRunOffset(0); BackToSitting(); return; }
                break;
        }
        _window.SetRunOffset(_runDir * _runOffset);
        Render();
    }

    private void StopRunning()
    {
        _runPhase = 0;
        _runOffset = 0;
        _window.SetRunOffset(0);
    }

    /// <summary>Eğlence bitti: oturmaya dön ama uyku sayacını sıfırlama (2. dakikada uyusun).</summary>
    private void BackToSitting()
    {
        StopRunning();
        _state = State.Sitting;
        _tick = 0;
        Render();
    }

    private void Render()
    {
        IntPtr bmp = _state switch
        {
            State.Sitting => _sprites.Get(Anim.Idle, _blinkTicks > 0 ? 3 : IdleSequence[(_tick / 3) % IdleSequence.Length]),
            State.Happy => _sprites.Get(Anim.Happy, (_tick / 2) % Sprites.FrameCount(Anim.Happy)),
            State.Working => _sprites.Get(Anim.Walk, _tick % Sprites.FrameCount(Anim.Walk)),
            State.Fun => FunFrame(),
            _ => _sprites.Get(Anim.Sleep, (_tick / 4) % Sprites.FrameCount(Anim.Sleep)),
        };
        _window.Draw(bmp);
    }

    private IntPtr FunFrame() => _fun switch
    {
        Fun.Music => _sprites.Get(Anim.Music, (_tick / 3) % 4),
        Fun.Read => _sprites.Get(Anim.Read, ReadSequence[Math.Min(_tick / 4, ReadSequence.Length - 1)]),
        // Önce "<", "</" yazılır, sonra "</>" tamamken kanatlar sırayla tuşlara basar.
        Fun.Code => _sprites.Get(Anim.Code, _tick < 6 ? 0 : _tick < 12 ? 1 : 2 + (_tick / 2) % 2),
        _ => _runPhase == 1
            ? _sprites.Get(Anim.Idle, _peekTicks is > 4 and < 7 ? 3 : 0)   // durup bakar, göz kırpar
            : _sprites.Get(Anim.Walk, (_tick / 1) % Sprites.FrameCount(Anim.Walk)), // hızlı paytaklama
    };

    public void Dispose()
    {
        _animTimer.Dispose();
        _wakeTimer.Dispose();
    }
}
