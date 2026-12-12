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

    /// <summary>곡이 끝났으면 null</summary>
    public Step? Next()
    {
        switch (Conductor.Next())
        {
            case null: return null;
            case Conductor.Step.Bar(var number):
            {
                var bar = Song.Bar(number);
                var accompaniment = arranger.Notes(bar, Transpose, Dynamics).Concat(DrumNotes(number, bar)).ToList();
                var melody = arranger.Melody(Song.MelodyNotes(number), Transpose); // 꺼져 있어도 붙임줄 상태는 따라감
                var events = (MelodyOnly ? [] : accompaniment)
                    .Concat(melody.Where(n => MelodyOn || MelodyOnly || !n.Attack)).ToList(); // 떼기만 하는 음은 항상 보냄
                return new Step(number, bar.Beats, events, false, TrailingRest: Song.TrailingRest(number));
            }
            case Conductor.Step.Partial(var number, var from):
            {
                // 마디 전체를 만든 뒤 from 박 이전은 버리고, 걸쳐 울리던 음은 from부터 다시 울림.
                // from 박에서 멜로디가 쉬면 그 쉼표도 건너뛰어 첫 음부터
                var bar = Song.Bar(number);
                var accompaniment = arranger.Notes(bar, Transpose, Dynamics).Concat(DrumNotes(number, bar)).ToList();
                var melody = arranger.Melody(Song.MelodyNotes(number), Transpose);
                var all = (MelodyOnly ? [] : accompaniment).Concat(melody.Where(_ => MelodyOn || MelodyOnly));
                var f = from + Song.LeadingRest(number, from);
                var events = new List<NoteEvent>();
                foreach (var n in all)
                {
                    if (n.Start + n.Length <= f + 1e-6) continue;
                    var m = n;
                    if (m.Start < f) m = m with { Length = m.Length - (f - m.Start), Start = f, Attack = true };
                    events.Add(m with { Start = m.Start - f });
                }
                return new Step(number, bar.Beats - f, events, false, Cue: true, TrailingRest: Song.TrailingRest(number));
            }
            default: // 엔딩
            {
                var events = arranger.Ending(Song.Key, Transpose);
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
        var fill = Conductor.IsSectionEnd(number) || Conductor.WillJumpAfterCurrent;
        return Arranger.Drums(bar.Beats, Dynamics, fill, crash);
    }
}
