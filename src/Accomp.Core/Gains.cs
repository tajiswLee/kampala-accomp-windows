namespace Kampala.Accomp.Core;

// 악기 메뉴별 크기(dB). tools/Calibrate가 MeltySynth로 재서 쓴 값(손으로 고치지 말 것). 순서는 Sounds의 각 목록
// 측정 2026-12-12: 기본값 piano 0.309 bass 0.351 pad 0.090 melody 0.231 drums 0.291 | 전체 최대 0.800, 맞춘 뒤 기준과 가장 큰 차이 0.05 dB
internal static class Gains
{
    public static readonly float[] Piano = [9.0f, 1.4f, 3.2f, 15.9f, 2.9f, -3.5f, -5.5f, -7.9f, 3.6f, 3.3f, 2.7f];
    public static readonly float[] Pad = [1.9f, 3.9f, 1.1f, -0.5f, -6.3f, -2.7f, -3.7f, -1.5f, -11.7f, -6.4f, -12.2f, 0.0f];
    public static readonly float[] Lead = [9.0f, -0.2f, 5.9f, 11.9f, -1.8f, 9.8f, 12.3f];
    public static readonly float[] Bass = [9.2f, 12.4f, 9.5f, 9.8f, 6.5f, -3.8f, -3.7f, 0.0f];
    public static readonly float[] Drums = [7.9f, 7.3f, 7.9f, 10.5f, 4.9f, -0.7f, -8.7f, -4.4f, 0.0f];
}
