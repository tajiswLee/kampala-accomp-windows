using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Kampala.Accomp.Audio;

/// <summary>
/// 윈도우 오디오 출력(WASAPI 공유 모드, NAudio 3 WasapiPlayer). 처음 기본 출력 장치의 샘플레이트로 연다.
/// 기본 장치가 바뀌면(헤드폰·USB 오디오 연결 등) 윈도우가 스트림을 새 장치로 옮긴다(Default Device Stream Routing, 윈도우 10 1607 이상)
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WasapiOutput : IAudioOutput
{
    const int LatencyMs = 40;
    public int SampleRate { get; }
    WasapiPlayer? player;

    /// <summary>마지막 오류(장치 열기 실패 등). 화면에 알릴 때 씀</summary>
    public string? LastError { get; private set; }
    /// <summary>처음 연 기본 장치 이름</summary>
    public string DeviceName { get; } = "";

    public WasapiOutput()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            using var client = device.CreateAudioClient();
            SampleRate = client.MixFormat.SampleRate;
            DeviceName = device.FriendlyName;
        }
        catch (Exception e)
        {
            SampleRate = 48000;
            LastError = $"기본 소리 장치를 찾지 못했습니다: {e.Message}";
        }
    }

    /// <summary>
    /// 장치를 열고 재생 시작. 화면(WPF) 스레드에서 불러도 되게 스레드 풀(MTA, 동기화 문맥 없음)에서 열고 기다린다
    /// (화면 스레드에서 BuildAsync를 그대로 기다리면 멈출 수 있음)
    /// </summary>
    public void Start(RenderCallback render) => Task.Run(async () =>
    {
        try
        {
            player = await new WasapiPlayerBuilder()
                .WithSharedMode().WithEventSync().WithLatency(LatencyMs)
                .WithMmcssThreadPriority("Pro Audio")
                .WithDefaultDeviceStreamRouting()
                .BuildAsync().ConfigureAwait(false);
            player.Init(new Provider(SampleRate, render));
            player.Play();
        }
        catch (Exception e)
        {
            LastError = $"소리 장치를 열지 못했습니다: {e.Message}";
        }
    }).GetAwaiter().GetResult();

    sealed class Provider(int rate, RenderCallback render) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);
        public int Read(Span<byte> buffer)
        {
            var samples = MemoryMarshal.Cast<byte, float>(buffer);
            render(samples, samples.Length / 2);
            return buffer.Length;
        }
    }

    public void Dispose()
    {
        player?.Dispose();
        player = null;
    }
}
