namespace Kampala.Accomp.Core;

/// <summary>
/// 연주 순서에서 한 걸음씩 꺼내 그 마디의 음을 만든다. 맥 Player.tick()·drumNotes()의 음 만들기 부분과 같다(안드로이드 Sequencer와 같은 구조).
/// 사람처럼 흔들기, 멜로디가 켜졌을 때 피아노 여리게, "없음" 악기 빼기, 예약 시각 계산은 재생기가 맡는다.
/// </summary>
public sealed class Sequencer(Song song, Conductor conductor, Dynamics dynamics = Dynamics.Normal,
    int transpose = 0, bool melodyOn = false, bool melodyOnly = false)
{
    /// <summary>
    /// 한 걸음. Bar = 마디 번호(엔딩이면 0), Beats = 이 걸음의 박 수(시작 지점은 앞 쉼표를 뺀 소수일 수 있음).
    /// Cue = 시작 지점 걸음, TrailingRest = 이 마디 끝 멜로디 쉼표(박)
    /// </summary>
    public sealed record Step(int Bar, double Beats, List<NoteEvent> Events, bool Ending, bool Cue = false, double TrailingRest = 0);

    public Song Song { get; } = song;
    public Conductor Conductor { get; } = conductor;
    public Dynamics Dynamics { get; set; } = dynamics;
    public int Transpose { get; set; } = transpose;
    public bool MelodyOn { get; set; } = melodyOn;
    public bool MelodyOnly { get; set; } = melodyOnly;

    readonly Arranger arranger = new();
    int? lastBar;
    /// <summary>연주 중에 올린 조(반음). 이번 연주에만 쓰고 곡 파일에는 저장하지 않음</summary>
    public int LiveShift { get; private set; }
    /// <summary>올리기로 예약한 반음 수. 다음 구간에 들어가거나 이동할 때 적용</summary>
    public int PendingShift { get; set; }
    /// <summary>지금 마디의 드럼(필인을 나중에 고칠 때 씀). 필인을 고칠 수 없는 마디면 null</summary>
    public sealed record DrumBar(int Beats, Dynamics Dynamics, bool Natural, bool Fill);
    public DrumBar? LastDrums { get; set; }

    /// <summary>곡이 끝났으면 null</summary>
    public Step? Next()
    {
        var next = Conductor.Next();
        // 예약한 조 올리기: 새 구간에 들어가거나 이동해 온 마디부터
        if (PendingShift != 0 && next?.BarNumber is int nb && lastBar is int lb && (nb != lb + 1 || Song.Sections.Any(s => s.Start == nb)))
        {
            LiveShift += PendingShift;
            PendingShift = 0;
        }
        var shift = Transpose + LiveShift;
        switch (next)
        {
            case null: return null;
            case Conductor.Step.Bar(var number):
            {
                var bar = Song.Bar(number);
                var accompaniment = arranger.Notes(bar, shift, Dynamics).Concat(DrumNotes(number, bar)).ToList();
                var melody = arranger.Melody(Song.MelodyNotes(number), shift); // 꺼져 있어도 붙임줄 상태는 따라감
                var events = (MelodyOnly ? [] : accompaniment)
                    .Concat(melody.Where(n => MelodyOn || MelodyOnly || !n.Attack)).ToList(); // 떼기만 하는 음은 항상 보냄
                var holds = Song.Holds(number);
                foreach (var h in holds) events = h.Apply(events);
                return new Step(number, bar.Beats + holds.Sum(h => h.Extra), events, false, TrailingRest: Song.TrailingRest(number));
            }
            case Conductor.Step.Partial(var number, var from):
            {
                // 마디 전체를 만든 뒤 from 박 이전은 버리고, 걸쳐 울리던 음은 from부터 다시 울림.
                // from 박에서 멜로디가 쉬면 그 쉼표도 건너뛰어 첫 음부터
                var bar = Song.Bar(number);
                var accompaniment = arranger.Notes(bar, shift, Dynamics).Concat(DrumNotes(number, bar)).ToList();
                var melody = arranger.Melody(Song.MelodyNotes(number), shift);
                var all = (MelodyOnly ? [] : accompaniment).Concat(melody.Where(_ => MelodyOn || MelodyOnly)).ToList();
                var f = from + Song.LeadingRest(number, from);
                var holds = Song.Holds(number).Where(h => h.End > f).ToList(); // 이미 지난 페르마타는 뺌
                foreach (var h in holds) all = h.Apply(all);
                var events = new List<NoteEvent>();
                foreach (var n in all)
                {
                    if (n.Start + n.Length <= f + 1e-6) continue;
                    var m = n;
                    if (m.Start < f) m = m with { Length = m.Length - (f - m.Start), Start = f, Attack = true };
                    events.Add(m with { Start = m.Start - f });
                }
                return new Step(number, bar.Beats - f + holds.Sum(h => h.Extra), events, false, Cue: true, TrailingRest: Song.TrailingRest(number));
            }
            default: // 엔딩
            {
                LastDrums = null;
                var events = arranger.Ending(Song.Key, shift);
                if (Dynamics != Dynamics.Soft) events.AddRange(Arranger.DrumEnding()); // 마지막 화음에 크래시
                return new Step(0, 4, events, true);
            }
        }
    }

    /// <summary>드럼 한 마디. 구간이 바뀌어 들어온 마디 첫 박에 크래시, 구간 끝·이동 직전·엔딩 직전 마디 마지막 박에 필인</summary>
    List<NoteEvent> DrumNotes(int number, Bar bar)
    {
        var last = lastBar;
        lastBar = number;
        var crash = last is int l && (Song.SectionName(l) != Song.SectionName(number) || l + 1 != number);
        var held = Song.Holds(number).Any(h => h.End > bar.Beats - 1); // 마지막 박이 페르마타면 필인 없이 멈춤
        var natural = Conductor.IsSectionEnd(number);
        var fill = !held && (natural || Conductor.WillJumpAfterCurrent);
        LastDrums = held || MelodyOnly || Dynamics == Dynamics.Soft || bar.Beats < 2 ? null : new DrumBar(bar.Beats, Dynamics, natural, fill);
        return Arranger.Drums(bar.Beats, Dynamics, fill, crash);
    }
}
