using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Kampala.Accomp.Win;

/// <summary>도움말 › 반주 세기 설명(맥 DynamicsHelpView와 같은 글)</summary>
public sealed class DynamicsHelpWindow : Window
{
    static readonly (string, string, string, string)[] Rows =
    [
        ("건반 오른손", "화음을 길게 한 번", "2박마다", "매 박"),
        ("건반 왼손", "근음 한 번", "8분음 펼침", "8분음 펼침"),
        ("베이스", "쉼", "근음", "근음 + 마디 끝 옥타브 밀어 줌"),
        ("드럼", "쉼", "하이햇·킥·사이드 스틱", "라이드·킥·스네어"),
        ("패드", "조금 크게", "기본", "기본"),
        ("누르는 세기", "−14", "기준(0)", "+14"),
    ];

    public DynamicsHelpWindow()
    {
        Title = "반주 세기 설명";
        Width = 680;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = "반주 세기: 소프트 · 보통 · 풀", FontSize = 22, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) });
        root.Children.Add(Para("볼륨(소리 크기)이 아니라 반주를 어떻게 치는지 정하는 3단계입니다. 가운데 「보통」이 기준이고, 바꾸면 다음 마디부터 적용됩니다."));

        var g = new Grid { Margin = new Thickness(0, 14, 0, 14) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < 3; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        void Cell(string text, int row, int col, bool head = false, bool secondary = false)
        {
            var t = new TextBlock { Text = text, Margin = new Thickness(0, 4, 18, 4), TextWrapping = TextWrapping.Wrap };
            if (head) t.FontWeight = FontWeights.SemiBold;
            if (secondary) t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            Grid.SetRow(t, row); Grid.SetColumn(t, col);
            g.Children.Add(t);
        }
        g.RowDefinitions.Add(new RowDefinition());
        Cell("소프트", 0, 1, head: true); Cell("보통 (기준)", 0, 2, head: true); Cell("풀", 0, 3, head: true);
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(9) });
        var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center };
        line.SetResourceReference(Border.BackgroundProperty, "DividerStrokeColorDefaultBrush");
        Grid.SetRow(line, 1); Grid.SetColumnSpan(line, 4);
        g.Children.Add(line);
        for (var r = 0; r < Rows.Length; r++)
        {
            g.RowDefinitions.Add(new RowDefinition());
            var (a, b, c, d) = Rows[r];
            Cell(a, r + 2, 0, secondary: true); Cell(b, r + 2, 1); Cell(c, r + 2, 2); Cell(d, r + 2, 3);
        }
        root.Children.Add(g);

        var note = Para("「누르는 세기」는 건반·베이스·드럼을 누르는 힘(MIDI 세기 0~127)의 차이입니다. 패드에는 적용되지 않습니다.");
        note.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        root.Children.Add(note);
        var how = Para("바꾸는 법: 도구 줄의 ∨ ∧ 버튼, 키보드 ↓ ↑, 오른쪽 패널의 「반주법」");
        how.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(how);
        Content = root;
    }

    static TextBlock Para(string s) => new() { Text = s, TextWrapping = TextWrapping.Wrap };
}
