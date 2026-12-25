namespace Kampala.Accomp.Core;

/// <summary>페르마타(늘임표). 곡 파일 fermatas에 적은 박의 음을 Extra 박만큼 더 울린 뒤 원래 템포로 이어 간다. 맥 Fermata.swift와 같음</summary>
/// <param name="Bar">앱의 마디 번호</param>
/// <param name="Beat">1부터. 반 박 자리면 2.5처럼</param>
/// <param name="Extra">더 울릴 박 수. 없으면 1</param>
public sealed record Fermata(int Bar, double Beat, double? Extra = null);

/// <summary>늘임 하나: From 박에 울리는 소리를 End 박에서 Extra 박만큼 더 끎(박은 마디 안, 0부터)</summary>
public sealed record Hold(double From, double End, double Extra)
{
    /// <summary>
    /// From에 울리고 있는 반주는 그대로 붙들고, From 뒤 End 전에 새로 칠 음(드럼 포함)은 쉬고, End부터는 Extra만큼 뒤로 민다.
    /// 멜로디는 빼지 않고 End까지 울리던 음만 늘인다.
    /// </summary>
    public List<NoteEvent> Apply(IEnumerable<NoteEvent> events)
    {
        var output = new List<NoteEvent>();
        foreach (var e in events)
        {
            var stop = e.Start + e.Length;
            var melody = e.Part == Part.Melody;
            if (e.Start >= End - 1e-6) output.Add(e with { Start = e.Start + Extra });
            else if (!melody && e.Start > From + 1e-6) { }
            else if (e.Part == Part.Drums) output.Add(e);
            else if (stop > End - 1e-6) output.Add(e with { Length = e.Length + Extra });
            else if (!melody && stop > From + 1e-6) output.Add(e with { Length = End + Extra - e.Start });
            else output.Add(e);
        }
        return output;
    }
}

public static class FermataExtensions
{
    /// <summary>그 마디의 늘임(박은 0부터, 뒤에 있는 것부터). 범위 밖이나 0 이하로 적힌 것은 무시</summary>
    public static List<Hold> Holds(this Song song, int number)
    {
        var marks = (song.Fermatas ?? []).Where(f => f.Bar == number).ToList();
        var output = new List<Hold>();
        if (marks.Count == 0) return output;
        var bar = song.Bar(number);
        double beats = bar.Beats;
        var notes = song.MelodyNotes(number);
        foreach (var m in marks)
        {
            double at = m.Beat - 1, extra = m.Extra ?? 1;
            if (!(at >= 0 && at < beats && extra > 0)) continue;
            // 늘이는 자리: 그 박에 울리는 멜로디 음. 쉼표면 그 쉼표 전체, 멜로디 없는 곡은 그 박 하나
            double start = at, end = at + 1;
            if (notes.FirstOrDefault(n => n.Start <= at + 1e-9 && at < n.End - 1e-9) is { } note) { start = note.Start; end = note.End; }
            else if (song.Melody is not null)
            {
                start = notes.LastOrDefault(n => n.End <= at + 1e-9)?.End ?? 0;
                end = notes.FirstOrDefault(n => n.Start > at)?.Start ?? beats;
            }
            end = Math.Min(end, beats);
            // 늘이는 음 안에서 코드가 바뀌면 바뀐 코드부터 멈춤
            var chord = bar.Segments.Select(s => (double)s.StartBeat).LastOrDefault(b => b < end - 1e-9, 0);
            output.Add(new Hold(Math.Max(start, chord), end, extra));
        }
        return output.OrderByDescending(h => h.End).ToList();
    }
}
