namespace Kampala.Accomp.Core;

public enum Part { Piano, Bass, Pad, Melody, Drums }

/// <summary>음 하나. 시간은 마디 안의 박 단위. Attack=false면 누르지 않음(붙임줄로 이어진 음), Release=false면 떼지 않음</summary>
public sealed record NoteEvent(Part Part, int Note, int Velocity, double Start, double Length, bool Attack = true, bool Release = true);

/// <summary>반주 세기(Q11). 다음 마디부터 적용. 볼륨이 아니라 반주 방식</summary>
public enum Dynamics { Soft, Normal, Full }

/// <summary>
/// 발라드 반주. 맥 Arranger.swift와 같은 음을 만든다(기준 음 목록 시험으로 확인).
/// 오른손 화음은 앞 화음에서 가장 가깝게 이어지는 자리라 연주 순서대로 한 마디씩 부른다.
/// </summary>
public sealed class Arranger
{
    List<int> voicing = [];
    int? heldMelody;

    static int Clamp(int v) => Math.Clamp(v, 0, 255);

    public List<NoteEvent> Notes(Bar bar, int transpose, Dynamics dynamics = Dynamics.Normal)
    {
        var output = new List<NoteEvent>();
        var lift = dynamics switch { Dynamics.Soft => -14, Dynamics.Full => 14, _ => 0 };
        void Add(Part part, int note, int velocity, double start, double length) =>
            output.Add(new NoteEvent(part, note, Clamp(velocity + (part == Part.Pad ? 0 : lift)), start, length));

        foreach (var seg in bar.Segments)
        {
            var c = seg.Chord;
            var root = (c.Root + transpose + 120) % 12;
            var bassPc = (c.Bass + transpose + 120) % 12;
            double start = seg.StartBeat, end = seg.StartBeat + seg.Beats;
            voicing = Voice(c.HandIntervals.Select(i => (root + i) % 12).ToList(), voicing);
            var lh = 45 + (root + 3) % 12; // 왼손 근음 A2~G#3

            foreach (var n in voicing) Add(Part.Pad, n - 12, dynamics == Dynamics.Soft ? 66 : 56, start, end - start);

            if (dynamics == Dynamics.Soft)
            {
                foreach (var n in voicing) Add(Part.Piano, n, 70, start, end - start);
                Add(Part.Piano, lh, 66, start, end - start);
                continue;
            }

            // 베이스(A1~G#2): 4박 이상이면 2박마다. 풀이면 마디 끝 8분에 옥타브 위
            var bassNote = 33 + (bassPc + 3) % 12;
            var t = start;
            while (t < end)
            {
                var len = Math.Min(end - t, seg.Beats >= 4 ? 2 : end - t);
                Add(Part.Bass, bassNote, t == start ? 92 : 80, t, len);
                t += len;
            }
            if (dynamics == Dynamics.Full && seg.Beats >= 2) Add(Part.Bass, bassNote + 12, 78, end - 0.5, 0.5);

            // 오른손 화음: 보통 2박마다, 풀 매 박
            var every = dynamics == Dynamics.Full ? 1.0 : 2.0;
            var hit = start;
            while (hit < end)
            {
                var len = Math.Min(every, end - hit);
                foreach (var n in voicing) Add(Part.Piano, n, hit == start ? 74 : 64, hit, len);
                hit += len;
            }

            // 왼손 8분음 펼침: 근음·5도·옥타브·5도
            int[] pattern = [lh, lh + 7, lh + 12, lh + 7];
            for (var k = 0; k < seg.Beats * 2; k++)
            {
                var pos = start + k / 2.0;
                Add(Part.Piano, pattern[k % 4], k == 0 ? 66 : (k % 2 == 0 ? 56 : 48), pos, Math.Min(end - pos, 1));
            }
        }
        return output;
    }

    /// <summary>드럼 한 마디(일반 MIDI 드럼 음 번호). 소프트는 치지 않음. crash: 첫 박 크래시, fill: 마지막 박 16분 필인</summary>
    public static List<NoteEvent> Drums(int beats, Dynamics dynamics, bool fill, bool crash)
    {
        var output = new List<NoteEvent>();
        if (dynamics == Dynamics.Soft || beats <= 0) return output;
        var full = dynamics == Dynamics.Full;
        void Hit(int note, int velocity, double at) =>
            output.Add(new NoteEvent(Part.Drums, note, Clamp(velocity + (full ? 14 : 0)), at, 0.25));
        double b = beats;
        var fillFrom = fill && beats >= 2 ? b - 1 : b;
        var step = beats == 6 ? 1.0 : 0.5;
        for (var at = 0.0; at < fillFrom - 1e-9; at += step)
            Hit(full ? 51 : 42, at % 1 == 0 ? 60 : 44, at);
        (double[] kicks, double[] snares) = beats switch
        {
            4 => (full ? [0, 2, 2.5] : [0, 2], [1, 3]),
            3 => ([0], [2]),
            2 => ([0], [1]),
            6 => ([0], [3]),
            _ => (new double[] { 0 }, Array.Empty<double>()),
        };
        foreach (var k in kicks) if (k < fillFrom) Hit(36, k == 0 ? 86 : 74, k);
        foreach (var s in snares) if (s < fillFrom) Hit(full ? 38 : 37, 76, s);
        if (crash) Hit(49, 80, 0);
        if (fillFrom < b)
        {
            int[] toms = full ? [50, 47, 45, 43] : [38, 38, 47, 43]; // 높은 탐 → 바닥 탐
            for (var i = 0; i < toms.Length; i++) Hit(toms[i], 58 + i * 7, fillFrom + i * 0.25);
        }
        return output;
    }

    /// <summary>엔딩 화음에 맞춰 킥과 크래시 한 번</summary>
    public static List<NoteEvent> DrumEnding() =>
        [new(Part.Drums, 36, 86, 0, 1), new(Part.Drums, 49, 84, 0, 2)];

    /// <summary>엔딩: 곡의 으뜸화음을 길게(4박) 울리고 끝낸다. 멜로디가 이어지고 있으면 뗀다</summary>
    public List<NoteEvent> Ending(string key, int transpose)
    {
        var chord = Chord.Parse(key) ?? Chord.Parse("C")!;
        var output = Notes(new Bar(chord.Name + " . . ."), transpose, Dynamics.Soft);
        var bassNote = 33 + ((chord.Root + transpose + 120) % 12 + 3) % 12;
        output.Add(new NoteEvent(Part.Bass, bassNote, 84, 0, 4));
        if (heldMelody is int held)
        {
            output.Add(new NoteEvent(Part.Melody, held, 0, 0, 0, Attack: false));
            heldMelody = null;
        }
        return output;
    }

    /// <summary>가이드 멜로디(한 옥타브 위). 붙임줄이 마디를 넘으면 다시 누르지 않고 이어서 울린다</summary>
    public List<NoteEvent> Melody(List<MelodyNote> melody, int transpose)
    {
        var output = new List<NoteEvent>();
        var notes = melody.Select(n => (note: Clamp(n.Pitch + transpose + 12), n)).ToList();
        if (heldMelody is int held)
        {
            if (notes.Count > 0 && notes[0].n.Start == 0 && notes[0].note == held)
            {
                var first = notes[0].n;
                output.Add(new NoteEvent(Part.Melody, held, 0, 0, first.Length, Attack: false, Release: !first.TieOut));
                if (first.TieOut) return output; // 마디 전체를 이어서 울림
                notes.RemoveAt(0);
            }
            else
            {
                output.Add(new NoteEvent(Part.Melody, held, 0, 0, 0, Attack: false));
            }
            heldMelody = null;
        }
        for (var i = 0; i < notes.Count; i++)
        {
            var (note, n) = notes[i];
            var tied = n.TieOut && i == notes.Count - 1;
            output.Add(new NoteEvent(Part.Melody, note, 96, n.Start, n.Length, Release: !tied));
            if (tied) heldMelody = note;
        }
        return output;
    }

    /// <summary>피치 클래스들을 G3(55)~E5(76) 안의 밀집 화음으로 쌓되, 앞 화음에서 가장 적게 움직이는 자리를 고른다</summary>
    internal static List<int> Voice(List<int> pitchClasses, List<int> previous)
    {
        var pcs = new List<int>();
        foreach (var pc in pitchClasses) if (!pcs.Contains(pc)) pcs.Add(pc);
        if (pcs.Count > 4) pcs.RemoveAt(2); // 9화음 등은 5음을 뺌
        List<int> best = []; var bestScore = int.MaxValue;
        for (var inversion = 0; inversion < pcs.Count; inversion++)
        {
            var order = pcs.Skip(inversion).Concat(pcs.Take(inversion)).ToList();
            for (var low = 55; low <= 66; low++)
            {
                if (low % 12 != order[0]) continue;
                var notes = new List<int> { low };
                foreach (var pc in order.Skip(1))
                {
                    var n = notes[^1] + 1;
                    while (n % 12 != pc) n++;
                    notes.Add(n);
                }
                if (notes[^1] > 76) continue;
                var score = previous.Count == 0
                    ? Math.Abs(notes.Sum() / notes.Count - 64)
                    : notes.Sum(n => previous.Min(p => Math.Abs(p - n))) + previous.Sum(p => notes.Min(n => Math.Abs(n - p)));
                if (score < bestScore) { best = notes; bestScore = score; }
            }
        }
        // 9·13화음 등은 적힌 순서대로 쌓으면 음역을 넘을 수 있음 → 음 이름 순으로 촘촘히
        if (best.Count == 0 && !pcs.SequenceEqual(pcs.Order())) return Voice(pcs.Order().ToList(), previous);
        return best;
    }
}
