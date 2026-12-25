using System.Windows;
using System.Windows.Controls;
using Kampala.Accomp.Audio;

namespace Kampala.Accomp.Win;

/// <summary>설정 창(Ctrl+,, 맥 ⌘, 설정): 준비할 때만 쓰는 것. 곡 폴더 · 악기 라이브러리 · 설정 한 벌</summary>
public sealed class SettingsWindow : Window
{
    readonly MainWindow main;
    readonly TextBlock songFolder = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock bankFolder = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly Button defaultBank = new() { Content = "기본 폴더", Margin = new Thickness(6, 0, 0, 0) };
    readonly Button loadSaved = new() { Content = "저장한 설정 불러오기", Margin = new Thickness(6, 0, 0, 0) };
    readonly TextBlock notice = new() { Margin = new Thickness(0, 8, 0, 0) };
    readonly StackPanel playingDisabled = new();

    public SettingsWindow(MainWindow main)
    {
        this.main = main;
        Title = "설정";
        Width = 600;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var root = new StackPanel { Margin = new Thickness(16, 4, 16, 18) };

        root.Children.Add(Header("곡 폴더"));
        root.Children.Add(Card(Row("폴더", songFolder, Btn("폴더 선택…", main.ChooseSongFolder))));

        playingDisabled.Children.Add(Header("악기 라이브러리"));
        defaultBank.Click += (_, _) => main.SetSoundBankFolder(null);
        playingDisabled.Children.Add(Card(Row("폴더", bankFolder, defaultBank, Btn("폴더 선택…", main.ChooseSoundBankFolder))));
        playingDisabled.Children.Add(Footer("sf2·sfz 음원 파일이 들어 있는 폴더. 고른 음원이 없으면 기본 음원으로 연주합니다."));

        playingDisabled.Children.Add(Header("설정 한 벌"));
        var reset = Btn("설정 초기화", main.ResetSettings);
        reset.ToolTip = "가이드 멜로디 피아노(YDP), 반주법 풀, 가이드 멜로디·카운트인 켬, 나머지 기본 음원";
        loadSaved.Click += (_, _) => main.LoadSavedSettings();
        var buttons = new DockPanel();
        DockPanel.SetDock(reset, Dock.Left);
        buttons.Children.Add(reset);
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(Btn("현재 설정 저장", main.SaveCurrentSettings));
        right.Children.Add(loadSaved);
        buttons.Children.Add(right);
        var setPanel = new StackPanel();
        setPanel.Children.Add(buttons);
        notice.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        notice.FontSize = 12;
        setPanel.Children.Add(notice);
        playingDisabled.Children.Add(Card(setPanel));
        playingDisabled.Children.Add(Footer("악기 5개·반주법·가이드 멜로디·멜로디 크기·카운트인·이동 시점·악보 배경·마디 칸 모양. 템포·조옮김·인트로는 곡 파일에 저장되어 빠집니다."));
        root.Children.Add(playingDisabled);

        root.Children.Add(Header("페달"));
        var pedals = new StackPanel();
        pedals.Children.Add(PedalRow("오른쪽 페달 (→ · Page Down)", main.Prefs.RightPedal, v => main.Prefs.RightPedal = v));
        pedals.Children.Add(PedalRow("왼쪽 페달 (← · Page Up)", main.Prefs.LeftPedal, v => main.Prefs.LeftPedal = v));
        root.Children.Add(Card(pedals));
        root.Children.Add(Footer("책장 넘김용 블루투스 페달을 PC에 연결하면 됩니다. 같은 키를 키보드로 눌러도 동작합니다. 「다음 구간으로」는 멈춰 있을 때 누르면 재생합니다."));

        Content = root;
        Refresh();
    }

    static TextBlock Header(string text) => new() { Text = text, Style = (Style)Application.Current.FindResource("SectionHeader") };

    static TextBlock Footer(string text)
    {
        var t = new TextBlock { Text = text, Style = (Style)Application.Current.FindResource("Caption"), Margin = new Thickness(4, 6, 4, 0) };
        return t;
    }

    static Border Card(UIElement child) => new() { Style = (Style)Application.Current.FindResource("Card"), Child = child };

    static Button Btn(string text, Action action)
    {
        var b = new Button { Content = text, Margin = new Thickness(6, 0, 0, 0) };
        b.Click += (_, _) => action();
        return b;
    }

    static DockPanel Row(string label, TextBlock value, params Button[] buttons)
    {
        var d = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        var l = new TextBlock { Text = label, Width = 44, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(l, Dock.Left);
        d.Children.Add(l);
        var bs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var b in buttons) bs.Children.Add(b);
        DockPanel.SetDock(bs, Dock.Right);
        d.Children.Add(bs);
        d.Children.Add(value);
        return d;
    }

    DockPanel PedalRow(string label, string value, Action<string> set)
    {
        var d = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        var combo = new ComboBox { Width = 230 };
        foreach (var a in Enum.GetValues<PedalAction>()) combo.Items.Add(new ComboBoxItem { Content = Names.Of(a), Tag = a.ToString() });
        combo.SelectedItem = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == value) ?? combo.Items[0];
        combo.SelectionChanged += (_, _) => { set((string)((ComboBoxItem)combo.SelectedItem).Tag); main.Prefs.Save(); };
        DockPanel.SetDock(combo, Dock.Right);
        d.Children.Add(combo);
        d.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        return d;
    }

    static string Short(string? p)
    {
        if (string.IsNullOrEmpty(p)) return "선택 안 됨";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return p.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + p[home.Length..] : p;
    }

    /// <summary>메인 창이 상태를 바꿀 때마다 불림</summary>
    public void Refresh()
    {
        songFolder.Text = Short(main.Prefs.SongFolder);
        songFolder.ToolTip = main.Prefs.SongFolder;
        var bank = main.Prefs.SoundBankFolder == "" ? SoundBank.DefaultFolder : main.Prefs.SoundBankFolder;
        bankFolder.Text = Short(bank);
        bankFolder.ToolTip = bank;
        defaultBank.IsEnabled = main.Prefs.SoundBankFolder != "";
        loadSaved.IsEnabled = main.Prefs.Saved is not null;
        notice.Text = main.Notice;
        notice.Visibility = main.Notice == "" ? Visibility.Collapsed : Visibility.Visible;
        playingDisabled.IsEnabled = !main.IsPlaying;
    }
}
