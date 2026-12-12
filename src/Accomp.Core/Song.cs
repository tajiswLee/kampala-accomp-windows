using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Kampala.Accomp.Core;

/// <summary>곡 파일(format 1, 마디 묶음 measures 또는 목록 셋). 형식 기준: Drive 프로젝트 폴더 score-to-song/SKILL.md. 맥 Song.swift와 같음</summary>
public sealed class Song
{
    public sealed record Section(string Name, int Start);
    /// <summary>길게 눌러 시작할 수 있는 지점. Bar = 앱의 마디 번호, Beat = 1부터(없으면 멜로디의 마지막 쉼표 다음 음이 든 박)</summary>
    public sealed record Cue(int Bar, int? Beat, string? Name);

    public int Format { get; init; }
    public string Title { get; init; } = "";
    public string? Subtitle { get; init; }
    public string? Source { get; init; }
    public string Key { get; init; } = "C";
    public double Tempo { get; set; }
    public int Transpose { get; set; }
    public List<Section> Sections { get; init; } = [];
    public List<string> Bars { get; init; } = [];
    public List<int[]> Order { get; init; } = [];
    public int[]? IntroBars { get; init; }
    public bool? IntroOn { get; set; }
    public List<string>? Melody { get; init; }
    public bool? MelodyOn { get; set; }
    /// <summary>마디마다 악보 그림 속 칸 [x0, y0, x1, y1] (그림 크기 대비 0~1). 하나라도 없으면 null</summary>
    public List<double[]>? BarBoxes { get; init; }
    public List<Cue>? Cues { get; init; }

    public sealed class FileError(string message) : Exception(message);

    public static Song Load(string path) => Parse(File.ReadAllText(path, Encoding.UTF8));

    /// <summary>곡 파일 읽기. 마디 묶음(measures: n·bar·melody·box)과 목록 셋(bars·melody·barBoxes)을 모두 받는다</summary>
    public static Song Parse(string json)
    {
        var o = JsonNode.Parse(json)?.AsObject() ?? throw new FileError("곡 파일이 JSON 객체가 아닙니다.");
        List<string> bars;
        List<string>? melody;
        List<double[]>? boxes;
        if (o["measures"] is JsonArray measures)
        {
            for (var i = 0; i < measures.Count; i++)
            {
                var n = measures[i]?["n"];
                if (n is null || n.GetValueKind() != System.Text.Json.JsonValueKind.Number || n.GetValue<double>() != i + 1)
                    throw new FileError($"곡 파일 measures의 {i + 1}번째 마디 번호(n)가 {i + 1}가 아니라 {(n is null ? "없음" : n.ToJsonString())}입니다. n은 1부터 빠짐없이 차례대로 적어야 합니다.");
            }
            bars = measures.Select(m => Str(m?["bar"]) ?? "").ToList();
            var mel = measures.Select(m => Str(m?["melody"]) ?? "").ToList();
            melody = mel.Any(s => s.Length > 0) ? mel : null;                       // 전부 비면 멜로디 없는 곡
            var bx = measures.Select(m => m?["box"] is JsonArray a ? Doubles(a) : null).ToList();
            boxes = bx.All(b => b is not null) ? bx.Select(b => b!).ToList() : null;  // 하나라도 없으면 마디 칸 목록
        }
        else
        {
            bars = (o["bars"] as JsonArray ?? throw new FileError("곡 파일에 bars(또는 measures)가 없습니다."))
                .Select(x => Str(x) ?? "").ToList();
            melody = (o["melody"] as JsonArray)?.Select(x => Str(x) ?? "").ToList();
            boxes = (o["barBoxes"] as JsonArray)?.Select(x => Doubles((JsonArray)x!)).ToList();
        }
        return new Song
        {
            Format = Int(o["format"]) ?? 1,
            Title = Str(o["title"]) ?? "",
            Subtitle = Str(o["subtitle"]),
            Source = Str(o["source"]),
            Key = Str(o["key"]) ?? "C",
            Tempo = Num(o["tempo"]) ?? 72,
            Transpose = Int(o["transpose"]) ?? 0,
            Sections = (o["sections"] as JsonArray ?? []).Select(s => new Section(Str(s?["name"]) ?? "", Int(s?["start"]) ?? 1)).ToList(),
            Bars = bars,
            Order = (o["order"] as JsonArray ?? []).Select(r => ((JsonArray)r!).Select(x => Int(x) ?? 0).ToArray()).ToList(),
            IntroBars = (o["introBars"] as JsonArray)?.Select(x => Int(x) ?? 0).ToArray(),
            IntroOn = Bool(o["introOn"]),
            Melody = melody,
            MelodyOn = Bool(o["melodyOn"]),
            BarBoxes = boxes,
            Cues = (o["cues"] as JsonArray)?.Select(c => new Cue(Int(c?["bar"]) ?? 1, Int(c?["beat"]), Str(c?["name"]))).ToList(),
        };
    }

    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static double? Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
    static int? Int(JsonNode? n) => Num(n) is double d ? (int)d : null;
    static bool? Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
    static double[] Doubles(JsonArray a) => a.Select(x => Num(x) ?? 0).ToArray();

    /// <summary>사용자가 바꾼 템포·조옮김·멜로디·인트로 켜기만 파일에 다시 쓴다(사람이 쓴 파일 모양 유지). 맥과 같음</summary>
    public static void SaveSettings(double tempo, int transpose, bool melodyOn, bool introOn, string path)
    {
        var text = File.ReadAllText(path, Encoding.UTF8);
        foreach (var (key, value) in new[] {
            ("tempo", ((int)Math.Round(tempo, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture)),
            ("transpose", transpose.ToString(CultureInfo.InvariantCulture)),
            ("melodyOn", melodyOn ? "true" : "false"), ("introOn", introOn ? "true" : "false") })
            text = Regex.Replace(text, $"\"{key}\"\\s*:\\s*(-?[0-9.]+|true|false)", $"\"{key}\": {value}");
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    public Cue? CueAt(int bar) => Cues?.FirstOrDefault(c => c.Bar == bar);

    /// <summary>시작 지점의 시작 박(0부터). Beat가 있으면 그대로, 없으면 멜로디의 마지막 쉼표 다음 음이 든 박</summary>
    public int StartBeat(Cue cue)
    {
        var beats = Bar(cue.Bar).Beats;
        if (cue.Beat is int b) return Math.Min(Math.Max(b - 1, 0), beats - 1);
        if (Melody is null || cue.Bar > Melody.Count) return 0;
        double pos = 0; double? afterRest = null; var sawRest = false;
        foreach (var token in Melody[cue.Bar - 1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (MelodyNote.ParseToken(token) is not var (pitch, len, _)) continue;
            if (pitch is null) { sawRest = true; afterRest = null; }
            else if (sawRest && afterRest is null) afterRest = pos;
            pos += len;
        }
        return Math.Min((int)Math.Floor(afterRest ?? 0), beats - 1);
    }

    /// <summary>시작 지점에서 건너뛸 박 수: from 박에서 멜로디가 쉬고 있으면 다음 음까지의 길이</summary>
    public double LeadingRest(int number, double from)
    {
        var notes = MelodyNotes(number);
        if (notes.Any(n => n.Start <= from + 1e-9 && from < n.End - 1e-9)) return 0;
        var next = notes.FirstOrDefault(n => n.Start >= from - 1e-9);
        return next is null ? 0 : next.Start - from;
    }

    /// <summary>마지막 음이 끝난 뒤 마디 끝까지의 쉼표(박). 음이 없으면 0</summary>
    public double TrailingRest(int number)
    {
        var notes = MelodyNotes(number);
        return notes.Count == 0 ? 0 : Math.Max(0, Bar(number).Beats - notes[^1].End);
    }

    public Bar Bar(int number) => new(Bars[number - 1]);

    /// <summary>마디의 멜로디 음들. 마디 안의 붙임줄은 합치고, 마지막 음이 다음 마디로 이어지면 TieOut</summary>
    public List<MelodyNote> MelodyNotes(int number)
    {
        var output = new List<MelodyNote>();
        if (Melody is null || number > Melody.Count) return output;
        double pos = 0; var tiePending = false;
        foreach (var token in Melody[number - 1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (MelodyNote.ParseToken(token) is not var (pitch, beats, tie)) continue;
            if (pitch is int p)
            {
                if (tiePending && output.Count > 0 && output[^1].Pitch == p && output[^1].End == pos)
                    output[^1] = output[^1] with { Length = output[^1].Length + beats };
                else
                    output.Add(new MelodyNote(p, pos, beats));
                output[^1] = output[^1] with { TieOut = tie };
            }
            tiePending = tie;
            pos += beats;
        }
        return output;
    }

    /// <summary>기본 연주 순서를 마디 번호 목록으로 펼친다</summary>
    public List<int> PlayOrder => Order.SelectMany(r => Enumerable.Range(r[0], r[1] - r[0] + 1)).ToList();

    public string SectionName(int bar) => Sections.LastOrDefault(s => s.Start <= bar)?.Name ?? "";
}

/// <summary>멜로디 음 하나(쉼표 제외). 시간은 마디 안의 박 단위</summary>
public sealed record MelodyNote(int Pitch, double Start, double Length, bool TieOut = false)
{
    public double End => Start + Length;

    /// <summary>"C#4:8.~" → (61, 0.75, true), "r:4" → (null, 1, false)</summary>
    public static (int? pitch, double beats, bool tie)? ParseToken(string token)
    {
        var parts = token.Split(':', 2);
        if (parts.Length != 2) return null;
        var dur = parts[1];
        var tie = dur.EndsWith('~'); if (tie) dur = dur[..^1];
        var triplet = dur.EndsWith('t'); if (triplet) dur = dur[..^1];
        var dotted = dur.EndsWith('.'); if (dotted) dur = dur[..^1];
        if (!double.TryParse(dur, NumberStyles.Float, CultureInfo.InvariantCulture, out var den) || den <= 0) return null;
        var beats = 4 / den * (dotted ? 1.5 : 1) * (triplet ? 2.0 / 3 : 1);
        if (parts[0] == "r") return (null, beats, tie);
        var name = parts[0];
        if (name.Length < 2 || !char.IsAsciiDigit(name[^1])) return null;
        var octave = name[^1] - '0';
        if (Chord.Note(name[..^1]) is not var (pc, rest) || rest.Length != 0) return null;
        return ((octave + 1) * 12 + pc, beats, tie);
    }
}

/// <summary>마디 하나: 박 수와 코드 구간 목록. "A . E/G# F#m7" → 4박, [A 0~2, E/G# 2~3, F#m7 3~4]</summary>
public sealed class Bar
{
    public sealed record Segment(int StartBeat, int Beats, Chord Chord);

    public int Beats { get; }
    public List<Segment> Segments { get; } = [];

    public Bar(string text)
    {
        var cells = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Beats = cells.Length;
        var starts = new List<(int start, Chord chord)>();
        for (var i = 0; i < cells.Length; i++)
            if (cells[i] != "." && Chord.Parse(cells[i]) is { } c) starts.Add((i, c));
        for (var i = 0; i < starts.Count; i++)
        {
            var end = i + 1 < starts.Count ? starts[i + 1].start : Beats;
            Segments.Add(new Segment(starts[i].start, end - starts[i].start, starts[i].chord));
        }
    }
}
