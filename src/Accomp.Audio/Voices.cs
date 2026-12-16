using System.Runtime.InteropServices;
using MeltySynth;

namespace Kampala.Accomp.Audio;

/// <summary>악기 하나의 소리(채널 하나). 모두 오디오 스레드에서 불림</summary>
interface IVoice
{
    void NoteOn(int key, int velocity);
    void NoteOff(int key);
    void Control(int number, int value);
    void AllOff();
    void Render(Span<float> left, Span<float> right);
}

/// <summary>sf2(MeltySynth)</summary>
sealed class Sf2Voice(Synthesizer synth, int channel) : IVoice
{
    public void NoteOn(int key, int velocity) => synth.NoteOn(channel, key, velocity);
    public void NoteOff(int key) => synth.NoteOff(channel, key);
    public void Control(int number, int value) => synth.ProcessMidiMessage(channel, 0xB0, number, value);
    public void AllOff() => synth.NoteOffAll(true);
    public void Render(Span<float> left, Span<float> right) => synth.Render(left, right);
}

/// <summary>
/// sfz(sfizz 1.2.3, 맥 앱과 같은 판). 큰 음원은 앞부분만 메모리에 두고 나머지는 치는 동안 sfizz가 디스크에서 읽는다.
/// 오디오 스레드가 쓰는 중일 수 있어 직접 Dispose하지 않고, 아무도 안 쓰게 되면 GC가 SafeHandle로 푼다
/// </summary>
sealed unsafe class SfzVoice : IVoice
{
    const long Pressure = 200_000_000; // GC가 sfizz 메모리(약 200MB)를 알고 바꾼 뒤 빨리 풀게

    sealed class Handle : SafeHandle
    {
        public Handle() : base(0, true) { SetHandle(sfizz_create_synth()); GC.AddMemoryPressure(Pressure); }
        public override bool IsInvalid => handle == 0;
        protected override bool ReleaseHandle() { sfizz_free(handle); GC.RemoveMemoryPressure(Pressure); return true; }
    }

    readonly Handle synth = new();
    public string Path { get; }

    SfzVoice(string path) => Path = path;

    /// <param name="offline">실제 속도보다 빨리 렌더할 때(크기 측정): 디스크에서 다 읽을 때까지 기다림</param>
    /// <exception cref="InvalidDataException">읽지 못함</exception>
    public static SfzVoice Load(string path, int rate, int maxBlock, bool offline)
    {
        var v = new SfzVoice(path);
        sfizz_set_sample_rate(v.synth, rate);
        sfizz_set_samples_per_block(v.synth, maxBlock);
        sfizz_set_num_voices(v.synth, 128);
        if (offline) sfizz_enable_freewheeling(v.synth);
        bool ok;
        try { ok = sfizz_load_file(v.synth, path) && sfizz_get_num_preloaded_samples(v.synth) > 0; }
        catch (SEHException) { ok = false; } // 경로를 못 푸는 등 C++ 예외
        if (!ok)
        {
            v.synth.Dispose();
            throw new InvalidDataException($"sfz 음원을 읽지 못했습니다: {path}");
        }
        v.WarmUp(maxBlock);
        return v;
    }

    /// <summary>모든 호출과 소리 길을 여기서 한 번 써 봄. 첫 호출 준비(JIT 등)가 오디오 스레드에서 일어나 끊기지 않게</summary>
    void WarmUp(int block)
    {
        float[] l = new float[block], r = new float[block];
        Control(64, 0);
        for (var key = 36; key <= 84; key += 4) NoteOn(key, 80);
        for (var i = 0; i < 40; i++) Render(l, r);
        for (var key = 36; key <= 84; key += 4) NoteOff(key);
        for (var i = 0; i < 10; i++) Render(l, r);
        AllOff();
        Render(l, r);
    }

    public void NoteOn(int key, int velocity) => sfizz_send_note_on(synth, 0, key, velocity);
    public void NoteOff(int key) => sfizz_send_note_off(synth, 0, key, 0);
    public void Control(int number, int value) => sfizz_send_cc(synth, 0, number, value);
    public void AllOff() => sfizz_all_sound_off(synth);
    public void Render(Span<float> left, Span<float> right)
    {
        left.Clear(); right.Clear();
        fixed (float* l = left, r = right)
        {
            var ch = stackalloc float*[2] { l, r };
            sfizz_render_block(synth, ch, 2, left.Length);
        }
    }

    const string Lib = "sfizz";
    [DllImport(Lib)] static extern nint sfizz_create_synth();
    [DllImport(Lib)] static extern void sfizz_free(nint s);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.I1)] static extern bool sfizz_load_file(Handle s, [MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport(Lib)] static extern nuint sfizz_get_num_preloaded_samples(Handle s);
    [DllImport(Lib)] static extern void sfizz_set_sample_rate(Handle s, float rate);
    [DllImport(Lib)] static extern void sfizz_set_samples_per_block(Handle s, int n);
    [DllImport(Lib)] static extern void sfizz_set_num_voices(Handle s, int n);
    [DllImport(Lib)] static extern void sfizz_enable_freewheeling(Handle s);
    [DllImport(Lib)] static extern void sfizz_send_note_on(Handle s, int delay, int key, int velocity);
    [DllImport(Lib)] static extern void sfizz_send_note_off(Handle s, int delay, int key, int velocity);
    [DllImport(Lib)] static extern void sfizz_send_cc(Handle s, int delay, int number, int value);
    [DllImport(Lib)] static extern void sfizz_all_sound_off(Handle s);
    [DllImport(Lib)] static extern void sfizz_render_block(Handle s, float** channels, int count, int frames);
}
