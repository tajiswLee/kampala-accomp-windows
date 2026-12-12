using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Kampala.Accomp.Win;

/// <summary>
/// 원본 악보 위의 마디 칸(맥 ScoreView). 창 너비에 맞춰 키우고, 세로 스크롤은 감싼 ScrollViewer가 한다(자동 이동 없음).
/// 누르면 이동 예약(정지 중이면 그 마디부터), 시작 지점(cues) 마디는 0.7초 길게 누르면 그 지점부터.
/// 칸 번호는 곡 파일 마디 번호(악보에 인쇄된 번호와 다를 수 있음)
/// </summary>
public sealed class ScoreCanvas : FrameworkElement
{
    public BitmapSource? Image { get; set; }
    /// <summary>마디마다 [x0, y0, x1, y1] (그림 크기에 대한 비율)</summary>
    public IReadOnlyList<double[]> Boxes { get; set; } = [];
    public IReadOnlyDictionary<int, string> Cues { get; set; } = new Dictionary<int, string>();
    public BoxStyle Look { get; set; } = BoxStyle.Thin;
    public double ScoreOpacity { get; set; } = 0.6;

    // 칸 상태(재생기에서 받아 MainWindow가 채움)
    public int? CurrentBar { get; set; }
    public int? TargetBar { get; set; }
    public int? CueChosenBar { get; set; }

    public event Action<int>? Tapped;
    public event Action<int>? Held;

    int? hovered, pressed;
    bool holdFired;
    readonly DispatcherTimer holdTimer = new() { Interval = TimeSpan.FromSeconds(0.7) };

    static readonly Color Blue = Color.FromRgb(0x38, 0x8A, 0xDE), Orange = Color.FromRgb(0xF0, 0x9E, 0x26),
        Gray = Color.FromRgb(0x87, 0x87, 0x80), Green = Color.FromRgb(0x34, 0xC7, 0x59), CueGreen = Color.FromRgb(0x1C, 0x9E, 0x75),
        CurrentText = Color.FromRgb(0x17, 0x5E, 0xA6), ClassicBlue = Color.FromRgb(0x00, 0x7A, 0xFF), Red = Color.FromRgb(0xFF, 0x3B, 0x30);

    public ScoreCanvas()
    {
        holdTimer.Tick += (_, _) =>
        {
            holdTimer.Stop();
            if (pressed is int b) { holdFired = true; Held?.Invoke(b); }
        };
        Cursor = Cursors.Hand;
    }

    double Aspect => Image is { PixelWidth: > 0 } i ? (double)i.PixelHeight / i.PixelWidth : 1.4;

    protected override Size MeasureOverride(Size available)
    {
        var w = double.IsInfinity(available.Width) ? Image?.PixelWidth ?? 800 : available.Width;
        return new Size(w, w * Aspect);
    }

    protected override Size ArrangeOverride(Size final) => new(final.Width, final.Width * Aspect);

    Rect BoxRect(int i)
    {
        var w = ActualWidth; var h = ActualHeight; var b = Boxes[i];
        return new Rect(b[0] * w, b[1] * h, Math.Max(0, (b[2] - b[0]) * w), Math.Max(0, (b[3] - b[1]) * h));
    }

    int? BarAt(Point p)
    {
        for (var i = Boxes.Count - 1; i >= 0; i--) if (BoxRect(i).Contains(p)) return i + 1;
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var b = BarAt(e.GetPosition(this));
        if (b != hovered) { hovered = b; InvalidateVisual(); }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (hovered is not null) { hovered = null; InvalidateVisual(); }
        holdTimer.Stop(); pressed = null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        pressed = BarAt(e.GetPosition(this));
        holdFired = false;
        if (pressed is int b && Cues.ContainsKey(b)) holdTimer.Start();
        e.Handled = pressed is not null;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        holdTimer.Stop();
        var b = BarAt(e.GetPosition(this));
        if (b is int bar && bar == pressed && !holdFired) Tapped?.Invoke(bar);
        pressed = null;
    }

    static Brush B(Color c, double a = 1)
    {
        var br = new SolidColorBrush(Color.FromArgb((byte)Math.Round(a * 255), c.R, c.G, c.B));
        br.Freeze();
        return br;
    }

    static Pen P(Color c, double a, double width, bool round = false)
    {
        var p = new Pen(B(c, a), width);
        if (round) { p.StartLineCap = p.EndLineCap = PenLineCap.Round; p.LineJoin = PenLineJoin.Round; }
        p.Freeze();
        return p;
    }

    readonly record struct State(bool Current, bool Target, bool CueChosen, bool Hovered, bool Odd);

    /// <summary>칸 바탕 칠(모양 공통): 길게 눌러 고름 초록 > 예약 주황 > 지금 파랑</summary>
    static Brush? Tint(State s, double current, double target) =>
        s.CueChosen ? B(Green, 0.3) : s.Target ? B(Orange, target) : s.Current ? B(Blue, current) : null;

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth; var h = ActualHeight;
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
        if (Image is not null)
        {
            dc.PushOpacity(ScoreOpacity);
            dc.DrawImage(Image, new Rect(0, 0, w, h));
            dc.Pop();
        }
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (var i = 0; i < Boxes.Count; i++)
        {
            var bar = i + 1;
            var r = BoxRect(i);
            if (r.Width < 1 || r.Height < 1) continue;
            var s = new State(CurrentBar == bar, TargetBar == bar, CueChosenBar == bar, hovered == bar, bar % 2 == 1);
            Decoration(dc, r, s);
            Labels(dc, r, bar, Cues.GetValueOrDefault(bar), s, dpi);
        }
    }

    static Rect Inset(Rect r, double d) => r.Width > 2 * d && r.Height > 2 * d ? new Rect(r.X + d, r.Y + d, r.Width - 2 * d, r.Height - 2 * d) : r;

    /// <summary>안쪽 테두리(맥 strokeBorder): 선 두께 절반만큼 안으로</summary>
    static void Border(DrawingContext dc, Brush? fill, Pen? pen, Rect r, double radius)
    {
        var inner = pen is null ? r : Inset(r, pen.Thickness / 2);
        dc.DrawRoundedRectangle(fill, pen, inner, radius, radius);
    }

    void Decoration(DrawingContext dc, Rect r, State s)
    {
        switch (Look)
        {
            case BoxStyle.Classic: // 예전 모양: 파란 테두리(2), 예약 붉은 테두리(6), 지금 마디 옅게
                Border(dc, s.CueChosen ? B(Green, 0.35) : s.Current ? B(ClassicBlue, 0.22) : null,
                       s.Target ? P(Red, 1, 6) : P(ClassicBlue, 0.7, 2), r, 0);
                break;
            case BoxStyle.Thin: // 옅은 1px 둥근 테두리
                {
                    var pen = s.Target ? P(Orange, 1, 2.5) : s.Current ? P(Blue, 1, 1.5) : P(Blue, s.Hovered ? 0.65 : 0.38, 1);
                    Border(dc, Tint(s, 0.12, 0.10), pen, Inset(r, 2), 6);
                    break;
                }
            case BoxStyle.Corner: // 네 모서리 꺾쇠만
                {
                    var ir = Inset(r, 2);
                    if (Tint(s, 0.10, 0.10) is { } fill) dc.DrawRectangle(fill, null, ir);
                    var strong = s.Target || s.Current;
                    var pen = P(s.Target ? Orange : s.Current ? Blue : Gray, strong ? 1 : s.Hovered ? 0.8 : 0.45, strong ? 2.5 : 1.5, round: true);
                    var l = Math.Min(10, Math.Min(ir.Width / 2, ir.Height / 2));
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        foreach (var (x, y, dx, dy) in new[] { (ir.Left, ir.Top, 1, 1), (ir.Right, ir.Top, -1, 1), (ir.Left, ir.Bottom, 1, -1), (ir.Right, ir.Bottom, -1, -1) })
                        {
                            c.BeginFigure(new Point(x + dx * l, y), false, false);
                            c.LineTo(new Point(x, y), true, true);
                            c.LineTo(new Point(x, y + dy * l), true, true);
                        }
                    }
                    g.Freeze();
                    dc.DrawGeometry(null, pen, g);
                    break;
                }
            case BoxStyle.Strip: // 칸 아래 얇은 띠(진행 막대처럼)
                {
                    var fill = s.CueChosen ? B(Green, 0.25) : s.Hovered ? B(Blue, 0.05) : null;
                    if (fill is not null) dc.DrawRectangle(fill, null, r);
                    var strong = s.Target || s.Current;
                    var hgt = strong ? 7 : 5;
                    var bar = new Rect(r.Left + 4, r.Bottom - hgt, Math.Max(0, r.Width - 8), hgt);
                    var color = s.Target ? B(Orange) : s.Current ? B(Blue) : B(Gray, s.Hovered ? 0.55 : 0.25);
                    dc.DrawRoundedRectangle(color, null, bar, hgt / 2.0, hgt / 2.0);
                    break;
                }
            default: // 교대 바탕: 테두리 없이 칸마다 옅은 바탕을 번갈아
                {
                    var marked = s.CueChosen || s.Target || s.Current;
                    var fill = marked ? Tint(s, 0.16, 0.18)
                        : s.Odd ? B(Blue, s.Hovered ? 0.14 : 0.08) : B(Gray, s.Hovered ? 0.13 : 0.06);
                    Border(dc, fill, s.Target ? P(Orange, 1, 2) : null, Inset(r, 2), 4);
                    break;
                }
        }
    }

    static readonly Typeface Bold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
        Medium = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal),
        Semi = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    static FormattedText Text(string s, Typeface t, Brush b, double dpi) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, t, 11, b, dpi);

    void Labels(DrawingContext dc, Rect r, int bar, string? cue, State s, double dpi)
    {
        if (Look == BoxStyle.Classic)
        {
            var x = r.Left + 3; var y = r.Top + 3;
            var num = Text(bar.ToString(), Bold, Brushes.White, dpi);
            dc.DrawRoundedRectangle(B(ClassicBlue, 0.75), null, new Rect(x, y, num.Width + 8, num.Height), 3, 3);
            dc.DrawText(num, new Point(x + 4, y));
            if (cue is not null)
            {
                x += num.Width + 11;
                var t = Text("▶ " + cue, Bold, Brushes.White, dpi);
                dc.DrawRoundedRectangle(B(Green), null, new Rect(x, y, t.Width + 8, t.Height), 3, 3);
                dc.DrawText(t, new Point(x + 4, y));
            }
            return;
        }
        var n = Text(bar.ToString(), Medium, B(s.Current ? CurrentText : Gray), dpi);
        var px = r.Left + 6;
        var py = Look == BoxStyle.Strip ? r.Bottom - 9 - n.Height : r.Top + 4;
        dc.DrawText(n, new Point(px, py));
        if (cue is not null)
        {
            var t = Text("▶ " + cue, Semi, Brushes.White, dpi);
            var cx = px + n.Width + 4;
            var ch = t.Height + 2;
            dc.DrawRoundedRectangle(B(CueGreen), null, new Rect(cx, py - 1, t.Width + 12, ch), ch / 2, ch / 2);
            dc.DrawText(t, new Point(cx + 6, py));
        }
    }
}
