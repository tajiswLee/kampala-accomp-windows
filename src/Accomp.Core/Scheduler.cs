namespace Kampala.Accomp.Core;

/// <summary>
/// 맥 Player.start()·scheduleCountIn()·tick()의 예약 계산 부분(안드로이드 Scheduler와 같음). 마디를 꺼내 음을 샘플 시각의 MIDI 사건으로 바꾼다.
/// 재생기는 Due()로 곧 울릴 사건만 받아 소리 엔진에 넘긴다.
/// 사람처럼 흔들기(피아노·드럼 ±6ms, 세기 ±6), 멜로디가 켜지면 피아노 세기 -12, "없음" 악기 빼기도 여기서 한다.
/// </summary>
public sealed class Scheduler
{
    /// <summary>소리 엔진으로 보낼 사건. Channel은 악기(Part 번호), 카운트인은 ClickChannel</summary>
    public readonly record struct Event(double Frame, int Channel, int Status, int Data1, int Data2);

    public const int ClickChannel = 5;

    public Song Song { get; }
    public double SampleRate { get; }
    public double Tempo { get; set; }
    public Conductor Conductor { get; }
    readonly Sequencer sequencer;
    public Dynamics Dynamics { get => sequencer.Dynamics; set => sequencer.Dynamics = value; }
    public int Transpose { get => sequencer.Transpose; set => sequencer.Transpose = value; }
    public bool MelodyOn { get => sequencer.MelodyOn; set => sequencer.MelodyOn = value; }
    public bool MelodyOnly { get => sequencer.MelodyOnly; set => sequencer.MelodyOnly = value; }
    public int LiveShift => sequencer.LiveShift;
    public int PendingShift => sequencer.PendingShift;
    /// <summary>연주하지 않는 악기("없음")</summary>
    public HashSet<Part> Off { get; set; } = [];

    public bool Finished { get; private set; }
    /// <summary>마지막 음이 울린 뒤 정지할 샘플 시각(정해지기 전 null)</summary>
    public double? EndFrame { get; private set; }

    readonly Random random;
    double nextBarFrame;
    readonly List<Event> pending = [];                    // 아직 안 보낸 사건, 시각 순
    readonly List<(double frame, int bar)> barStarts = []; // 화면 표시용 (-1 카운트인, 0 엔딩)
    double lastTrailingRest;   // 직전 마디 끝 멜로디 쉼표(샘플). 시작 지점으로 넘어갈 때 잘라 냄
    /// <summary>이미 꺼내 준 시각(그 앞은 못 바꿈)</summary>
    public double SentUntil { get; private set; }
    double drumSpb;            // 지금 마디의 1박 길이(필인을 고칠 때 씀)
    readonly Dictionary<(int ch, int note), int> held = []; // 꺼내 준 음 가운데 아직 떼지 않은 것과 세기: 일시 정지 뒤 다시 울리려고

    /// <param name="startFrame">연주를 시작할 샘플 시각(지금 + 0.1초)</param>
    /// <param name="fromBar">null이면 처음부터(인트로가 켜져 있으면 인트로부터), 아니면 그 마디부터</param>
    public Scheduler(Song song, double sampleRate, double startFrame, int? fromBar = null, int? fromBeat = null,
        bool intro = false, bool loop = false, bool countIn = true, double? tempo = null, Dynamics dynamics = Dynamics.Normal,
        int? transpose = null, bool melodyOn = false, bool melodyOnly = false, Random? random = null)
    {
        Song = song;
        SampleRate = sampleRate;
        Tempo = tempo ?? song.Tempo;
        this.random = random ?? Random.Shared;
        nextBarFrame = startFrame;
        SentUntil = startFrame;
        Conductor = new Conductor(song, intro: fromBar is null && intro) { Loop = loop };
        if (fromBar is int b) Conductor.Request(b, atPhraseEnd: false, fromBeat: fromBeat);
        sequencer = new Sequencer(song, Conductor, dynamics, transpose ?? song.Transpose, melodyOn, melodyOnly);
        // 박자에 맞춰 셈. 시작 지점은 남은 박만(3박 + "주가")
        if (countIn) ScheduleCountIn(fromBeat is > 0 ? fromBeat.Value
            : song.CountInBeats(fromBar ?? (intro ? song.IntroBars?[0] : null) ?? song.Order[0][0]));
    }

    /// <summary>카운트인 딸깍. 첫 박은 높은 우드블록</summary>
    void ScheduleCountIn(int beats)
    {
        var spb = 60 / Tempo * SampleRate;
        for (var beat = 0; beat < beats; beat++)
        {
            var at = nextBarFrame + beat * spb;
            var note = beat == 0 ? 76 : 77;
            pending.Add(new Event(at, ClickChannel, 0x90, note, 100));
            pending.Add(new Event(at + spb / 2, ClickChannel, 0x80, note, 0));
        }
        barStarts.Add((nextBarFrame, -1));
        nextBarFrame += beats * spb;
    }

    /// <summary>
    /// horizon(샘플 시각)보다 먼저 울릴 사건을 시각 순으로 꺼낸다. 필요한 만큼 마디를 더 만든다.
    /// 다음이 시작 지점이면 지금 마디 끝 쉼표만큼 일찍 시작(이미 꺼내 준 사건 앞으로는 못 당김)
    /// </summary>
    public List<Event> Due(double horizon)
    {
        while (!Finished)
        {
            var cut = Conductor.WillJumpToCueAfterCurrent ? lastTrailingRest : 0;
            var boundary = Math.Max(nextBarFrame - cut, Math.Min(SentUntil, nextBarFrame));
            if (boundary >= horizon) break;
            MakeNextBar(boundary);
        }
        var n = 0;
        while (n < pending.Count && pending[n].Frame < horizon) n++;
        var output = pending.GetRange(0, n);
        pending.RemoveRange(0, n);
        SentUntil = Math.Max(SentUntil, horizon);
        foreach (var e in output)
        {
            if ((e.Status & 0xF0) == 0x90) held[(e.Channel, e.Data1)] = e.Data2;
            else if ((e.Status & 0xF0) == 0x80) held.Remove((e.Channel, e.Data1));
        }
        return output;
    }

    void Shift(double by, double after)
    {
        for (var i = 0; i < pending.Count; i++) pending[i] = pending[i] with { Frame = pending[i].Frame + by };
        for (var i = 0; i < barStarts.Count; i++) if (barStarts[i].frame > after) barStarts[i] = (barStarts[i].frame + by, barStarts[i].bar);
        nextBarFrame += by;
        EndFrame += by;
    }

    void SortPending()
    {
        var sorted = pending.OrderBy(e => e.Frame).ToList(); // 안정 정렬(같은 시각은 넣은 순서대로)
        pending.Clear();
        pending.AddRange(sorted);
    }

    /// <summary>앱이 오래 멈춰 예약이 늦었으면 밀린 음을 한꺼번에 내지 않고, 멈춘 만큼 뒤로 밀어 이어 감. Due를 부르기 전에 지금 시각으로 부름</summary>
    public void CatchUp(double now)
    {
        if (now <= SentUntil) return;
        Shift(now - SentUntil + 0.02 * SampleRate, SentUntil);
        SentUntil = now;
    }

    /// <summary>일시 정지: 이미 꺼내 준 음(150ms 앞까지)은 그대로 울리고 그 자리에서 떼는 사건을 돌려줌. 무엇이 울렸는지는 기억함</summary>
    public List<Event> Pause() => held.Keys.Select(k => new Event(SentUntil, k.ch, 0x80, k.note, 0)).ToList();

    /// <summary>멈춘 박에서 start(샘플 시각)부터 이어 감. 울리던 화음·멜로디는 다시 울림(드럼·딸깍은 제외)</summary>
    public void Resume(double start)
    {
        var from = SentUntil;
        foreach (var ((ch, note), velocity) in held)
        {
            if (ch == (int)Part.Drums || ch == ClickChannel || (ch == (int)Part.Melody && !MelodyOn && !MelodyOnly)) continue;
            // 곧 떼거나 다시 칠 음은 건너뜀
            if (pending.Any(e => e.Channel == ch && e.Data1 == note && e.Frame < from + 0.1 * SampleRate)) continue;
            pending.Add(new Event(from, ch, 0x90, note, velocity));
        }
        held.Clear();
        SortPending();
        var at = Math.Max(start, from + 0.02 * SampleRate);
        Shift(at - from, from);
        SentUntil = at;
    }

    /// <summary>이동·엔딩 예약이 바뀐 뒤: 지금 마디 끝 필인을 새 예약에 맞춤(마지막 박을 이미 꺼내 줬으면 그대로)</summary>
    public void RequestChanged()
    {
        if (sequencer.LastDrums is not { } d || Off.Contains(Part.Drums)) return;
        var fill = d.Natural || Conductor.WillJumpAfterCurrent;
        var from = nextBarFrame - drumSpb;
        var slack = 0.007 * SampleRate; // 흔든 ±6ms 포함
        if (fill == d.Fill || from - slack <= SentUntil) return;
        pending.RemoveAll(e => e.Channel == (int)Part.Drums && e.Frame >= from - slack && (e.Status & 0xF0) == 0x90);
        double last = d.Beats - 1;
        Enqueue(Arranger.Drums(d.Beats, d.Dynamics, fill, crash: false).Where(n => n.Start >= last).Select(n => n with { Start = n.Start - last }), from, drumSpb);
        sequencer.LastDrums = d with { Fill = fill };
    }

    /// <summary>가이드 멜로디를 바로 끔: 이 마디에 남은 음도 버림(이미 꺼내 준 음은 재생기가 끔)</summary>
    public void MuteMelody() => pending.RemoveAll(e => e.Channel == (int)Part.Melody && (e.Status & 0xF0) == 0x90);

    /// <summary>다음 구간부터 반음 수만큼 조를 올림(이번 연주에만). 같은 값을 다시 부르면 취소</summary>
    public void RaiseKey(int semitones)
    {
        if (Finished) return;
        sequencer.PendingShift = PendingShift == semitones || Math.Abs(Transpose + LiveShift + semitones) > 11 ? 0 : semitones;
    }

    /// <summary>시작 지점으로 넘어가며 앞 마디를 at에서 끊음: 그 뒤에 누를 음은 버리고, 뗄 음은 at 20ms 앞(이미 꺼내 준 시각보다는 뒤)에 뗌</summary>
    void CutTail(double at)
    {
        var off = Math.Max(SentUntil, at - 0.02 * SampleRate);
        var kept = new List<Event>();
        foreach (var e in pending)
        {
            if (e.Frame < off) kept.Add(e);
            else if ((e.Status & 0xF0) != 0x90) kept.Add(e with { Frame = off }); // 누를 음은 버림
        }
        pending.Clear();
        pending.AddRange(kept.OrderBy(e => e.Frame));
        nextBarFrame = at;
    }

    /// <summary>지금(샘플 시각) 소리 나는 것: 마디 번호, -1 카운트인, 0 엔딩. 바뀐 것이 없으면 null</summary>
    public int? LabelAt(double now)
    {
        int? label = null;
        while (barStarts.Count > 0 && barStarts[0].frame <= now) { label = barStarts[0].bar; barStarts.RemoveAt(0); }
        return label;
    }

    void MakeNextBar(double boundary)
    {
        var step = sequencer.Next();
        if (step is null)
        {
            Finished = true;
            EndFrame = nextBarFrame + SampleRate; // 마지막 음 1초 울린 뒤 정지
            return;
        }
        var spb = 60 / Tempo * SampleRate;
        if (step.Cue && boundary < nextBarFrame) CutTail(boundary);
        lastTrailingRest = step.TrailingRest * spb;
        if (step.Ending)
        {
            Finished = true;
            EndFrame = nextBarFrame + step.Beats * spb + 1.5 * SampleRate; // 1.5초 여운
        }
        drumSpb = spb;
        Enqueue(step.Events, nextBarFrame, spb);
        barStarts.Add((nextBarFrame, step.Bar));
        nextBarFrame += step.Beats * spb;
    }

    /// <summary>음들을 예약 목록에 넣음. start: 박 0의 샘플 시각</summary>
    void Enqueue(IEnumerable<NoteEvent> events, double start, double spb)
    {
        foreach (var n in events)
        {
            if (Off.Contains(n.Part)) continue;
            var ch = (int)n.Part;
            // 사람처럼: 피아노·드럼은 시작을 ±6ms, 세기를 ±6 흔듦
            var human = n.Part is Part.Piano or Part.Drums;
            var on = start + n.Start * spb + (human ? (random.NextDouble() * 0.012 - 0.006) * SampleRate : 0);
            // 멜로디가 켜져 있으면 피아노를 조금 여리게 해 멜로디 자리를 비움
            var duck = n.Part == Part.Piano && (MelodyOn || MelodyOnly) ? -12 : 0;
            var velocity = human ? Math.Clamp(n.Velocity + duck + random.Next(-6, 7), 0, 255) : n.Velocity;
            if (n.Attack) pending.Add(new Event(on, ch, 0x90, n.Note, Math.Min(velocity, 127)));
            // 같은 음을 다시 누를 때 흔든 시작이 앞 음의 끝보다 먼저 오지 않게, 피아노·드럼은 15ms 일찍 뗌
            var release = human ? 0.015 * SampleRate : 1.0;
            if (n.Release) pending.Add(new Event(start + (n.Start + n.Length) * spb - release, ch, 0x80, n.Note, 0));
        }
        SortPending();
    }
}
