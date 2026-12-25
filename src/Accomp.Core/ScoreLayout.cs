namespace Kampala.Accomp.Core;

/// <summary>악보 맞춤(맥 ScoreFit): 너비 · 한눈에 · 두 단</summary>
public enum ScoreFit { Width, Page, Columns }

/// <summary>악보 배치 계산(맥 ScoreLayout). 그림의 위아래 조각을 왼쪽부터 놓는다(두 단이면 둘, 아니면 하나)</summary>
public sealed class ScoreLayout
{
    /// <summary>Top·Bottom은 그림 높이 대비 0~1, X는 놓을 자리(위는 늘 0)</summary>
    public readonly record struct Column(double Top, double Bottom, double X);
    const double Gap = 12;

    /// <summary>그림 전체를 그릴 크기</summary>
    public double Width { get; }
    public double Height { get; }
    public IReadOnlyList<Column> Columns { get; }
    /// <summary>스크롤 안의 높이</summary>
    public double ContentHeight { get; }

    /// <param name="ratio">그림 높이 ÷ 너비</param>
    /// <param name="split">두 단으로 나눌 높이(<see cref="Split"/>)</param>
    public ScoreLayout(ScoreFit fit, double ratio, double viewWidth, double viewHeight, double? split)
    {
        double Centered(double w) => Math.Max(0, (viewWidth - w) / 2);
        if (fit == ScoreFit.Width)
        {
            Width = viewWidth; Height = Width * ratio;
            Columns = [new(0, 1, 0)];
        }
        else if (fit == ScoreFit.Columns && split is double s)
        {
            Width = Math.Max(0, Math.Min((viewWidth - Gap) / 2, viewHeight / (Math.Max(s, 1 - s) * ratio))); Height = Width * ratio;
            var x = Centered(Width * 2 + Gap);
            Columns = [new(0, s, x), new(s, 1, x + Width + Gap)];
        }
        else // 한눈에(두 단으로 나눌 자리가 없을 때도)
        {
            Width = Math.Min(viewWidth, viewHeight / Math.Max(ratio, 0.01)); Height = Width * ratio;
            Columns = [new(0, 1, Centered(Width))];
        }
        ContentHeight = fit == ScoreFit.Width ? Height : viewHeight;
    }

    /// <summary>마디 칸 [x0, y0, x1, y1]이 놓일 자리</summary>
    public (double X, double Y, double Width, double Height) Box(double[] b)
    {
        var mid = (b[1] + b[3]) / 2;
        var c = Columns.LastOrDefault(k => mid >= k.Top, Columns[0]);
        return (c.X + b[0] * Width, (b[1] - c.Top) * Height, Math.Max(0, (b[2] - b[0]) * Width), Math.Max(0, (b[3] - b[1]) * Height));
    }

    /// <summary>
    /// 두 단으로 나눌 높이(0~1): 마디 칸을 가르지 않는 줄 사이 가운데 악보 한가운데에 가장 가까운 곳에서, 가사·코드가 없는 빈 줄.
    /// 한 줄뿐이거나 칸이 없으면 null. 그림을 훑으므로 곡을 열 때 한 번만 부름
    /// </summary>
    /// <param name="gray">그림의 가로줄 y0부터 count줄의 밝기(0~255, 너비 w씩). 읽지 못하면 null</param>
    public static double? Split(IReadOnlyList<double[]> boxes, int w, int h, Func<int, int, byte[]?> gray)
    {
        var rows = boxes.Select(b => (top: b[1], bottom: b[3])).OrderBy(r => r.top).ToList();
        if (rows.Count < 2) return null;
        var gaps = new List<(double a, double b)>();
        var bottom = rows[0].bottom;
        foreach (var r in rows.Skip(1))
        {
            if (r.top >= bottom - 0.02) gaps.Add((Math.Min(r.top, bottom), Math.Max(r.top, bottom))); // 위아래 줄의 칸이 조금 겹치는 악보도 있음
            bottom = Math.Max(bottom, r.bottom);
        }
        if (gaps.Count == 0) return null;
        var g = gaps.MinBy(x => Math.Abs(x.a + x.b - 1));
        var middle = (g.a + g.b) / 2;
        // 400×1200으로 줄여(칸마다 평균) 가로줄마다 잉크 양을 셈
        const int gw = 400, gh = 1200;
        int first = Math.Max(0, (int)(g.a * gh) - 6), last = Math.Min(gh - 1, (int)(g.b * gh) + 6);
        var y0 = first * h / gh;
        var y1 = Math.Min(h, Math.Max(y0 + 1, (last + 1) * h / gh));
        if (last < first || y0 >= h || gray(y0, y1 - y0) is not { } px) return middle;
        var ink = new List<int>();
        for (var line = first; line <= last; line++)
        {
            var a = Math.Clamp(line * h / gh, y0, y1 - 1);
            var b = Math.Clamp((line + 1) * h / gh, a + 1, y1);
            var count = 0;
            for (var x = 0; x < gw; x++)
            {
                var l = Math.Min(x * w / gw, w - 1);
                var r = Math.Clamp((x + 1) * w / gw, l + 1, w);
                long sum = 0;
                for (var yy = a; yy < b; yy++) for (var xx = l; xx < r; xx++) sum += px[(yy - y0) * w + xx];
                if (sum < 190L * (b - a) * (r - l)) count++;
            }
            ink.Add(count);
        }
        // 잉크가 가장 적은 줄들이 가장 길게 이어진 곳의 가운데
        var least = ink.Min() + 1;
        int bestStart = 0, bestEnd = 0, start = 0;
        for (var i = 0; i <= ink.Count; i++)
        {
            if (i < ink.Count && ink[i] <= least) continue;
            if (i - start > bestEnd - bestStart) { bestStart = start; bestEnd = i; }
            start = i + 1;
        }
        return (double)(first + (bestStart + bestEnd) / 2) / gh;
    }
}
