// 악기 크기 측정·맞추기(오프라인, 소리 안 남). 안드로이드 tools/measure/calibrate.py와 같은 방식:
// 「주님의 선하심」 풀 반주·멜로디 켬·카운트인 끔, 앞 12.5초, 0.5초마다 악기별 최대값(gain 곱한 원음), 첫 구간을 뺀 평균.
// 기준(맥 앱 기본값 측정 11/28): 피아노 0.31 베이스 0.35 패드 0.09 멜로디 0.23 드럼 0.29
//
// 사용:
//   dotnet run --project tools/Calibrate -c Release -- check <곡.json> <음원폴더> [출력.wav]   기본 악기로 재기
//   dotnet run --project tools/Calibrate -c Release -- calibrate <곡.json> <음원폴더>          메뉴마다 재서 src/Accomp.Core/Gains.cs에 씀
using System.Globalization;
using System.Text;
using Kampala.Accomp.Audio;
using Kampala.Accomp.Core;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
var mode = args[0];
var song = Song.Load(args[1]);
var bank = new SoundBank { Folder = args[2] };
const int Rate = 48000;
const double Seconds = 12.5;
Part[] parts = [Part.Piano, Part.Bass, Part.Pad, Part.Melody, Part.Drums];
var target = new Dictionary<Part, double> { [Part.Piano] = 0.31, [Part.Bass] = 0.35, [Part.Pad] = 0.09, [Part.Melody] = 0.23, [Part.Drums] = 0.29 };

// 사건: 시작 0, 카운트인 끔, 풀 반주, 멜로디 켬, 흔들기는 고정 씨앗
var sched = new Scheduler(song, Rate, 0, countIn: false, dynamics: Dynamics.Full, melodyOn: true, random: new Random(1));
var events = sched.Due(Seconds * Rate);

(Dictionary<Part, double> level, double total) Measure(Dictionary<Part, SoundChoice> choice, string? wav = null)
{
    var e = new Engine(Rate, bank.Font, offline: true);
    foreach (var p in parts) { var c = choice[p]; e.Select(p, bank.PathOf(c.File), c.Program, c.Percussion, c.GainDb, c.Off); }
    foreach (var ev in events) e.Push(ev);
    int win = Rate / 2, wins = (int)(Seconds * 2);
    var buf = new float[2 * win];
    var sum = parts.ToDictionary(p => p, _ => 0.0);
    double maxTotal = 0;
    var rows = 0;
    using var w = wav is null ? null : new BinaryWriter(File.Create(wav));
    if (w is not null) WavHeader(w, wins * win);
    for (var i = 0; i < wins; i++)
    {
        for (var k = 0; k < win; k += 240) e.Render(buf.AsSpan(2 * k, 480), 240); // 5ms씩
        if (w is not null) foreach (var x in buf) w.Write(x);
        var pk = e.TakePeaks();
        maxTotal = Math.Max(maxTotal, pk[Engine.Parts]);
        if (i == 0) continue; // 첫 구간 뺌
        rows++;
        foreach (var p in parts) sum[p] += pk[(int)p];
    }
    return (parts.ToDictionary(p => p, p => sum[p] / rows), maxTotal);
}

static void WavHeader(BinaryWriter w, int frames)
{
    int n = frames * 2 * 4;
    w.Write("RIFF"u8); w.Write(36 + n); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)3); w.Write((short)2);
    w.Write(Rate); w.Write(Rate * 8); w.Write((short)8); w.Write((short)32); w.Write("data"u8); w.Write(n);
}

string Line((Dictionary<Part, double> level, double total) m) =>
    string.Join(" ", parts.Select(p => $"{p.ToString().ToLowerInvariant()} {m.level[p]:0.000}")) + $" | 전체 최대 {m.total:0.000}";

var defaults = parts.ToDictionary(p => p, p => Sounds.Default(p));

if (mode == "dump") // 안드로이드 tools/measure용 사건 파일(프레임 채널 상태 d1 d2)
{
    File.WriteAllLines(args[3], events.Select(e => $"{e.Frame:0.###} {e.Channel} {e.Status} {e.Data1} {e.Data2}"));
    return;
}

if (mode == "check")
{
    var m = Measure(defaults, args.Length > 3 ? args[3] : null);
    Console.WriteLine("기본 악기: " + string.Join(", ", parts.Select(p => $"{p}={defaults[p].Name}")));
    Console.WriteLine("측정: " + Line(m));
    Console.WriteLine("기준: " + string.Join(" ", parts.Select(p => $"{p.ToString().ToLowerInvariant()} {target[p]:0.000}")));
    Console.WriteLine("차이(dB): " + string.Join(" ", parts.Select(p => $"{p.ToString().ToLowerInvariant()} {20 * Math.Log10(m.level[p] / target[p]):+0.0;-0.0}")));
    return;
}

// calibrate: 메뉴마다 그 악기만 바꾸고 나머지는 기본, 모든 악기 0dB로 잰 뒤 기준과의 차이를 크기로
var gains = new Dictionary<Part, double[]>();
foreach (var p in parts)
{
    var menu = Sounds.Menu(p);
    gains[p] = new double[menu.Count];
    for (var i = 0; i < menu.Count; i++)
    {
        if (menu[i].Off) continue;
        if (!bank.Available(menu[i])) { Console.WriteLine($"{p,-6} {menu[i].Name,-24} 파일 없음 → 0 dB"); continue; }
        var choice = parts.ToDictionary(q => q, q => (q == p ? menu[i] : defaults[q]) with { GainDb = 0 });
        var level = Measure(choice).level[p];
        gains[p][i] = level > 0 ? Math.Round(20 * Math.Log10(target[p] / level), 1) : 0;
        Console.WriteLine($"{p,-6} {menu[i].Name,-24} 0dB에서 {level:0.000} → {gains[p][i]:+0.0;-0.0} dB");
    }
}

// 확인: 맞춘 값으로 다시 재서 기준과 차이
double worst = 0;
SoundChoice With(Part q, int i) => Sounds.Menu(q)[i] with { GainDb = (float)gains[q][i] };
foreach (var p in parts)
{
    var menu = Sounds.Menu(p);
    for (var i = 0; i < menu.Count; i++)
    {
        if (menu[i].Off || !bank.Available(menu[i])) continue;
        var choice = parts.ToDictionary(q => q, q => q == p ? With(q, i) : With(q, Sounds.DefaultIndex(q)));
        var level = Measure(choice).level[p];
        worst = Math.Max(worst, Math.Abs(20 * Math.Log10(level / target[p])));
    }
}
var final = Measure(parts.ToDictionary(q => q, q => With(q, Sounds.DefaultIndex(q))));
Console.WriteLine("기본값 확인: " + Line(final));
Console.WriteLine($"맞춘 뒤 기준과 가장 큰 차이 {worst:0.00} dB");

var root = AppContext.BaseDirectory;
while (!File.Exists(Path.Combine(root, "Kampala.slnx"))) root = Path.GetDirectoryName(root)!;
var path = Path.Combine(root, "src/Accomp.Core/Gains.cs");
var sb = new StringBuilder();
sb.AppendLine("namespace Kampala.Accomp.Core;\n");
sb.AppendLine("// 악기 메뉴별 크기(dB). tools/Calibrate가 재서 쓴 값(손으로 고치지 말 것). 순서는 Sounds의 각 목록");
sb.AppendLine($"// 측정 {DateTime.Now:yyyy-MM-dd}: 기본값 {Line(final)}, 맞춘 뒤 기준과 가장 큰 차이 {worst:0.00} dB");
sb.AppendLine("internal static class Gains\n{");
foreach (var (name, p) in new[] { ("Piano", Part.Piano), ("Pad", Part.Pad), ("Lead", Part.Melody), ("Bass", Part.Bass), ("Drums", Part.Drums) })
    sb.AppendLine($"    public static readonly float[] {name} = [{string.Join(", ", gains[p].Select(x => $"{x:0.0}f"))}];");
sb.AppendLine("}");
File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
Console.WriteLine("썼음: " + path);
