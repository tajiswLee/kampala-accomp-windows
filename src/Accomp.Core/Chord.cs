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

    /// <summary>코드 종류 → 근음 기준 간격. 괄호는 무시: "7(b9)" = "7b9". 큰 M은 maj: "M7" = "maj7"</summary>
    internal static List<int> IntervalsOf(string q)
    {
        var s = new string(q.Where(ch => !"() ,".Contains(ch)).ToArray()).Replace("maj", "M").Replace("min", "m");
        if (s == "5") return [0, 7];
        bool Has(string x) => s.Contains(x, StringComparison.Ordinal);
        var dim = Has("dim");
        s = s.Replace("dim", "o").Replace("aug", "+");
        int third = 4, fifth = 7;
        if (s.StartsWith('m') || s.StartsWith('-') || dim) third = 3;
        if (dim || Has("b5")) fifth = 6;
        if (Has("+") || Has("#5")) fifth = 8;
        if (Has("sus2")) third = 2; else if (Has("sus")) third = 5;
        var tones = new List<int> { 0, third, fifth };
        // 7음. 9·11·13은 add가 없으면 7음을 품음
        bool has6 = Has("6"), high = Has("9") || Has("11") || Has("13");
        if (Has("M7") || Has("M9") || Has("M11") || Has("M13")) tones.Add(11);
        else if (Has("o7")) tones.Add(9);
        else if (Has("7") || (high && !Has("add") && !has6)) tones.Add(10);
        else if (has6) tones.Add(9);
        // 덧붙는 음
        if (Has("b9")) tones.Add(13); else if (Has("#9")) tones.Add(15); else if (Has("9")) tones.Add(14);
        else if (Has("2") && !Has("sus2")) tones.Add(14); // C2 = Cadd2
        if (Has("#11")) tones.Add(18); else if (Has("11") || s == "4" || Has("add4")) tones.Add(17);
        if (Has("b13")) tones.Add(20); else if (Has("13")) tones.Add(21);
        return tones;
    }

    /// <summary>오른손이 잡을 음(넷까지). 음이 많으면 5음, 그다음 근음(왼손·베이스가 침)을 뺌. 바뀐 5음(b5·#5)은 남김</summary>
    public List<int> HandIntervals
    {
        get
        {
            var t = Intervals.ToList();
            if (t.Count > 4) t.Remove(7);
            if (t.Count > 4) t.RemoveAt(0);
            return t;
        }
    }
}
