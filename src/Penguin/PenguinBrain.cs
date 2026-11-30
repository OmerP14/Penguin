using Timer = System.Windows.Forms.Timer;

namespace Penguin;

/// <summary>
/// Penguenin durum makinesi. Penguen kendi kendine YÜRÜMEZ; kullanıcı nereye koyduysa orada kalır.
///
///   Uyuyor ──(tıklama / 10-20 dk sonra)──► Oturuyor
///   Oturuyor ──(1 dk etkileşim yok)──► Eğleniyor (müzik, kitap, kod, öpücük, arkadaş, gezinti, dans, hapşırma, balık, sakız, jonglör; birkaç sn) ──► Oturuyor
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
    private enum Fun { Music, Read, Code, Kiss, Friend, Wander, Dance, Sneeze, Fish, Gum, Juggle }

    private const int Fps = 8;
    private const int SleepAfterMs = 2 * 60 * 1000;        // 2 dk etkileşim yok → uyku
    private const int FunAfterMs = 60 * 1000;              // 1 dk etkileşim yok → bir eğlence animasyonu
    private const int WakeMinMs = 10 * 60 * 1000;          // uyurken 10-20 dk sonra kendiliğinden uyan
    private const int WakeMaxMs = 20 * 60 * 1000;
    private const int FallAsleepTicks = 4 * Fps;           // uykuya dalarken ~4 sn Zzz, sonra timer durur

    private static readonly int[] IdleSequence = { 0, 1, 2, 1 }; // nefes alma
    /// <summary>
    /// Eğlence animasyonları: hangi sprite satırı, hangi kare sırası, her kare kaç tick (8 tick = 1 sn).
    /// Kare −1 = düz oturan kare. Hepsi penguenin kendi karesinin içinde oynar; pencere hiç kıpırdamaz.
    /// </summary>
    private static readonly Dictionary<Fun, (Anim Anim, int[] Frames, int Ticks)> FunTable = new()
    {
        [Fun.Music] = (Anim.Music, Repeat(new[] { 0, 1, 2, 3 }, 5), 3),                              // kulaklıkla sallanır
        [Fun.Read] = (Anim.Read, new[] { 0, 1, 0, 1, 0, 3, 0, 1, 2, 2, 0, 1, 0, 1, 3, 0 }, 4),          // okur, göz kırpar, sayfa çevirir
        [Fun.Code] = (Anim.Code, new[] { 0, 0, 0, 1, 1, 1 }.Concat(Repeat(new[] { 2, 3 }, 9)).ToArray(), 2), // "<", "</", "</>" + tuşlara basar
        [Fun.Kiss] = (Anim.Kiss, new[] { 0, 0, 1, 2, 3, 3, 0, 0, 1, 2, 3, 3 }, 3),                     // öpücük
        [Fun.Friend] = (Anim.Friend, new[] { 0, 0, 1, 1, 1, 2, 3, 2, 3, 2, 3, 1, 1, 0, 0 }, 4),        // mor arkadaş gelir, kalp, gider
        [Fun.Wander] = (Anim.Wander, new[] { -1, 0, 1, 2, 3, 3, 3, 2, 1, 0, -1, -1, 4, 5, 6, 7, 7, 7, 6, 5, 4, -1 }, 3), // paytak paytak sola, sağa
        [Fun.Dance] = (Anim.Dance, Repeat(new[] { 0, 1, 2, 3 }, 4), 3),                              // dans
        [Fun.Sneeze] = (Anim.Sneeze, new[] { -1, 0, 0, 1, 1, 1, 1, 2, 2, 3, 3, 3, 3, -1 }, 3),       // hapşu!
        [Fun.Fish] = (Anim.Fish, new[] { 0, 0, 0, 0, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3 }, 3),             // balık yer
        [Fun.Gum] = (Anim.Gum, new[] { -1, 0, 0, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 3 }, 3),           // sakız balonu patlar
        [Fun.Juggle] = (Anim.Juggle, Repeat(new[] { 0, 1, 2, 3, 4, 5 }, 4), 2),                      // kartopu jonglörlüğü
    };

    private static int[] Repeat(int[] seq, int times) => Enumerable.Repeat(seq, times).SelectMany(s => s).ToArray();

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

        // Hepsi penguenin kendi karesinin içinde oynar; pencere hiç kıpırdamaz.
        // Fun durumuna geçerken uyku sayacı sıfırlanmaz: eğlence bitince ~1 dk sonra uyur.
        _state = State.Fun;
        _tick = 0;
        Render();
    }

    private int FunTicks => FunTable[_fun].Frames.Length * FunTable[_fun].Ticks;

    private void TickFun()
    {
        if (_tick >= FunTicks)
        {
            BackToSitting();
            return;
        }
        Render();
    }

    /// <summary>Eğlence bitti: oturmaya dön ama uyku sayacını sıfırlama (2. dakikada uyusun).</summary>
    private void BackToSitting()
    {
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

    private IntPtr FunFrame()
    {
        var (anim, frames, ticks) = FunTable[_fun];
        int frame = frames[Math.Min(_tick / ticks, frames.Length - 1)];
        return frame < 0 ? _sprites.Get(Anim.Idle, 0) : _sprites.Get(anim, frame);
    }

    public void Dispose()
    {
        _animTimer.Dispose();
        _wakeTimer.Dispose();
    }
}
