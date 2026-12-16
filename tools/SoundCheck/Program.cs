// 소리 확인: 실제 재생기(Player)로 곡을 틀고 0.5초마다 마디·악기 크기, 끝에 시간 오차·끊김을 적는다.
// 결과는 화면과 exe 옆 soundcheck-log.txt에 같이 씀.
// 사용(윈도우): SoundCheck.exe [곡.json] [초=20] [음원폴더]     곡을 안 주면(또는 "") exe에 든 「주님의 선하심」
//   --offline : 맥 등에서 장치 없이 같은 속도로 렌더만(재생기 동작 확인용)
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Kampala.Accomp.Audio;
using Kampala.Accomp.Core;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = Encoding.UTF8;
var offline = args.Contains("--offline");
var pianoArg = args.FirstOrDefault(a => a.StartsWith("--piano="))?["--piano=".Length..]; // 건반 음원 이름 앞부분(비교용), 예: --piano=YDP
var rest = args.Where(a => !a.StartsWith("--")).ToArray();
var log = new StringBuilder();
void Say(string s) { Console.WriteLine(s); log.AppendLine(s); }
var logPath = Path.Combine(AppContext.BaseDirectory, "soundcheck-log.txt");

try
{
    Song song;
    if (rest.Length > 0 && rest[0] != "") song = Song.Load(rest[0]);
    else
    {
        using var s = typeof(PacedOutput).Assembly.GetManifestResourceStream("sample-song.json")!;
        song = Song.Parse(new StreamReader(s, Encoding.UTF8).ReadToEnd());
    }
    var seconds = rest.Length > 1 ? double.Parse(rest[1]) : 20;
    var bank = new SoundBank();
    if (rest.Length > 2) bank.Folder = rest[2];

    Say($"kampala 소리 확인 {DateTime.Now:yyyy-MM-dd HH:mm:ss}  OS {Environment.OSVersion}  {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
    Say($"곡: {song.Title}  템포 {song.Tempo}  {seconds}초  음원 폴더: {bank.Folder} ({(Directory.Exists(bank.Folder) ? "있음" : "없음 → 기본 음원")})");

    IAudioOutput output;
    if (offline) output = new PacedOutput(48000);
    else if (OperatingSystem.IsWindows())
    {
        var w = new WasapiOutput();
        Say($"장치: {w.DeviceName}  {w.SampleRate}Hz {(w.LastError is null ? "" : "오류: " + w.LastError)}");
        output = w;
    }
    else throw new PlatformNotSupportedException("윈도우가 아니면 --offline으로");

    // 렌더 호출 간격(끊김 확인): 오디오 스레드가 늦게 부르면 소리가 끊긴다
    var watch = Stopwatch.StartNew();
    double lastCall = -1, maxGap = 0, renderMs = 0, renderSum = 0, playAt = 0; long calls = 0;
    var slow = new List<string>(50); // 느린 렌더(재생 시작 기준 시각)
    var counted = new CountingOutput(output, (frames, ms) =>
    {
        var t = watch.Elapsed.TotalMilliseconds;
        if (lastCall >= 0) maxGap = Math.Max(maxGap, t - lastCall);
        lastCall = t; calls++; renderSum += ms; renderMs = Math.Max(renderMs, ms);
        if (ms > 10 && slow.Count < 50) slow.Add($"{(t - playAt) / 1000:0.00}초 {ms:0}ms");
    });

    var load = Stopwatch.StartNew();
    using var player = new Player(counted, bank, pianoArg is null ? null : new Dictionary<Part, SoundChoice> { [Part.Piano] = Sounds.Pianos.First(c => c.Name.StartsWith(pianoArg)) });
    Say($"음원 준비 {load.ElapsedMilliseconds}ms: " + string.Join(", ", Enum.GetValues<Part>().Select(p => $"{p}={player.SoundOf(p).Name}")));
    player.Load(song);
    player.MelodyOn = true;
    Thread.Sleep(300);
    maxGap = 0;
    playAt = watch.Elapsed.TotalMilliseconds;
    player.Play();
    var t0 = watch.Elapsed.TotalSeconds;
    var f0 = player.Engine.Frame;
    player.Engine.TakePeaks();
    while (watch.Elapsed.TotalSeconds - t0 < seconds && (player.IsPlaying || watch.Elapsed.TotalSeconds - t0 < 1))
    {
        Thread.Sleep(500);
        var pk = player.Engine.TakePeaks();
        var state = player.IsCountingIn ? "카운트인" : player.IsEnding ? "엔딩" : player.CurrentBar is int b ? $"{b}마디 {song.SectionName(b)}" : "-";
        Say($"{watch.Elapsed.TotalSeconds - t0,6:0.0}s  {state,-12} 피아노 {pk[0]:0.000} 베이스 {pk[1]:0.000} 패드 {pk[2]:0.000} 멜로디 {pk[3]:0.000} 드럼 {pk[4]:0.000} | 전체 {pk[5]:0.000}");
    }
    var wall = watch.Elapsed.TotalSeconds - t0;
    var engineSec = (player.Engine.Frame - f0) / (double)player.Engine.SampleRate;
    player.Stop();
    Say($"시간: 실제 {wall:0.000}초, 엔진 {engineSec:0.000}초 → 오차 {(engineSec - wall) / wall * 100:+0.00;-0.00}% (버퍼만큼 엔진이 앞섬)");
    Say($"렌더 {calls}번, 호출 간격 최대 {maxGap:0.0}ms, 한 번 렌더 최대 {renderMs:0.00}ms, 평균 {renderSum / calls:0.00}ms. 10ms 넘은 렌더 {slow.Count}번: {string.Join(", ", slow)}");
    Say(maxGap < 100 ? "끊김 의심 없음" : "호출 간격이 100ms를 넘음: 끊김 가능");
}
catch (Exception e)
{
    Say("오류: " + e);
}
finally
{
    try { File.WriteAllText(logPath, log.ToString(), new UTF8Encoding(true)); Console.WriteLine("기록: " + logPath); } catch { }
}

/// <summary>장치 없이 실제 속도로 10ms씩 렌더(맥에서 재생기 확인용)</summary>
sealed class PacedOutput(int rate) : IAudioOutput
{
    public int SampleRate => rate;
    volatile bool stop;
    public void Start(RenderCallback render) => new Thread(() =>
    {
        var buf = new float[2 * rate / 100];
        var sw = Stopwatch.StartNew();
        long done = 0;
        while (!stop)
        {
            var due = (long)(sw.Elapsed.TotalSeconds * rate) + rate / 25; // 40ms 앞까지
            while (done < due) { render(buf, rate / 100); done += rate / 100; }
            Thread.Sleep(5);
        }
    }) { IsBackground = true }.Start();
    public void Dispose() => stop = true;
}

/// <summary>렌더 호출마다 걸린 시간을 알려 주는 감싸기</summary>
sealed class CountingOutput(IAudioOutput inner, Action<int, double> onRender) : IAudioOutput
{
    public int SampleRate => inner.SampleRate;
    public void Start(RenderCallback render) => inner.Start((buf, frames) =>
    {
        var t = Stopwatch.GetTimestamp();
        render(buf, frames);
        onRender(frames, Stopwatch.GetElapsedTime(t).TotalMilliseconds);
    });
    public void Dispose() => inner.Dispose();
}
