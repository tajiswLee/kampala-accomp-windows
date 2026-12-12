namespace Kampala.Accomp.Core;

/// <summary>코드 기호 하나. 음 높이는 피치 클래스(C=0 … B=11). 맥 Chord.swift와 같음</summary>
public sealed record Chord(string Name, int Root, int Bass, IReadOnlyList<int> Intervals)
{
    public static Chord? Parse(string name)
    {
        var parts = name.Split('/', 2);
        if (Note(parts[0]) is not var (root, rest)) return null;
        var bass = root;
        if (parts.Length == 2)
        {
            if (Note(parts[1]) is not var (b, tail) || tail.Length != 0) return null;
            bass = b;
        }
        return new Chord(name, root, bass, IntervalsOf(rest));
    }

    /// <summary>앞의 음 이름(C, C#, Bb …)을 피치 클래스로, 나머지 글자와 함께</summary>
    internal static (int pc, string rest)? Note(string s)
    {
        if (s.Length == 0) return null;
        int pc = s[0] switch { 'C' => 0, 'D' => 2, 'E' => 4, 'F' => 5, 'G' => 7, 'A' => 9, 'B' => 11, _ => -1 };
        if (pc < 0) return null;
        var rest = s[1..];
        if (rest.StartsWith('#')) { pc += 1; rest = rest[1..]; }
        else if (rest.StartsWith('b')) { pc -= 1; rest = rest[1..]; }
        return ((pc + 12) % 12, rest);
    }

    internal static List<int> IntervalsOf(string q)
    {
        var isMaj = q.StartsWith("maj");
        int third = 4, fifth = 7;
        if (q.StartsWith('m') && !isMaj) third = 3;
        if (q.Contains("dim")) { third = 3; fifth = 6; }
        if (q.Contains("aug") || q.Contains('+')) fifth = 8;
        if (q.Contains("b5")) fifth = 6;
        if (q.Contains("sus4")) third = 5; else if (q.Contains("sus2")) third = 2;
        var tones = new List<int> { 0, third, fifth };
        if (q.Contains("maj7") || q.Contains("maj9")) tones.Add(11);
        else if (q.Contains("dim7")) tones.Add(9);
        else if (q.Contains('7') || (q.Contains('9') && !q.Contains("add"))) tones.Add(10);
        else if (q.Contains('6')) tones.Add(9);
        if (q.Contains('9')) tones.Add(14);
        return tones;
    }
}
