using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kampala.Accomp.Core;

namespace Kampala.Accomp.Win;

/// <summary>세트리스트의 한 줄(맥 SetItem). 같은 곡을 두 번 넣을 수 있어 줄마다 다른 객체. 곡 폴더 안의 파일 이름만 기억함</summary>
public sealed class SetItem(string file)
{
    public string File { get; } = file;
    public string Title => Path.GetFileNameWithoutExtension(File);
    /// <summary>목록에 보일 글(폴더에 파일이 없으면 ⚠)</summary>
    public string Label { get; set; } = "";
}

/// <summary>페달(또는 ← → · Page Up/Down 키)에 줄 수 있는 동작(맥 PedalAction). 책장 넘김용 블루투스 페달은 이 키들을 보냄</summary>
public enum PedalAction { None, PlayPause, NextSection, RepeatSection, Cue, Ending, KeyUp, NextSong, PreviousSong }

/// <summary>점검 결과 한 곡</summary>
public sealed record SongCheck(string Name, IReadOnlyList<string> Problems);

public static class SongChecks
{
    /// <summary>곡 하나를 미리 확인: 열리는지, 악보 그림과 마디 칸이 있는지, 못 읽는 코드가 있는지(맥 AppModel.problems). path가 null이면 파일 없음</summary>
    public static List<string> Problems(string? path, Func<string, string, string?> findImage)
    {
        if (path is null) return ["곡 폴더에 파일이 없습니다"];
        try
        {
            var s = Song.Load(path);
            var output = new List<string>();
            if (s.Source is null) output.Add("악보 그림이 없습니다(마디 칸 목록으로 보임)");
            else
            {
                if (!CanOpen(findImage(Path.GetDirectoryName(path)!, s.Source))) output.Add($"악보 그림({s.Source})을 열 수 없습니다");
                if (s.BarBoxes?.Count != s.Bars.Count) output.Add("악보에 마디 칸 위치가 없어 마디를 누를 수 없습니다");
            }
            var unknown = s.Bars.SelectMany(b => b.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(c => c != "." && Chord.Parse(c) is null).Distinct().Order().ToList();
            if (unknown.Count > 0) output.Add("읽지 못하는 코드: " + string.Join(", ", unknown));
            return output;
        }
        catch (Exception e) { return [$"열 수 없습니다: {e.Message}"]; }
    }

    static bool CanOpen(string? path)
    {
        if (path is null) return false;
        try
        {
            using var f = File.OpenRead(path);
            return BitmapDecoder.Create(f, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth > 0;
        }
        catch { return false; }
    }
}

/// <summary>예배 전 점검 결과 창</summary>
public sealed class CheckWindow : Window
{
    public CheckWindow(IReadOnlyList<SongCheck> checks)
    {
        Title = "예배 전 점검";
        Width = 480; Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var orange = new SolidColorBrush(Color.FromRgb(0xE0, 0x7B, 0x00));
        var bad = checks.Count(c => c.Problems.Count > 0);
        var root = new DockPanel { Margin = new Thickness(18, 12, 18, 16) };
        var head = new TextBlock
        {
            Text = bad == 0 ? "모두 문제없습니다" : $"확인할 것이 {bad}개 있습니다", FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10),
            Foreground = bad == 0 ? new SolidColorBrush(Color.FromRgb(0x2E, 0x9E, 0x44)) : orange,
        };
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        var close = new Button { Content = "닫기", IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), MinWidth = 80 };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);
        var list = new StackPanel();
        foreach (var c in checks)
        {
            list.Children.Add(new TextBlock { Text = (c.Problems.Count == 0 ? "✓  " : "!  ") + c.Name, Margin = new Thickness(0, 5, 0, 0), FontWeight = c.Problems.Count == 0 ? FontWeights.Normal : FontWeights.SemiBold });
            foreach (var p in c.Problems) list.Children.Add(new TextBlock { Text = p, Foreground = orange, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 1, 0, 0) });
        }
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
    }
}

/// <summary>연주 중에 확인을 받는 창. 기본 단추(Enter·Esc)는 계속 연주</summary>
public sealed class ConfirmWindow : Window
{
    ConfirmWindow(string text, string go)
    {
        Title = "연주 중입니다";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var root = new StackPanel { Margin = new Thickness(22, 16, 22, 18), MinWidth = 340, MaxWidth = 460 };
        root.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var yes = new Button { Content = go };
        yes.Click += (_, _) => DialogResult = true;
        var keep = new Button { Content = "계속 연주", IsDefault = true, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        row.Children.Add(yes);
        row.Children.Add(keep);
        root.Children.Add(row);
        Content = root;
        Loaded += (_, _) => keep.Focus();
    }

    public static bool Ask(Window owner, string text, string go) => new ConfirmWindow(text, go) { Owner = owner }.ShowDialog() == true;
}

/// <summary>연주 중이거나 예배 모드면 화면이 꺼지거나 PC가 잠들지 않게 함</summary>
static class KeepAwake
{
    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);
    static bool on;

    /// <summary>화면 스레드에서만 부름(스레드마다 따로 기억되는 상태)</summary>
    public static void Set(bool value)
    {
        if (on == value) return;
        on = value;
        SetThreadExecutionState(0x80000000 | (value ? 0x1u | 0x2u : 0)); // CONTINUOUS | SYSTEM | DISPLAY
    }
}
