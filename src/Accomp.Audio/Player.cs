using Kampala.Accomp.Core;

namespace Kampala.Accomp.Audio;

/// <summary>오디오 출력 장치. Start에 준 함수가 오디오 스레드에서 (버퍼, 프레임 수)로 불린다(L·R 번갈아 float)</summary>
public interface IAudioOutput : IDisposable
{
    int SampleRate { get; }
    void Start(RenderCallback render);
}

public delegate void RenderCallback(Span<float> interleaved, int frames);

/// <summary>
/// 재생기: 맥 Player와 같은 동작. 곡을 마디 단위로 꺼내(Scheduler) 150ms 앞서서만 소리 엔진에 샘플 시각으로 예약한다.
/// 다음 마디는 Conductor가 정한다(이동 예약·구간 반복·엔딩은 마디 경계에서 반영).
/// 시각은 엔진이 렌더한 샘플 수. 10ms마다 작업 스레드에서 Tick. 화면은 Changed 사건을 받아 상태를 읽는다(다른 스레드에서 옴)
/// </summary>
public sealed class Player : IDisposable
{
    const double Lookahead = 0.15, StartDelay = 0.1;

    public Engine Engine { get; }
    public SoundBank Bank { get; }
    readonly IAudioOutput output;
    readonly object gate = new();
    readonly Thread thread;
    volatile bool disposed;

    Song? song;
    Scheduler? sched;

    /// <summary>상태가 바뀜(재생·정지, 지금 마디, 카운트인, 엔딩, 예약). 작업 스레드에서 불림</summary>
    public event Action? Changed;

    public bool IsPlaying { get; private set; }
    /// <summary>일시 정지 중(IsPlaying은 그대로 true). Resume()하면 멈춘 박에서 이어 감</summary>
    public bool IsPaused { get; private set; }
    /// <summary>연주 중에 올린 조(반음). 이번 연주에만 쓰고 곡 파일에는 저장하지 않음</summary>
    public int LiveShift { get { lock (gate) return sched?.LiveShift ?? 0; } }
    /// <summary>올리기로 예약한 반음 수. 다음 구간에 들어가거나 이동할 때 적용</summary>
    public int PendingShift { get { lock (gate) return sched?.PendingShift ?? 0; } }
    /// <summary>지금 소리 나는 마디 번호(1부터), 정지 중이면 null</summary>
    public int? CurrentBar { get; private set; }
    public bool IsCountingIn { get; private set; }
    public bool IsEnding { get; private set; }
    /// <summary>길게 눌러 고른 시작 지점의 마디(녹색 표시). 그 마디가 연주되기 시작하면 null</summary>
    public int? CueBar { get; private set; }
    /// <summary>연주 진행(예약된 이동 확인용). 정지 중이면 null</summary>
    public Conductor? Conductor { get { lock (gate) return sched?.Conductor; } }

    /// <summary>이동 시점: false 현재 마디 끝, true 현재 프레이즈(4마디) 끝</summary>
    public bool SwitchAtPhraseEnd { get; set; }
    bool loop;
    public bool Loop { get => loop; set { lock (gate) { loop = value; if (sched is not null) sched.Conductor.Loop = value; } } }
    Dynamics dynamics = Dynamics.Normal;
    /// <summary>반주 세기, 다음 마디부터</summary>
    public Dynamics Dynamics { get => dynamics; set { lock (gate) { dynamics = value; if (sched is not null) sched.Dynamics = value; } } }
    public bool CountIn { get; set; } = true;
    public bool IntroOn { get; set; }
    double tempo = 72;
    public double Tempo { get => tempo; set { lock (gate) { tempo = value; if (sched is not null) sched.Tempo = value; } } }
    int transpose;
    public int Transpose { get => transpose; set { lock (gate) { transpose = value; if (sched is not null) sched.Transpose = value; } } }
    bool melodyOn;
    /// <summary>가이드 멜로디 켜기(앱 전체 설정). 끄면 울리던 멜로디 음을 바로 끔</summary>
    public bool MelodyOn
    {
        get => melodyOn;
        set
        {
            lock (gate)
            {
                melodyOn = value;
                if (sched is not null) sched.MelodyOn = value;
                if (!value && !melodyOnly) { sched?.MuteMelody(); AllNotesOff(Part.Melody); } // 이 마디에 남은 음도 버림
            }
        }
    }
    bool melodyOnly;
    /// <summary>멜로디만 듣기, 다음 마디부터</summary>
    public bool MelodyOnly { get => melodyOnly; set { lock (gate) { melodyOnly = value; if (sched is not null) sched.MelodyOnly = value; } } }
    float melodyVolume = 1;
    /// <summary>가이드 멜로디 크기 0~1(1 = 측정해 맞춘 기본 크기). 바로 적용</summary>
    public float MelodyVolume { get => melodyVolume; set { melodyVolume = value; Engine.SetVolume(Part.Melody, value); } }

    readonly Dictionary<Part, SoundChoice> sounds = [];
    /// <summary>악기별로 실제 쓰고 있는 음원(파일이 없으면 기본 음원으로 바뀐 것)</summary>
    public SoundChoice SoundOf(Part p) => sounds[p];

    /// <param name="initialSounds">처음 쓸 음원(없으면 기본값). null을 주면 음원을 읽지 않고 시작(앱이 뒤에서 SetSound로 읽음)</param>
    public Player(IAudioOutput output, SoundBank bank, IReadOnlyDictionary<Part, SoundChoice>? initialSounds = null, bool loadSounds = true)
    {
        this.output = output;
        Bank = bank;
        Engine = new Engine(output.SampleRate, bank.Font);
        foreach (var p in Enum.GetValues<Part>())
        {
            var c = initialSounds?.GetValueOrDefault(p) ?? Sounds.Default(p);
            if (loadSounds) SetSound(p, c); else sounds[p] = c;
        }
        output.Start(Engine.Render);
        thread = new Thread(Run) { IsBackground = true, Name = "kampala-player", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    /// <summary>악기 음원 바꾸기. 파일이 없으면 그 메뉴의 첫 음원. 큰 파일은 몇 초 걸릴 수 있어 화면 스레드가 아닌 곳에서 부른다</summary>
    public SoundChoice SetSound(Part part, SoundChoice choice)
    {
        var used = Bank.Select(Engine, part, choice, Sounds.Menu(part)[0]);
        lock (gate)
        {
            sounds[part] = used;
            if (sched is not null) sched.Off = OffParts();
        }
        return used;
    }

    HashSet<Part> OffParts() => sounds.Where(kv => kv.Value.Off).Select(kv => kv.Key).ToHashSet();

    public void Load(Song s)
    {
        Stop();
        lock (gate)
        {
            song = s;
            tempo = s.Tempo;
            transpose = s.Transpose;
            IntroOn = s.IntroOn ?? false;
        }
    }

    /// <summary>처음부터(인트로가 켜져 있으면 인트로부터) 재생</summary>
    public void Play() => Start(null, null);

    /// <summary>마디를 누름: 재생 중이면 이동 예약(같은 곳을 다시 누르면 취소), 정지 중이면 그 마디부터 재생</summary>
    public void Tap(int bar)
    {
        lock (gate)
        {
            if (IsPlaying && !IsPaused) { sched!.Conductor.Request(bar, SwitchAtPhraseEnd); RequestChanged(); return; }
        }
        Stop(); // 일시 정지 중에 누르면 거기부터 새로 시작
        Start(bar, null);
    }

    /// <summary>마디를 길게 누름: 곡 파일 cues에 있는 마디만 반응. 정지 중이면 남은 박만 카운트인하고 그 지점부터, 재생 중이면 지금 마디를 마치고</summary>
    public bool Hold(int bar)
    {
        Song.Cue? cue;
        int from;
        lock (gate)
        {
            if (song?.CueAt(bar) is not { } c) return false;
            cue = c;
            from = song.StartBeat(c);
            if (IsPlaying && !IsPaused) { sched!.Conductor.Request(bar, false, from); RequestChanged(); return true; }
        }
        Stop();
        CueBar = bar;
        Start(bar, from);
        return cue is not null;
    }

    /// <summary>구간 번호(0부터)의 첫 마디를 누른 것과 같음</summary>
    public void TapSection(int index)
    {
        int? bar;
        lock (gate) bar = song is not null && index >= 0 && index < song.Sections.Count ? song.Sections[index].Start : null;
        if (bar is int b) Tap(b);
    }

    /// <summary>연주 순서에서 다음에 나올 다른 구간으로(페달)</summary>
    public void NextSection()
    {
        lock (gate)
        {
            if (sched?.Conductor.NextSectionBar is int bar) { sched.Conductor.Request(bar, SwitchAtPhraseEnd); RequestChanged(); }
        }
    }

    public void CancelJump() { lock (gate) { sched?.Conductor.Cancel(); RequestChanged(); } }

    /// <summary>다음 구간부터 반음 수만큼 조를 올림(연주 중에만). 같은 값을 다시 부르면 취소</summary>
    public void RaiseKey(int semitones) { lock (gate) { if (IsPlaying && !IsEnding) sched?.RaiseKey(semitones); } Notify(); }

    /// <summary>예약이 바뀐 뒤(gate 안에서): 필인과 녹색 표시를 새 예약에 맞춤</summary>
    void RequestChanged()
    {
        if (sched is not null)
        {
            sched.RequestChanged();
            var p = sched.Conductor.Pending;
            CueBar = p?.FromBeat is not null ? sched.Conductor.Order[p.Index] : null; // 다른 곳으로 바꾸거나 취소하면 녹색 해제
        }
        Notify();
    }

    /// <summary>엔딩: 현재 마디를 마치고 으뜸화음으로 끝냄</summary>
    public void EndSong() { lock (gate) { sched?.Conductor.RequestEnding(); RequestChanged(); } }

    /// <summary>일시 정지. 이미 보낸 음(150ms 앞까지)은 그대로 울리고 그 자리에서 멈춤</summary>
    public void Pause()
    {
        lock (gate)
        {
            if (sched is null || IsPaused) return;
            IsPaused = true;
            foreach (var e in sched.Pause()) Engine.Push(e);
            if (sched.LabelAt(sched.SentUntil) is int label) Show(label);
        }
        Notify();
    }

    /// <summary>멈춘 박에서 이어 감. 울리던 화음·멜로디는 다시 울림</summary>
    public void Resume()
    {
        lock (gate)
        {
            if (sched is null || !IsPaused) return;
            IsPaused = false;
            sched.Resume(Engine.Frame + StartDelay * Engine.SampleRate);
            TickLocked();
        }
        Notify();
    }

    void Start(int? bar, int? fromBeat)
    {
        lock (gate)
        {
            if (song is null || IsPlaying) return;
            var startFrame = Engine.Frame + StartDelay * Engine.SampleRate;
            sched = new Scheduler(song, Engine.SampleRate, startFrame, bar, fromBeat, intro: IntroOn, loop: loop, countIn: CountIn,
                tempo: tempo, dynamics: dynamics, transpose: transpose, melodyOn: melodyOn, melodyOnly: melodyOnly) { Off = OffParts() };
            IsPlaying = true;
            IsPaused = false;
            IsEnding = false;
            TickLocked();
        }
        Notify();
    }

    public void Stop()
    {
        lock (gate)
        {
            if (sched is null && !IsPlaying) return;
            sched = null;
            Engine.Silence();
            IsPlaying = false;
            IsPaused = false;
            IsCountingIn = false;
            IsEnding = false;
            CurrentBar = null;
            CueBar = null;
        }
        Notify();
    }

    void AllNotesOff(Part part) => Engine.SendNow(new Scheduler.Event(0, (int)part, 0xB0, 123, 0));

    void Run()
    {
        while (!disposed)
        {
            Thread.Sleep(10);
            bool changed, stop;
            lock (gate) { (changed, stop) = TickLocked(); }
            if (stop) Stop();
            else if (changed) Notify();
        }
    }

    /// <summary>곧 울릴 음을 엔진에 보내고 화면 상태를 맞춘다. (상태가 바뀌었는지, 곡이 끝났는지)</summary>
    (bool changed, bool stop) TickLocked()
    {
        if (sched is null || IsPaused) return (false, false);
        double now = Engine.Frame;
        sched.CatchUp(now); // PC가 바빠 늦었으면 밀린 음을 한꺼번에 내지 않고 멈춘 만큼 뒤로 밂
        foreach (var e in sched.Due(now + Lookahead * Engine.SampleRate)) Engine.Push(e);
        var changed = shownShift != (sched.LiveShift, sched.PendingShift); // 올린 조가 적용됨
        shownShift = (sched.LiveShift, sched.PendingShift);
        if (sched.LabelAt(now) is int label) changed |= Show(label);
        return (changed, sched.EndFrame is double end && now >= end);
    }

    (int, int) shownShift;

    /// <summary>지금 소리 나는 것(마디 번호, -1 카운트인, 0 엔딩)을 상태에 반영. 바뀌었으면 true</summary>
    bool Show(int label)
    {
        var bar = label > 0 ? label : (int?)null;
        if (label > 0 && label == CueBar) CueBar = null; // 시작 지점이 연주되기 시작하면 녹색 해제
        var changed = bar != CurrentBar || IsCountingIn != (label == -1) || IsEnding != (label == 0);
        IsCountingIn = label == -1;
        IsEnding = label == 0;
        CurrentBar = bar;
        return changed;
    }

    void Notify() => Changed?.Invoke();

    public void Dispose()
    {
        disposed = true;
        output.Dispose();
    }
}
