namespace Kampala.Accomp.Core;

/// <summary>탭 템포: 박에 맞춰 두드린 시각으로 템포를 셈. 2초 넘게 쉬면 새로 셈. 맥 TapTempo.swift와 같음</summary>
public sealed class TapTempo
{
    readonly List<double> taps = [];

    /// <summary>두드린 시각(초)을 넣음. 세 번째부터 템포(BPM)를 돌려줌. 최근 8번의 간격 가운데값이라 한 번 어긋나도 크게 안 튐</summary>
    public double? Tap(double time)
    {
        if (taps.Count > 0 && (time - taps[^1] > 2 || time <= taps[^1])) taps.Clear();
        taps.Add(time);
        if (taps.Count > 9) taps.RemoveAt(0);
        if (taps.Count < 3) return null;
        var gaps = taps.Zip(taps.Skip(1), (a, b) => b - a).Order().ToList();
        var mid = gaps.Count / 2;
        return 60 / (gaps.Count % 2 == 1 ? gaps[mid] : (gaps[mid - 1] + gaps[mid]) / 2);
    }
}
