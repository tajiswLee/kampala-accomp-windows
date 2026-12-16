using System.Collections.Concurrent;
using Kampala.Accomp.Core;
using MeltySynth;

namespace Kampala.Accomp.Audio;

/// <summary>
/// 소리 엔진: 악기마다 합성기 하나(sf2는 MeltySynth, sfz는 sfizz)(피아노·베이스·패드·멜로디·드럼) + 카운트인.
/// 안드로이드 engine.c와 같은 소리 경로: 악기 크기(gain) → 원음 72% + 잔향 → 피크 리미터(1.0) → 카운트인 더함 → 전체 0.8.
/// Push는 재생기 스레드에서, Render는 오디오 스레드에서 부른다. 시각은 렌더한 샘플 수(Frame) 기준.
/// </summary>
public sealed class Engine
{
    public const int Parts = 5;
    const float Master = 0.8f;  // 맥 mainMixer outputVolume
    const float Dry = 0.72f;    // 맥 AVAudioUnitReverb wetDryMix 28 → 원음 72%
    // 잔향 배율: 안드로이드 엔진(FluidSynth 잔향)과 같은 사건을 렌더해 전체 크기(RMS)가 같아지게 맞춤(12/12: 안드로이드 0.1295, 여기 0.67에서 0.130)
    const float Wet = 0.67f;
    const float Limit = 1.0f;   // 맥 피크 리미터: 1.0을 넘는 순간만 누름
    const int Block = 256;

    public int SampleRate { get; }
    readonly Func<string?, SoundFont> fonts;
    readonly IVoice?[] synths = new IVoice?[Parts];
    readonly float[] gain = new float[Parts];
    readonly float[] volume = [1, 1, 1, 1, 1];
    readonly IVoice click;
    readonly bool offline;
    readonly Reverb reverb;
    float lim = 1, limRelease;

    readonly ConcurrentQueue<Scheduler.Event> queue = new();
    long pushed, applied, silenceUpto = -1;
    long frame;
    readonly float[] peaks = new float[Parts + 1];
    readonly object peakLock = new();

    readonly float[][] partL = new float[Parts][], partR = new float[Parts][];
    readonly float[] clickL = new float[Block], clickR = new float[Block];
    readonly IVoice?[] active = new IVoice?[Parts]; // 오디오 스레드 전용(블록마다 새로 만들지 않음)

    /// <param name="fonts">파일 경로(null이면 기본 GeneralUser)로 SoundFont를 주는 함수(같은 파일은 한 번만 읽도록 캐시는 호출자가)</param>
    /// <param name="offline">장치 없이 실제 속도보다 빨리 렌더할 때(크기 측정)</param>
    public Engine(int sampleRate, Func<string?, SoundFont> fonts, bool offline = false)
    {
        this.offline = offline;
        SampleRate = sampleRate;
        this.fonts = fonts;
        for (var i = 0; i < Parts; i++) { partL[i] = new float[Block]; partR[i] = new float[Block]; }
        reverb = new Reverb(sampleRate);
        limRelease = 1 - MathF.Exp(-1f / (0.024f * sampleRate)); // 24ms에 걸쳐 돌아옴
        var c = NewSynth(fonts(null));
        c.ProcessMidiMessage(c.PercussionChannel, 0xC0, 0, 0);
        c.ProcessMidiMessage(c.PercussionChannel, 0xB0, 7, 127);
        click = new Sf2Voice(c, c.PercussionChannel);
        c.MasterVolume = 0.5f * MathF.Pow(10, -6f / 20); // 맥 click overallGain -6
    }

    Synthesizer NewSynth(SoundFont sf) =>
        new(sf, new SynthesizerSettings(SampleRate) { EnableReverbAndChorus = false, MaximumPolyphony = 128 });

    /// <summary>렌더한 샘플 수(지금 시각)</summary>
    public long Frame => Interlocked.Read(ref frame);

    /// <summary>악기 음원 고르기. path가 null이면 기본 음원, choice.Off면 그 악기를 끔. 음원을 읽는 동안은 이 스레드가 기다림(오디오는 계속)</summary>
    public void Select(Part part, string? path, int program, bool percussion, float gainDb, bool off = false)
    {
        var i = (int)part;
        if (off) { Volatile.Write(ref synths[i], null); return; }
        if (path is not null && path.EndsWith(".sfz", StringComparison.OrdinalIgnoreCase))
        {
            // 같은 파일이 이미 올라와 있으면 다시 읽지 않음
            var v = synths[i] is SfzVoice old && old.Path == path ? old : SfzVoice.Load(path, SampleRate, Block, offline);
            gain[i] = MathF.Pow(10, gainDb / 20);
            Volatile.Write(ref synths[i], v);
            return;
        }
        var s = NewSynth(fonts(path));
        var ch = percussion ? s.PercussionChannel : 0;
        s.ProcessMidiMessage(ch, 0xC0, program, 0);
        s.ProcessMidiMessage(ch, 0xB0, 7, 127);      // 크기는 gain으로(샘플 뒤에서 곱함)
        gain[i] = MathF.Pow(10, gainDb / 20);
        Volatile.Write(ref synths[i], new Sf2Voice(s, ch));
    }

    /// <summary>사용자 크기(0~1). 가이드 멜로디 크기 등, 바로 적용</summary>
    public void SetVolume(Part part, float scale) => Volatile.Write(ref volume[(int)part], scale);

    public void Push(Scheduler.Event e) { queue.Enqueue(e); Interlocked.Increment(ref pushed); }

    readonly ConcurrentQueue<Scheduler.Event> now = new();
    /// <summary>예약과 상관없이 다음 렌더에서 바로 적용(멜로디를 끌 때 울리던 음 끄기 등)</summary>
    public void SendNow(Scheduler.Event e) => now.Enqueue(e);

    /// <summary>울리는 음을 모두 끄고 지금까지 예약된 사건은 버림(이후 Push한 사건은 살림)</summary>
    public void Silence() => Interlocked.Exchange(ref silenceUpto, Interlocked.Read(ref pushed));

    /// <summary>악기별 최대값(gain 곱한 원음)과 전체 출력 최대값을 꺼내고 0으로</summary>
    public float[] TakePeaks()
    {
        lock (peakLock) { var p = (float[])peaks.Clone(); Array.Clear(peaks); return p; }
    }

    void Apply(Scheduler.Event v)
    {
        var s = v.Channel == Scheduler.ClickChannel ? click : Volatile.Read(ref synths[v.Channel]);
        if (s is null) return;
        switch (v.Status & 0xF0)
        {
            case 0x90 when v.Data2 > 0: s.NoteOn(v.Data1, v.Data2); break;
            case 0x90 or 0x80: s.NoteOff(v.Data1); break;
            case 0xB0: s.Control(v.Data1, v.Data2); break;
        }
    }

    /// <summary>frames 샘플을 out(L·R 번갈아)에 씀</summary>
    public void Render(Span<float> output, int frames)
    {
        var start = Interlocked.Read(ref frame);
        var upto = Interlocked.Exchange(ref silenceUpto, -1);
        if (upto >= 0)
        {
            while (applied < upto && queue.TryDequeue(out _)) applied++;
            foreach (var s in synths) s?.AllOff();
            click.AllOff();
        }
        while (now.TryDequeue(out var x)) Apply(x);
        var pos = 0;
        while (pos < frames)
        {
            // 지금 시각까지 온 사건을 적용
            double next = start + frames;
            while (queue.TryPeek(out var v))
            {
                if (v.Frame > start + pos) { next = v.Frame; break; }
                queue.TryDequeue(out _);
                applied++;
                Apply(v);
            }
            var until = (int)Math.Ceiling(next - start);
            if (until > frames) until = frames;
            if (until <= pos) until = pos + 1;
            if (until - pos > Block) until = pos + Block;
            SynthBlock(output.Slice(2 * pos, 2 * (until - pos)), until - pos);
            pos = until;
        }
        Interlocked.Exchange(ref frame, start + frames);
    }

    void SynthBlock(Span<float> output, int n)
    {
        Span<float> g = stackalloc float[Parts];
        Span<float> pk = stackalloc float[Parts];
        var active = this.active;
        for (var c = 0; c < Parts; c++)
        {
            active[c] = Volatile.Read(ref synths[c]);
            g[c] = gain[c] * Volatile.Read(ref volume[c]);
            if (active[c] is { } s) s.Render(partL[c].AsSpan(0, n), partR[c].AsSpan(0, n));
        }
        click.Render(clickL.AsSpan(0, n), clickR.AsSpan(0, n));
        float total = 0;
        for (var k = 0; k < n; k++)
        {
            float l = 0, r = 0;
            for (var c = 0; c < Parts; c++)
            {
                if (active[c] is null) continue;
                float dl = partL[c][k] * g[c], dr = partR[c][k] * g[c];
                var a = MathF.Max(MathF.Abs(dl), MathF.Abs(dr));
                if (a > pk[c]) pk[c] = a;
                l += dl; r += dr;
            }
            var (wl, wr) = reverb.Process(l, r);
            l = Dry * l + Wet * wl;
            r = Dry * r + Wet * wr;
            // 피크 리미터: 넘는 순간 바로 누르고 24ms에 걸쳐 돌아옴
            var peak = MathF.Max(MathF.Abs(l), MathF.Abs(r));
            var target = peak > Limit ? Limit / peak : 1f;
            if (target < lim) lim = target; else lim += (1f - lim) * limRelease;
            l = (l * lim + clickL[k]) * Master;
            r = (r * lim + clickR[k]) * Master;
            output[2 * k] = l; output[2 * k + 1] = r;
            var m = MathF.Max(MathF.Abs(l), MathF.Abs(r));
            if (m > total) total = m;
        }
        lock (peakLock)
        {
            for (var c = 0; c < Parts; c++) peaks[c] = MathF.Max(peaks[c], pk[c]);
            peaks[Parts] = MathF.Max(peaks[Parts], total);
        }
    }
}
