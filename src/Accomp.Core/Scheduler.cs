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
    /// <summary>연주하지 않는 악기("없음")</summary>
    public HashSet<Part> Off { get; set; } = [];

    public bool Finished { get; private set; }
    /// <summary>마지막 음이 울린 뒤 정지할 샘플 시각(정해지기 전 null)</summary>
    public double? EndFrame { get; private set; }

    readonly Random random;
    double nextBarFrame;
    readonly List<Event> pending = [];                    // 아직 안 보낸 사건, 시각 순
    readonly Queue<(double frame, int bar)> barStarts = new(); // 화면 표시용 (-1 카운트인, 0 엔딩)
    double lastTrailingRest;   // 직전 마디 끝 멜로디 쉼표(샘플). 시작 지점으로 넘어갈 때 잘라 냄
    double sentUntil;          // 이미 꺼내 준 시각(그 앞은 못 바꿈)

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
        Conductor = new Conductor(song, intro: fromBar is null && intro) { Loop = loop };
        if (fromBar is int b) Conductor.Request(b, atPhraseEnd: false, fromBeat: fromBeat);
        sequencer = new Sequencer(song, Conductor, dynamics, transpose ?? song.Transpose, melodyOn, melodyOnly);
        if (countIn) ScheduleCountIn(fromBeat is > 0 ? fromBeat.Value : 4); // 시작 지점은 남은 박만 셈
    }

    /// <summary>카운트인 딸깍(기본 4박). 첫 박은 높은 우드블록</summary>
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
        barStarts.Enqueue((nextBarFrame, -1));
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
            var boundary = Math.Max(nextBarFrame - cut, Math.Min(sentUntil, nextBarFrame));
            if (boundary >= horizon) break;
            MakeNextBar(boundary);
        }
        var n = 0;
        while (n < pending.Count && pending[n].Frame < horizon) n++;
        var output = pending.GetRange(0, n);
        pending.RemoveRange(0, n);
        sentUntil = Math.Max(sentUntil, horizon);
        return output;
    }

    /// <summary>시작 지점으로 넘어가며 앞 마디를 at에서 끊음: 그 뒤에 누를 음은 버리고, 뗄 음은 at 20ms 앞(이미 꺼내 준 시각보다는 뒤)에 뗌</summary>
    void CutTail(double at)
    {
        var off = Math.Max(sentUntil, at - 0.02 * SampleRate);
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
        while (barStarts.Count > 0 && barStarts.Peek().frame <= now) label = barStarts.Dequeue().bar;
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
        foreach (var n in step.Events)
        {
            if (Off.Contains(n.Part)) continue;
            var ch = (int)n.Part;
            // 사람처럼: 피아노·드럼은 시작을 ±6ms, 세기를 ±6 흔듦
            var human = n.Part is Part.Piano or Part.Drums;
            var on = nextBarFrame + n.Start * spb + (human ? (random.NextDouble() * 0.012 - 0.006) * SampleRate : 0);
            // 멜로디가 켜져 있으면 피아노를 조금 여리게 해 멜로디 자리를 비움
            var duck = n.Part == Part.Piano && (MelodyOn || MelodyOnly) ? -12 : 0;
            var velocity = human ? Math.Clamp(n.Velocity + duck + random.Next(-6, 7), 0, 255) : n.Velocity;
            if (n.Attack) pending.Add(new Event(on, ch, 0x90, n.Note, Math.Min(velocity, 127)));
            // 같은 음을 다시 누를 때 흔든 시작이 앞 음의 끝보다 먼저 오지 않게, 피아노·드럼은 15ms 일찍 뗌
            var release = human ? 0.015 * SampleRate : 1.0;
            if (n.Release) pending.Add(new Event(nextBarFrame + (n.Start + n.Length) * spb - release, ch, 0x80, n.Note, 0));
        }
        var sorted = pending.OrderBy(e => e.Frame).ToList(); // 안정 정렬(같은 시각은 넣은 순서대로)
        pending.Clear();
        pending.AddRange(sorted);
        barStarts.Enqueue((nextBarFrame, step.Bar));
        nextBarFrame += step.Beats * spb;
    }
}
