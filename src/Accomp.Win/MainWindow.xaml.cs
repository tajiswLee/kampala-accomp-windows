using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kampala.Accomp.Audio;
using Kampala.Accomp.Core;
using Microsoft.Win32;

namespace Kampala.Accomp.Win;

/// <summary>
/// 메인 창(맥 ContentView + AppModel): 곡 목록 | 악보 | 오른쪽 패널. 재생기 상태가 바뀌면(다른 스레드) Refresh로 화면을 맞춘다
/// </summary>
public partial class MainWindow : Window
{
    public sealed record SongItem(string Name, string Path);

    const double TempoMin = 40, TempoMax = 160;
    const string LoadingNotice = "악기 음원 불러오는 중…";

    internal readonly Prefs Prefs = Prefs.Load();
    internal readonly SoundBank Bank = new();
    internal readonly Player Player;
    readonly string[] args;

    Song? song;
    string? songPath;
    BitmapSource? score;
    string? error;
    internal string Notice { get; private set; } = "";
    bool updating, loadingSounds;
    int refreshQueued;
    double sidebarWidth = 230, inspectorWidth = 300;
    readonly Dictionary<int, Border> gridCells = [];
    readonly Dictionary<Part, ComboBox> soundCombos = [];
    readonly List<MenuItem> sectionMenuItems = [];
    /// <summary>그날 부를 곡 순서와 거기서 연 줄</summary>
    readonly List<SetItem> setlist = [];
    SetItem? setItem;
    readonly TapTempo tapTempo = new();
    /// <summary>예배 모드: 전체 화면으로 악보만 크게(메뉴·양쪽 패널 숨김)</summary>
    bool worship;
    WindowState beforeWorship;
    SettingsWindow? settingsWindow;
    DynamicsHelpWindow? helpWindow;

    public MainWindow(string[] args)
    {
        InitializeComponent();
        this.args = args;
        if (Prefs.SoundBankFolder != "") Bank.Folder = Prefs.SoundBankFolder;
        Prefs.MoveOldDefaultPiano(Bank.Available);
        var initial = Names.PartOrder.ToDictionary(p => p, p => Choice(p, Prefs.SoundName(p)));
        IAudioOutput output = new WasapiOutput();
        Player = new Player(output, Bank, initial, loadSounds: false);
        if (output is WasapiOutput { LastError: { } e }) error = e;
        Player.Changed += () =>
        {
            if (Interlocked.Exchange(ref refreshQueued, 1) == 0)
                Dispatcher.BeginInvoke(() => { refreshQueued = 0; Refresh(); });
        };

        Width = Prefs.Width; Height = Prefs.Height;
        if (Prefs.Maximized) WindowState = WindowState.Maximized;
        BuildStaticMenus();
        BuildSoundCombos();
        setlist.AddRange(Prefs.Setlist.Select(x => new SetItem(x)));
        Score.Tapped += bar => Player.Tap(bar);
        Score.Held += bar => Player.Hold(bar);
        Loaded += (_, _) => Start();
        Activated += (_, _) => ReloadSongList(); // 다른 곳(Drive 등)에서 곡이 바뀌었을 수 있음
    }

    /// <summary>창이 뜰 때 한 번. 반주법·가이드 멜로디·카운트인은 켤 때마다 초기값, 악기 음원 등은 마지막 값(맥과 같음)</summary>
    void Start()
    {
        var f = AppSettings.Factory;
        Player.Dynamics = (Dynamics)f.Dynamics;
        Player.MelodyOn = f.MelodyOn;
        Player.CountIn = f.CountIn;
        Player.MelodyVolume = (float)Prefs.MelodyVolume;
        ApplyPanels();
        ReloadSongList();
        // 실행할 때 곡 파일 경로를 주면 바로 연다(개발·시험용). 그 폴더가 곡 폴더가 됨
        if (args.FirstOrDefault(a => a.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) is { } path && File.Exists(path))
        {
            var full = Path.GetFullPath(path);
            SetSongFolder(Path.GetDirectoryName(full));
            Open(full);
            Player.MelodyOnly = args.Contains("--melody-only");
        }
        Refresh();
        _ = ApplySounds(Names.PartOrder, thenPlay: args.Contains("--play"));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (Player.IsPlaying && !ConfirmWindow.Ask(this, "앱을 끝낼까요? 연주가 정지됩니다.", "앱 끝내기")) { e.Cancel = true; return; }
        if (worship) SetWorship(false);
        Prefs.Maximized = WindowState == WindowState.Maximized;
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (b.Width > 0) { Prefs.Width = b.Width; Prefs.Height = b.Height; }
        Prefs.Save();
        Player.Dispose();
        base.OnClosing(e);
    }

    // MARK: 곡

    static readonly StringComparer Natural = MakeNatural();
    static StringComparer MakeNatural()
    {
        try { return StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.NumericOrdering); }
        catch { return StringComparer.CurrentCulture; }
    }

    static string Nfc(string s) => s.Normalize(NormalizationForm.FormC);

    static bool SamePath(string? a, string? b) =>
        a is not null && b is not null && string.Equals(Nfc(Path.GetFullPath(a)), Nfc(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    void ReloadSongList()
    {
        var folder = Prefs.SongFolder;
        List<SongItem> items = [];
        if (folder is not null && Directory.Exists(folder))
        {
            try
            {
                items = Directory.EnumerateFiles(folder, "*.json")
                    .Select(p => new SongItem(Nfc(Path.GetFileNameWithoutExtension(p)), p))
                    .OrderBy(i => i.Name, Natural).ToList();
            }
            catch { /* 읽을 수 없는 폴더는 빈 목록 */ }
        }
        var old = SongListBox.ItemsSource as List<SongItem>;
        if (old is not null && old.Select(i => i.Path).SequenceEqual(items.Select(i => i.Path))) return; // 그대로면 둠(선택·스크롤 유지)
        updating = true;
        SongListBox.ItemsSource = items;
        updating = false;
        ShowSetlist();
        CheckButton.IsEnabled = items.Count > 0;
        FolderNameText.Text = folder is null ? "곡 폴더" : Nfc(Path.GetFileName(folder.TrimEnd('\\', '/')));
        SongListEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SongListEmptyTitle.Text = folder is null ? "곡 폴더 없음" : "곡이 없습니다";
        SongListEmptyText.Text = folder is null ? "아래 버튼으로 곡 폴더를 고르세요" : "이 폴더에 곡 파일(.json)이 없습니다";
    }

    internal void SetSongFolder(string? folder)
    {
        Prefs.SongFolder = folder;
        Prefs.Save();
        SongListBox.ItemsSource = null;
        ReloadSongList();
        Refresh();
    }

    void SongList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!updating && SongListBox.SelectedItem is SongItem item) Open(item.Path);
    }

    // MARK: 세트리스트

    void Setlist_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!updating && SetlistBox.SelectedItem is SetItem item) OpenSetItem(item);
    }

    string? PathOf(SetItem item) =>
        (SongListBox.ItemsSource as List<SongItem>)?.FirstOrDefault(i => string.Equals(Nfc(Path.GetFileName(i.Path)), Nfc(item.File), StringComparison.OrdinalIgnoreCase))?.Path;

    void OpenSetItem(SetItem item)
    {
        if (PathOf(item) is { } path) { Open(path, item); return; }
        error = $"세트리스트의 「{item.File}」을(를) 곡 폴더에서 찾지 못했습니다";
        SelectRows();
        Refresh();
    }

    /// <summary>세트리스트에서 지금 곡의 앞(-1)·뒤(+1) 곡. 세트리스트에서 연 곡이 아니면 +1은 첫 곡</summary>
    SetItem? Neighbor(int step)
    {
        var i = setItem is null ? -1 : setlist.IndexOf(setItem);
        return i < 0 ? (step > 0 ? setlist.FirstOrDefault() : null) : setlist.ElementAtOrDefault(i + step);
    }

    void OpenNeighbor(int step) { if (Neighbor(step) is { } item) OpenSetItem(item); }

    void SetlistChanged()
    {
        Prefs.Setlist = setlist.Select(i => i.File).ToList();
        Prefs.Save();
        ShowSetlist();
        Refresh();
    }

    /// <summary>세트리스트를 다시 그림(순서 번호, 폴더에 없는 곡 표시)</summary>
    void ShowSetlist()
    {
        for (var i = 0; i < setlist.Count; i++) setlist[i].Label = (PathOf(setlist[i]) is null ? "⚠ " : $"{i + 1}. ") + setlist[i].Title;
        updating = true;
        SetlistBox.ItemsSource = setlist.ToList();
        updating = false;
        SetlistHint.Visibility = setlist.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SelectRows();
    }

    /// <summary>지금 연 곡의 줄을 표시(세트리스트에서 열었으면 그 줄만)</summary>
    void SelectRows()
    {
        var was = updating;
        updating = true;
        SetlistBox.SelectedItem = setItem is not null && setlist.Contains(setItem) ? setItem : null;
        SongListBox.SelectedItem = SetlistBox.SelectedItem is not null ? null
            : (SongListBox.ItemsSource as List<SongItem>)?.FirstOrDefault(i => SamePath(i.Path, songPath));
        updating = was;
    }

    // 오른쪽 클릭한 줄. 목록은 오른쪽 클릭으로도 줄을 골라(곡이 열림) 버리므로 누를 때 막고 여기에 적어 둠
    object? clickedRow;
    protected override void OnPreviewMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseRightButtonDown(e);
        clickedRow = null;
        for (var d = e.OriginalSource as DependencyObject; d is Visual; d = VisualTreeHelper.GetParent(d))
            if (d is ListBoxItem row) { clickedRow = row.DataContext; e.Handled = true; return; }
    }

    void SongMenu_Opened(object sender, RoutedEventArgs e) => SongAdd.IsEnabled = clickedRow is SongItem;
    void SongAdd_Click(object sender, RoutedEventArgs e)
    {
        if (clickedRow is SongItem s) { setlist.Add(new SetItem(Path.GetFileName(s.Path))); SetlistChanged(); }
    }

    void SetlistMenu_Opened(object sender, RoutedEventArgs e)
    {
        var i = clickedRow is SetItem s ? setlist.IndexOf(s) : -1;
        SetUp.IsEnabled = i > 0;
        SetDown.IsEnabled = i >= 0 && i < setlist.Count - 1;
        SetRemove.IsEnabled = i >= 0;
    }

    void MoveSet(int d)
    {
        if (clickedRow is not SetItem s) return;
        var i = setlist.IndexOf(s);
        if (i < 0 || i + d < 0 || i + d >= setlist.Count) return;
        setlist.RemoveAt(i);
        setlist.Insert(i + d, s);
        SetlistChanged();
    }
    void SetUp_Click(object sender, RoutedEventArgs e) => MoveSet(-1);
    void SetDown_Click(object sender, RoutedEventArgs e) => MoveSet(1);
    void SetRemove_Click(object sender, RoutedEventArgs e) { if (clickedRow is SetItem s && setlist.Remove(s)) SetlistChanged(); }
    void SetClear_Click(object sender, RoutedEventArgs e) { setlist.Clear(); SetlistChanged(); }
    void Previous_Click(object sender, RoutedEventArgs e) => OpenNeighbor(-1);
    void Next_Click(object sender, RoutedEventArgs e) => OpenNeighbor(1);

    /// <summary>예배 전 점검: 세트리스트(비었으면 곡 폴더 전체)의 곡 파일·악보 그림·마디 칸·코드와 고른 음원</summary>
    async void Check_Click(object sender, RoutedEventArgs e)
    {
        var files = SongListBox.ItemsSource as List<SongItem> ?? [];
        var targets = setlist.Count == 0 ? files.Select(f => (name: f.Name, path: (string?)f.Path)).ToList() : setlist.Select(i => (name: i.Title, path: PathOf(i))).ToList();
        var missing = Names.PartOrder.Select(p => Choice(p, Prefs.SoundName(p))).Where(c => !Bank.Available(c)).Select(c => $"{c.Name} 파일이 없어 기본 음원으로 연주합니다").ToList();
        CheckButton.IsEnabled = false;
        var checks = await Task.Run(() => targets.Select(t => new SongCheck(t.name, SongChecks.Problems(t.path, FindImage))).ToList());
        CheckButton.IsEnabled = true;
        checks.Insert(0, new SongCheck("악기 음원", missing));
        new CheckWindow(checks) { Owner = this }.ShowDialog();
    }

    /// <summary>악보 그림 찾기. 맥에서 만든 이름(한글 NFD)과 윈도우 이름(NFC)이 다를 수 있어 이름을 맞춰 다시 찾음</summary>
    static string? FindImage(string folder, string name)
    {
        var p = Path.Combine(folder, name);
        if (File.Exists(p)) return p;
        try { return Directory.EnumerateFiles(folder).FirstOrDefault(f => Nfc(Path.GetFileName(f)) == Nfc(name)); }
        catch { return null; }
    }

    static BitmapSource? LoadImage(string path)
    {
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad; // 파일을 잡고 있지 않게
            img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            img.UriSource = new Uri(path);
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
    }

    /// <summary>두 단으로 나눌 높이. 그림을 훑어 빈 줄을 찾음</summary>
    static double? FindSplit(BitmapSource image, IReadOnlyList<double[]> boxes)
    {
        try
        {
            var b = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
            int w = b.PixelWidth, h = b.PixelHeight;
            return ScoreLayout.Split(boxes, w, h, (y0, count) =>
            {
                var px = new byte[w * count * 4];
                b.CopyPixels(new Int32Rect(0, y0, w, count), px, w * 4, 0);
                var gray = new byte[w * count];
                for (var i = 0; i < gray.Length; i++) // 투명한 곳은 흰색으로
                    gray[i] = (byte)Math.Min(255, (px[4 * i] * 11 + px[4 * i + 1] * 59 + px[4 * i + 2] * 30) / 100 + 255 - px[4 * i + 3]);
                return gray;
            });
        }
        catch { return null; }
    }

    void Open(string path, SetItem? item = null)
    {
        if (SamePath(path, songPath)) { setItem = item; SelectRows(); Refresh(); return; }
        // 실수로 연주가 끊기지 않게 먼저 물어봄
        if (Player.IsPlaying && !ConfirmWindow.Ask(this, $"연주를 정지하고 「{Nfc(Path.GetFileNameWithoutExtension(path))}」을(를) 열까요?", "정지하고 열기"))
        {
            SelectRows();
            return;
        }
        Player.Stop();
        try
        {
            var s = Song.Load(path);
            song = s; songPath = path; setItem = item; error = null; Notice = "";
            score = null;
            if (s.Source is { } src)
            {
                var img = FindImage(Path.GetDirectoryName(path)!, src);
                score = img is null ? null : LoadImage(img);
                if (score is null) error = $"악보 그림({src})을 찾지 못했습니다";
            }
            Player.Load(s);
            SetupSong();
        }
        catch (Exception e) { error = $"곡 파일을 읽지 못했습니다: {e.Message}"; }
        SelectRows();
        Refresh();
    }

    /// <summary>곡이 바뀔 때 한 번: 구간 버튼, 악보(마디 칸) 또는 마디 칸 표, 연주 메뉴의 구간 이동</summary>
    void SetupSong()
    {
        if (song is null) return;
        SectionButtons.Children.Clear();
        for (var i = 0; i < song.Sections.Count; i++)
        {
            var index = i;
            var name = song.Sections[i].Name;
            var b = new ToggleButton { Content = name, Style = (Style)FindResource("Pill"), Focusable = false,
                ToolTip = i < 9 ? $"{name} 구간으로 이동 ({i + 1})" : $"{name} 구간으로 이동" };
            b.Click += (_, _) => { Player.TapSection(index); Refresh(); };
            SectionButtons.Children.Add(b);
        }

        Score.Image = score;
        Score.Boxes = song.BarBoxes is { } boxes && boxes.Count == song.Bars.Count ? boxes : [];
        var cues = new Dictionary<int, string>();
        foreach (var c in song.Cues ?? []) cues.TryAdd(c.Bar, c.Name ?? "");
        Score.Cues = cues;
        Score.Fermatas = (song.Fermatas ?? []).Select(x => x.Bar).ToHashSet();
        Score.Split = score is null ? null : FindSplit(score, Score.Boxes);
        ScoreScroll.ScrollToTop();
        Score.InvalidateMeasure();

        BuildBarGrid();

        foreach (var m in sectionMenuItems) MenuPlay.Items.Remove(m);
        sectionMenuItems.Clear();
        for (var i = 0; i < Math.Min(9, song.Sections.Count); i++)
        {
            var index = i;
            var m = new MenuItem { Header = $"{song.Sections[i].Name} 구간으로 이동", InputGestureText = $"{i + 1}" };
            m.Click += (_, _) => Player.TapSection(index);
            sectionMenuItems.Add(m);
            MenuPlay.Items.Add(m);
        }
    }

    /// <summary>악보 그림이 없는 곡: 구간별 마디 칸(맥 BarGrid). 누르면 이동 예약(정지 중이면 그 마디부터 재생)</summary>
    void BuildBarGrid()
    {
        BarGrid.Children.Clear();
        gridCells.Clear();
        if (song is null) return;
        for (var i = 0; i < song.Sections.Count; i++)
        {
            var start = song.Sections[i].Start;
            var end = i + 1 < song.Sections.Count ? song.Sections[i + 1].Start - 1 : song.Bars.Count;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var label = new TextBlock { Text = song.Sections[i].Name, Width = 70, Margin = new Thickness(0, 10, 10, 0) };
            DockPanel.SetDock(label, Dock.Left);
            row.Children.Add(label);
            var wrap = new WrapPanel { MaxWidth = 4 * 156, HorizontalAlignment = HorizontalAlignment.Left };
            for (var bar = start; bar <= end; bar++)
            {
                var number = bar;
                var chords = string.Join(" ", song.Bars[bar - 1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => t != "."));
                var content = new DockPanel();
                var n = new TextBlock { Text = bar.ToString(), Width = 22, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
                n.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                DockPanel.SetDock(n, Dock.Left);
                content.Children.Add(n);
                if (song.Fermatas?.Any(x => x.Bar == number) == true)
                    content.Children.Add(FermataMark());
                content.Children.Add(new TextBlock { Text = chords, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis });
                var cell = new Border
                {
                    Width = 150, CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 10, 8, 10), Margin = new Thickness(0, 0, 6, 6),
                    BorderThickness = new Thickness(3), Cursor = Cursors.Hand, Child = content,
                };
                cell.MouseLeftButtonUp += (_, _) => Player.Tap(number);
                gridCells[bar] = cell;
                wrap.Children.Add(cell);
            }
            row.Children.Add(wrap);
            BarGrid.Children.Add(row);
        }
    }

    static UIElement FermataMark()
    {
        var d = new DrawingGroup();
        using (var dc = d.Open()) ScoreCanvas.DrawFermata(dc, new Point(0, 0));
        d.Freeze();
        var i = new Image { Source = new DrawingImage(d), Width = 22, Height = 13, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(i, Dock.Right);
        return i;
    }

    internal void ChooseSongFolder()
    {
        var d = new OpenFolderDialog { Title = "곡 파일(.json)과 악보 그림이 들어 있는 곡 폴더를 고르세요" };
        if (Prefs.SongFolder is { } f && Directory.Exists(f)) d.InitialDirectory = f;
        if (d.ShowDialog(this) == true) SetSongFolder(d.FolderName);
    }

    /// <summary>곡 파일 하나 열기. 그 파일이 든 폴더가 곡 폴더가 됨</summary>
    void ChooseSongFile()
    {
        var d = new OpenFileDialog { Filter = "곡 파일 (*.json)|*.json", Title = "곡 파일 열기" };
        if (Prefs.SongFolder is { } f && Directory.Exists(f)) d.InitialDirectory = f;
        if (d.ShowDialog(this) != true) return;
        SetSongFolder(Path.GetDirectoryName(d.FileName));
        Open(d.FileName);
    }

    // MARK: 연주

    void TogglePlay()
    {
        if (song is null) return;
        if (Player.IsPaused) Player.Resume(); else if (Player.IsPlaying) Player.Pause(); else Player.Play();
    }

    /// <summary>탭 버튼·T 키: 박에 맞춰 세 번 이상 두드리면 그 템포로</summary>
    void TapForTempo()
    {
        if (song is null || tapTempo.Tap(System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency) is not double bpm) return;
        Player.Tempo = Math.Clamp(Math.Round(bpm), TempoMin, TempoMax);
        Refresh();
    }

    /// <summary>K 키: 다음 구간부터 반음 → 온음 → 취소</summary>
    void CycleKeyUp() { var n = Player.PendingShift; Player.RaiseKey(n == 0 ? 1 : n == 1 ? 2 : n); }

    /// <summary>지금 연주 중인 구간 번호(0부터)</summary>
    int? CurrentSection => song is not null && Player.CurrentBar is int b && song.Sections.FindLastIndex(s => s.Start <= b) is >= 0 and var i ? i : null;

    void Perform(string name)
    {
        if (song is null || !Enum.TryParse<PedalAction>(name, out var action)) return;
        switch (action)
        {
            case PedalAction.PlayPause: TogglePlay(); break;
            // 멈춰 있으면 시작(이어 가기), 연주 중이면 연주 순서에서 다음에 나올 다른 구간으로
            case PedalAction.NextSection: if (!Player.IsPlaying || Player.IsPaused) TogglePlay(); else Player.NextSection(); break;
            case PedalAction.RepeatSection: if (Player.IsPlaying && !Player.IsPaused && CurrentSection is int i) Player.TapSection(i); break;
            case PedalAction.Cue: if (song.Cues?.FirstOrDefault() is { } cue) Player.Hold(cue.Bar); break;
            case PedalAction.Ending: if (Player.IsPlaying) Player.EndSong(); break;
            case PedalAction.KeyUp: Player.RaiseKey(1); break;
            case PedalAction.NextSong: OpenNeighbor(1); break;
            case PedalAction.PreviousSong: OpenNeighbor(-1); break;
        }
    }

    /// <summary>예배 모드 켜기·끄기: 작업 표시줄까지 덮는 전체 화면</summary>
    void SetWorship(bool on)
    {
        if (worship == on) return;
        worship = on;
        if (on)
        {
            beforeWorship = WindowState;
            WindowState = WindowState.Normal; // 최대화된 채로 테두리를 없애면 작업 표시줄이 남음
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = beforeWorship;
        }
        ApplyPanels();
        Refresh();
    }

    ScoreFit CurrentFit => Enum.TryParse<ScoreFit>(Prefs.ScoreFit, out var f) ? f : ScoreFit.Width;

    void SetFit(ScoreFit f)
    {
        Prefs.ScoreFit = f.ToString();
        Prefs.Save();
        ScoreScroll.ScrollToTop();
        Refresh();
    }

    void ScoreScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        Score.ViewHeight = ScoreScroll.ActualHeight;
        Score.InvalidateMeasure();
        Score.InvalidateVisual();
    }

    void StepDynamics(int d)
    {
        if (song is null) return;
        Player.Dynamics = (Dynamics)Math.Clamp((int)Player.Dynamics + d, 0, 2);
        Refresh();
    }

    void NudgeTempo(int d)
    {
        if (song is null) return;
        Player.Tempo = Math.Clamp(Math.Round(Player.Tempo) + d, TempoMin, TempoMax);
        Refresh();
    }

    bool TempoChanged => song is not null && (int)Math.Round(song.Tempo) != (int)Math.Round(Player.Tempo);

    void Transpose(int d)
    {
        if (song is null || Player.IsPlaying) return; // 재생 중 바꾸면 이미 예약된 마디와 섞임
        Player.Transpose += d;
        Write("조옮김", "transpose", Player.Transpose.ToString(CultureInfo.InvariantCulture));
        Refresh();
    }

    /// <summary>바꾼 값 하나만 곡 파일에 씀(템포는 "템포 저장"으로만, 맥과 같음). 실패하면 알림</summary>
    bool Write(string title, string key, string value)
    {
        if (songPath is null) return false;
        try { Song.SaveValue(key, value, songPath); error = null; return true; }
        catch (Exception e) { error = $"{title}을(를) 곡 파일에 저장하지 못했습니다: {e.Message}"; return false; }
    }

    void SaveTempo()
    {
        if (song is null || !TempoChanged) return;
        var tempo = (int)Math.Round(Player.Tempo);
        if (Write("템포", "tempo", tempo.ToString(CultureInfo.InvariantCulture))) { song.Tempo = tempo; Notice = $"템포 {tempo} 저장함"; }
        Refresh();
    }

    void ToggleMelody()
    {
        if (song?.Melody is null) return;
        Player.MelodyOn = !Player.MelodyOn;
        Refresh();
    }

    void ToggleLoop() { Player.Loop = !Player.Loop; Refresh(); }

    // MARK: 악기·설정

    static SoundChoice Choice(Part p, string name) => Sounds.Menu(p).FirstOrDefault(c => c.Name == name) ?? Sounds.Menu(p)[0];

    /// <summary>고른 음원을 재생기에 읽힘(큰 파일은 몇 초, 화면이 멈추지 않게 뒤에서). 파일이 없으면 알림</summary>
    async Task ApplySounds(IEnumerable<Part> parts, bool thenPlay = false)
    {
        var list = parts.Select(p => (part: p, choice: Choice(p, Prefs.SoundName(p)))).ToList();
        loadingSounds = true;
        Notice = LoadingNotice;
        Refresh();
        try { await Task.Run(() => { foreach (var (p, c) in list) Player.SetSound(p, c); }); }
        catch (Exception e) { error = $"음원을 읽지 못했습니다: {e.Message}"; }
        loadingSounds = false;
        if (Notice == LoadingNotice) Notice = "";
        Refresh();
        WarnMissing(list.Select(x => x.choice));
        if (thenPlay && song is not null) Player.Play();
    }

    void WarnMissing(IEnumerable<SoundChoice> choices)
    {
        var missing = choices.Where(c => !Bank.Available(c)).Select(c => c.Name).ToList();
        if (missing.Count == 0) return;
        MessageBox.Show(this, $"{string.Join(", ", missing)}의 악기음원이 없습니다. 기본 음원을 사용합니다.\n\n악기 라이브러리: {Bank.Folder}",
            "악기 음원", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    void SetSound(Part part, string name)
    {
        Prefs.SetSoundName(part, name);
        Prefs.Save();
        _ = ApplySounds([part]);
    }

    internal void SetSoundBankFolder(string? folder)
    {
        Prefs.SoundBankFolder = folder ?? "";
        Prefs.Save();
        Bank.Folder = folder ?? SoundBank.DefaultFolder;
        BuildSoundCombos(); // "(음원 없음)" 표시가 바뀜
        _ = ApplySounds(Names.PartOrder);
    }

    internal void ChooseSoundBankFolder()
    {
        var d = new OpenFolderDialog { Title = "sf2·sfz 음원 파일이 들어 있는 악기 라이브러리 폴더를 고르세요" };
        if (Directory.Exists(Bank.Folder)) d.InitialDirectory = Bank.Folder;
        if (d.ShowDialog(this) == true) SetSoundBankFolder(d.FolderName);
    }

    internal AppSettings CurrentSettings => new(
        Prefs.Lead, Prefs.Piano, Prefs.Bass, Prefs.Pad, Prefs.Drums, (int)Player.Dynamics, Player.MelodyOn, Prefs.MelodyVolume,
        Player.CountIn, Player.SwitchAtPhraseEnd, Prefs.ScoreOpacity, Prefs.BoxStyle);

    void Apply(AppSettings s)
    {
        Prefs.Lead = s.Lead; Prefs.Piano = s.Piano; Prefs.Bass = s.Bass; Prefs.Pad = s.Pad; Prefs.Drums = s.Drums;
        Player.Dynamics = (Dynamics)Math.Clamp(s.Dynamics, 0, 2);
        Player.MelodyOn = s.MelodyOn;
        Prefs.MelodyVolume = s.MelodyVolume;
        Player.MelodyVolume = (float)s.MelodyVolume;
        Player.CountIn = s.CountIn;
        Player.SwitchAtPhraseEnd = s.AtPhraseEnd;
        Prefs.ScoreOpacity = s.ScoreOpacity;
        if (s.BoxStyle is { } b && Enum.TryParse<BoxStyle>(b, out _)) Prefs.BoxStyle = b;
        Prefs.Save();
        _ = ApplySounds(Names.PartOrder);
    }

    internal void SaveCurrentSettings() { Prefs.Saved = CurrentSettings; Prefs.Save(); Notice = "설정 저장함"; Refresh(); }
    internal void LoadSavedSettings() { if (Prefs.Saved is { } s) { Apply(s); Notice = "설정 불러옴"; Refresh(); } }
    internal void ResetSettings() { Apply(AppSettings.Factory); Notice = "초기값으로 되돌림"; Refresh(); }

    BoxStyle CurrentBoxStyle => Enum.TryParse<BoxStyle>(Prefs.BoxStyle, out var b) ? b : BoxStyle.Thin;

    void SetBoxStyle(BoxStyle b) { Prefs.BoxStyle = b.ToString(); Prefs.Save(); Refresh(); }

    void BuildStaticMenus()
    {
        foreach (var b in Enum.GetValues<BoxStyle>())
        {
            var m = new MenuItem { Header = Names.Of(b), IsCheckable = true, Tag = b };
            m.Click += (_, _) => SetBoxStyle(b);
            MenuBoxStyle.Items.Add(m);
            BoxStyleCombo.Items.Add(new ComboBoxItem { Content = Names.Of(b), Tag = b });
        }
        foreach (var fit in Enum.GetValues<ScoreFit>())
        {
            var m = new MenuItem { Header = Names.Of(fit), Tag = fit };
            m.Click += (_, _) => SetFit(fit);
            MenuScoreFit.Items.Add(m);
            var b = new RadioButton { Content = Names.Of(fit), Tag = fit, GroupName = "Fit", FontSize = 12, Focusable = false, Style = (Style)FindResource("Segment"),
                ToolTip = fit switch { ScoreFit.Width => "창 너비에 맞춰 크게(휠로 넘김)", ScoreFit.Page => "악보 전체를 한 화면에", _ => "악보를 위아래로 나눠 양옆에 놓음(넘기지 않고 크게)" } };
            b.Checked += (_, _) => { if (!updating) SetFit(fit); };
            FitBox.Children.Add(b);
        }
        foreach (var d in Enum.GetValues<Dynamics>())
        {
            var r = d switch { Dynamics.Soft => DynSoft, Dynamics.Normal => DynNormal, _ => DynFull };
            r.ToolTip = Names.Explain(d);
        }
        DynDownButton.ToolTip = "반주 여리게 (↓)\n\n" + Names.AllExplained;
        DynUpButton.ToolTip = "반주 세게 (↑)\n\n" + Names.AllExplained;
    }

    /// <summary>악기 고르기 5개(찬양팀 악기 순서). "없음"이면 그 악기를 빼고 연주(건반은 반주의 중심이라 없음 없음)</summary>
    void BuildSoundCombos()
    {
        SoundsGrid.Children.Clear();
        SoundsGrid.RowDefinitions.Clear();
        soundCombos.Clear();
        var row = 0;
        foreach (var part in Names.PartOrder)
        {
            SoundsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = Names.Title(part), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 10, 4) };
            Grid.SetRow(label, row);
            SoundsGrid.Children.Add(label);
            var combo = new ComboBox { Margin = new Thickness(0, 4, 0, 4), Focusable = false };
            foreach (var c in Sounds.Menu(part))
                combo.Items.Add(new ComboBoxItem { Content = Bank.Available(c) ? c.Name : $"{c.Name} (음원 없음)", Tag = c });
            var p = part;
            combo.SelectionChanged += (_, _) =>
            {
                if (!updating && combo.SelectedItem is ComboBoxItem { Tag: SoundChoice c }) SetSound(p, c.Name);
            };
            Grid.SetRow(combo, row);
            Grid.SetColumn(combo, 1);
            SoundsGrid.Children.Add(combo);
            soundCombos[part] = combo;
            row++;
        }
    }

    // MARK: 패널

    void ApplyPanels()
    {
        bool side = Prefs.ShowSidebar && !worship, right = Prefs.ShowInspector && !worship;
        SidebarColumn.Width = new GridLength(side ? sidebarWidth : 0);
        Sidebar.Visibility = SidebarSplitter.Visibility = side ? Visibility.Visible : Visibility.Collapsed;
        InspectorColumn.Width = new GridLength(right ? inspectorWidth : 0);
        Inspector.Visibility = InspectorSplitter.Visibility = right ? Visibility.Visible : Visibility.Collapsed;
        MenuBar.Visibility = worship ? Visibility.Collapsed : Visibility.Visible;
        SidebarButton.IsEnabled = InspectorButton.IsEnabled = !worship;
        SidebarButton.ToolTip = Prefs.ShowSidebar ? "곡 목록 접기" : "곡 목록 펼치기";
        InspectorButton.ToolTip = Prefs.ShowInspector ? "오른쪽 패널 접기" : "오른쪽 패널 펼치기";
        MenuSidebar.IsChecked = Prefs.ShowSidebar;
        MenuInspector.IsChecked = Prefs.ShowInspector;
    }

    void ToggleSidebar()
    {
        if (worship) return;
        if (Prefs.ShowSidebar && SidebarColumn.ActualWidth > 40) sidebarWidth = SidebarColumn.ActualWidth;
        Prefs.ShowSidebar = !Prefs.ShowSidebar;
        ApplyPanels();
    }

    void ToggleInspector()
    {
        if (worship) return;
        if (Prefs.ShowInspector && InspectorColumn.ActualWidth > 40) inspectorWidth = InspectorColumn.ActualWidth;
        Prefs.ShowInspector = !Prefs.ShowInspector;
        ApplyPanels();
    }

    // MARK: 화면 맞추기

    string PositionLabel()
    {
        if (song is null) return "—";
        var paused = Player.IsPaused ? "일시 정지 · " : "";
        if (Player.IsCountingIn) return paused + "카운트…";
        if (Player.IsEnding) return paused + "엔딩";
        if (Player.CurrentBar is not int bar) return Player.IsPlaying ? paused + "…" : "정지";
        return $"{paused}{song.SectionName(bar)} · {bar}마디";
    }

    string? PendingLabel(Conductor? c)
    {
        if (song is null || c is null) return null;
        if (c.EndingRequested) return "이 마디를 마치고 엔딩";
        if (c.Pending is not { } p) return null;
        var bar = c.Order[p.Index];
        var when = p.AtPhraseEnd ? "프레이즈 끝에서" : "다음 마디에서";
        return $"{when} → {song.SectionName(bar)} {bar}마디 · 이후 {c.After(p)}";
    }

    static readonly Brush CellCurrent = Frozen(Color.FromArgb(0x59, 0x38, 0x8A, 0xDE)), CellNormal = Frozen(Color.FromArgb(0x14, 0x80, 0x80, 0x80)),
        CellTarget = Frozen(Color.FromRgb(0xF0, 0x9E, 0x26));
    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    void Refresh()
    {
        updating = true;
        try { RefreshCore(); }
        finally { updating = false; }
    }

    void RefreshCore()
    {
        var has = song is not null;
        var playing = Player.IsPlaying;
        var conductor = Player.Conductor;
        var pending = conductor?.Pending;
        int? target = pending is not null ? conductor!.Order[pending.Index] : null;

        // 제목
        if (song is null)
        {
            TitleText.Text = "kampala-반주앱";
            SubtitleText.Text = "곡을 고르세요";
            Title = "kampala-반주앱";
        }
        else
        {
            var n = Player.Transpose + Player.LiveShift;
            var key = Names.KeyName(song.Key, n);
            var shift = n == 0 ? "" : $" ({n:+0;-0})";
            TitleText.Text = song.Title;
            SubtitleText.Text = $"{key}조{shift} · {song.Bars.Count}마디";
            Title = $"{song.Title} — kampala-반주앱";
        }

        // 도구 줄
        var paused = Player.IsPaused;
        PlayButton.Content = playing && !paused ? "\uE769" : "\uE768";
        PlayButton.ToolTip = !playing ? "재생 (스페이스)" : paused ? "멈춘 곳에서 이어서 재생 (스페이스)" : "일시 정지 (스페이스)";
        StopButton.IsEnabled = playing;
        KeepAwake.Set(playing || worship);
        WorshipButton.IsEnabled = has || worship;
        WorshipButton.Content = worship ? "\uE73F" : "\uE740";
        WorshipButton.ToolTip = worship ? "예배 모드 끝내기 (F11)" : "예배 모드: 전체 화면에 악보만 크게 (F11)";
        var raise = Player.PendingShift;
        KeyUpButton.IsEnabled = playing;
        KeyUpButton.Content = raise == 0 ? "조 올리기 ▾" : $"조 +{raise} 예약 ▾";
        RaiseCancel.IsEnabled = raise != 0;
        KeyUpText.Text = song is null || raise == 0 ? "" : $"↑ 다음 구간부터 {Names.KeyName(song.Key, Player.Transpose + Player.LiveShift + raise)}조";
        SetNav.Visibility = setlist.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PreviousButton.IsEnabled = Neighbor(-1) is not null;
        PreviousButton.ToolTip = Neighbor(-1) is { } prev ? $"이전 곡: {prev.Title}" : "세트리스트의 끝입니다";
        NextButton.IsEnabled = Neighbor(1) is not null;
        NextButton.ToolTip = Neighbor(1) is { } n1 ? $"다음 곡: {n1.Title}" : "세트리스트의 끝입니다";
        // 예약이 있으면 안내가 가려지지 않게 화살표만
        NextButton.Content = Neighbor(1) is { } next && raise == 0 && Player.Conductor?.Pending is null ? new TextBlock { Text = $"다음: {next.Title} ›", TextTrimming = TextTrimming.CharacterEllipsis } : "›";
        FitBox.Visibility = score is not null ? Visibility.Visible : Visibility.Collapsed;
        foreach (RadioButton b in FitBox.Children) b.IsChecked = (ScoreFit)b.Tag == CurrentFit;
        foreach (MenuItem m in MenuScoreFit.Items) m.IsChecked = (ScoreFit)m.Tag == CurrentFit;
        PlayButton.IsEnabled = has;
        EndingButton.IsEnabled = playing;
        LoopButton.IsChecked = Player.Loop;
        CancelButton.IsEnabled = pending is not null;
        DynamicsBox.IsEnabled = has;
        DynText.Text = Names.Short(Player.Dynamics);
        DynText.ToolTip = Names.Explain(Player.Dynamics);
        DynDownButton.IsEnabled = Player.Dynamics != Dynamics.Soft;
        DynUpButton.IsEnabled = Player.Dynamics != Dynamics.Full;
        TempoBox.IsEnabled = has;
        TempoText.Text = has ? ((int)Math.Round(Player.Tempo)).ToString() : "—";
        TempoDownButton.IsEnabled = Player.Tempo > TempoMin;
        TempoUpButton.IsEnabled = Player.Tempo < TempoMax;
        SaveTempoButton.IsEnabled = SaveTempoButton2.IsEnabled = MenuSaveTempo.IsEnabled = TempoChanged;

        // 가운데
        SectionBar.Visibility = StatusBar.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        ScoreScroll.Visibility = has && score is not null ? Visibility.Visible : Visibility.Collapsed;
        GridScroll.Visibility = has && score is null ? Visibility.Visible : Visibility.Collapsed;
        EmptyView.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        EmptyText.Text = Prefs.SongFolder is null ? "곡 폴더를 고르면 왼쪽에 곡 목록이 나옵니다." : "왼쪽 목록에서 곡을 누르세요.";
        EmptyFolderButton.Visibility = Prefs.SongFolder is null ? Visibility.Visible : Visibility.Collapsed;
        EmptyError.Text = error ?? "";

        var currentSection = CurrentSection;
        for (var i = 0; i < SectionButtons.Children.Count; i++)
            if (SectionButtons.Children[i] is ToggleButton t) t.IsChecked = currentSection == i;
        SwitchBarEnd.IsChecked = !Player.SwitchAtPhraseEnd;
        SwitchPhraseEnd.IsChecked = Player.SwitchAtPhraseEnd;

        Score.CurrentBar = Player.CurrentBar;
        Score.TargetBar = target;
        Score.CueChosenBar = Player.CueBar;
        Score.Look = CurrentBoxStyle;
        Score.ScoreOpacity = Prefs.ScoreOpacity;
        if (Score.Fit != CurrentFit) { Score.Fit = CurrentFit; Score.InvalidateMeasure(); }
        Score.InvalidateVisual();
        foreach (var (bar, cell) in gridCells)
        {
            cell.Background = Player.CurrentBar == bar ? CellCurrent : CellNormal;
            cell.BorderBrush = target == bar ? CellTarget : Brushes.Transparent;
        }

        PositionText.Text = PositionLabel();
        var pend = PendingLabel(conductor);
        PendingText.Text = pend is null ? "" : "↳ " + pend;
        NoticeText.Text = error ?? Notice;
        NoticeText.Foreground = error is not null ? new SolidColorBrush(Color.FromRgb(0xD1, 0x34, 0x38)) : (Brush)FindResource("TextFillColorSecondaryBrush");

        // 오른쪽 패널
        InspectorPanel.IsEnabled = has;
        DynSoft.IsChecked = Player.Dynamics == Dynamics.Soft;
        DynNormal.IsChecked = Player.Dynamics == Dynamics.Normal;
        DynFull.IsChecked = Player.Dynamics == Dynamics.Full;
        DynExplain.Text = Names.Explain(Player.Dynamics);
        TempoSlider.Value = Math.Clamp(Math.Round(Player.Tempo), TempoMin, TempoMax);
        TempoSliderText.Text = ((int)Math.Round(Player.Tempo)).ToString();
        FileTempoText.Text = song is null ? "" : $"곡 파일: {(int)Math.Round(song.Tempo)}";
        MelodyCard.IsEnabled = song?.Melody is not null;
        MelodyOnSwitch.IsChecked = Player.MelodyOn;
        MelodyOnlySwitch.IsChecked = Player.MelodyOnly;
        MelodyVolumeSlider.Value = Prefs.MelodyVolume;
        MelodyVolumeText.Text = $"{(int)Math.Round(Prefs.MelodyVolume * 100)}%";
        TransposeBox.IsEnabled = !playing;
        TransposeText.Text = song is null ? "0" : $"{(Player.Transpose == 0 ? "0" : Player.Transpose.ToString("+0;-0"))} · {Names.KeyName(song.Key, Player.Transpose)}";
        CountInSwitch.IsChecked = Player.CountIn;
        IntroSwitch.IsChecked = Player.IntroOn;
        IntroSwitch.IsEnabled = song?.IntroBars is not null;
        SoundsCard.IsEnabled = !playing && !loadingSounds; // 재생 중 음원 교체는 소리가 끊길 수 있음
        foreach (var (part, combo) in soundCombos)
        {
            var name = Player.SoundOf(part).Name;
            var wanted = Prefs.SoundName(part);
            // 고른 이름을 보여 줌(파일이 없어 기본 음원으로 대신 연주해도 고른 것은 그대로, 맥과 같음)
            combo.SelectedItem = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((SoundChoice)i.Tag).Name == wanted)
                ?? combo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((SoundChoice)i.Tag).Name == name);
        }
        var style = CurrentBoxStyle;
        BoxStyleCombo.SelectedItem = BoxStyleCombo.Items.Cast<ComboBoxItem>().First(i => (BoxStyle)i.Tag == style);
        foreach (MenuItem m in MenuBoxStyle.Items) m.IsChecked = (BoxStyle)m.Tag == style;
        OpacitySlider.Value = Prefs.ScoreOpacity;
        OpacityText.Text = $"{(int)Math.Round(Prefs.ScoreOpacity * 100)}%";
        OpacityRow.IsEnabled = score is not null;

        settingsWindow?.Refresh();
    }

    void MenuPlay_Opened(object sender, RoutedEventArgs e)
    {
        var has = song is not null;
        MenuPlayStop.Header = !Player.IsPlaying ? "재생" : Player.IsPaused ? "이어서 재생" : "일시 정지";
        MenuStop.IsEnabled = MenuKeyUp.IsEnabled = Player.IsPlaying;
        MenuTap.IsEnabled = has;
        MenuPrevious.IsEnabled = Neighbor(-1) is not null;
        MenuNext.IsEnabled = Neighbor(1) is not null;
        MenuPlayStop.IsEnabled = has;
        MenuEnding.IsEnabled = Player.IsPlaying;
        MenuLoop.IsChecked = Player.Loop;
        MenuCancel.IsEnabled = Player.Conductor?.Pending is not null;
        MenuMelody.IsChecked = Player.MelodyOn;
        MenuMelody.IsEnabled = song?.Melody is not null;
        MenuTempoUp.IsEnabled = MenuTempoDown.IsEnabled = has;
    }

    // MARK: 단축키(맥 메뉴 단축키와 같음). 메뉴·펼친 목록이 열려 있으면 그쪽에 맡김

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || MenuBar.IsKeyboardFocusWithin || soundCombos.Values.Any(c => c.IsDropDownOpen) || BoxStyleCombo.IsDropDownOpen) return;
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, _ => e.Key };
        var mods = Keyboard.Modifiers;
        var handled = true;
        // 누르고 있어도 한 번만(템포 [ ] 는 반복). 반복 신호도 처리한 것으로 해 목록·버튼으로 넘어가지 않게 함
        var repeat = e.IsRepeat && key is not (Key.OemCloseBrackets or Key.OemOpenBrackets);
        void Once(Action a) { if (!repeat) a(); }
        if (mods == ModifierKeys.Control)
        {
            switch (key)
            {
                case Key.O: ChooseSongFolder(); break;
                case Key.S: SaveTempo(); break;
                case Key.OemComma: OpenSettings(); break;
                case Key.Left: Once(() => OpenNeighbor(-1)); break;
                case Key.Right: Once(() => OpenNeighbor(1)); break;
                default: handled = false; break;
            }
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.O) ChooseSongFile();
        else if (mods == (ModifierKeys.Control | ModifierKeys.Alt) && key == Key.S) ToggleSidebar();
        else if (mods == (ModifierKeys.Control | ModifierKeys.Alt) && key == Key.I) ToggleInspector();
        else if (mods == ModifierKeys.None && key == Key.F11) Once(() => { if (song is not null || worship) SetWorship(!worship); });
        else if (mods == ModifierKeys.None && song is not null)
        {
            switch (key)
            {
                case Key.Space: Once(TogglePlay); break;
                case Key.E: Once(() => { if (Player.IsPlaying) Player.EndSong(); }); break;
                case Key.L: Once(ToggleLoop); break;
                case Key.Escape: Once(() => { if (Player.Conductor?.Pending is not null) Player.CancelJump(); else SetWorship(false); }); break;
                case Key.M: Once(ToggleMelody); break;
                case Key.T: Once(TapForTempo); break;
                case Key.K: Once(CycleKeyUp); break;
                case Key.Right or Key.PageDown: Once(() => Perform(Prefs.RightPedal)); break;
                case Key.Left or Key.PageUp: Once(() => Perform(Prefs.LeftPedal)); break;
                case Key.OemCloseBrackets: NudgeTempo(1); break;
                case Key.OemOpenBrackets: NudgeTempo(-1); break;
                case Key.Up: Once(() => StepDynamics(1)); break;
                case Key.Down: Once(() => StepDynamics(-1)); break;
                case >= Key.D1 and <= Key.D9: Once(() => Player.TapSection(key - Key.D1)); break;
                case >= Key.NumPad1 and <= Key.NumPad9: Once(() => Player.TapSection(key - Key.NumPad1)); break;
                default: handled = false; break;
            }
        }
        else handled = false;
        if (handled) e.Handled = true;
    }

    // MARK: 버튼·메뉴

    void PlayStop_Click(object sender, RoutedEventArgs e) => TogglePlay();
    void Stop_Click(object sender, RoutedEventArgs e) => Player.Stop();
    void Tap_Click(object sender, RoutedEventArgs e) => TapForTempo();
    void KeyUp_Click(object sender, RoutedEventArgs e) => CycleKeyUp();
    void KeyUpMenu_Click(object sender, RoutedEventArgs e)
    {
        KeyUpButton.ContextMenu!.PlacementTarget = KeyUpButton;
        KeyUpButton.ContextMenu.Placement = PlacementMode.Bottom;
        KeyUpButton.ContextMenu.IsOpen = true;
    }
    void Raise1_Click(object sender, RoutedEventArgs e) { if (Player.PendingShift != 1) Player.RaiseKey(1); }
    void Raise2_Click(object sender, RoutedEventArgs e) { if (Player.PendingShift != 2) Player.RaiseKey(2); }
    void RaiseCancel_Click(object sender, RoutedEventArgs e) => Player.RaiseKey(Player.PendingShift);
    void Worship_Click(object sender, RoutedEventArgs e) => SetWorship(!worship);
    void Ending_Click(object sender, RoutedEventArgs e) => Player.EndSong();
    void LoopButton_Click(object sender, RoutedEventArgs e) { Player.Loop = LoopButton.IsChecked == true; Refresh(); }
    void MenuLoop_Click(object sender, RoutedEventArgs e) { Player.Loop = MenuLoop.IsChecked; Refresh(); }
    void Cancel_Click(object sender, RoutedEventArgs e) => Player.CancelJump();
    void MenuMelody_Click(object sender, RoutedEventArgs e) => ToggleMelody();
    void TempoUp_Click(object sender, RoutedEventArgs e) => NudgeTempo(1);
    void TempoDown_Click(object sender, RoutedEventArgs e) => NudgeTempo(-1);
    void SaveTempo_Click(object sender, RoutedEventArgs e) => SaveTempo();
    void DynUp_Click(object sender, RoutedEventArgs e) => StepDynamics(1);
    void DynDown_Click(object sender, RoutedEventArgs e) => StepDynamics(-1);
    void ToggleSidebar_Click(object sender, RoutedEventArgs e) => ToggleSidebar();
    void ToggleInspector_Click(object sender, RoutedEventArgs e) => ToggleInspector();
    void ChooseSongFolder_Click(object sender, RoutedEventArgs e) => ChooseSongFolder();
    void ChooseSongFile_Click(object sender, RoutedEventArgs e) => ChooseSongFile();
    void Reload_Click(object sender, RoutedEventArgs e) { SongListBox.ItemsSource = null; ReloadSongList(); }
    void Exit_Click(object sender, RoutedEventArgs e) => Close();
    void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();
    void TransposeUp_Click(object sender, RoutedEventArgs e) => Transpose(1);
    void TransposeDown_Click(object sender, RoutedEventArgs e) => Transpose(-1);

    void SwitchAt_Checked(object sender, RoutedEventArgs e)
    {
        if (updating) return;
        Player.SwitchAtPhraseEnd = SwitchPhraseEnd.IsChecked == true;
    }

    void DynRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (updating) return;
        Player.Dynamics = sender == DynSoft ? Dynamics.Soft : sender == DynNormal ? Dynamics.Normal : Dynamics.Full;
        Refresh();
    }

    void TempoSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updating || song is null) return;
        Player.Tempo = Math.Round(e.NewValue);
        Refresh();
    }

    void MelodyOn_Click(object sender, RoutedEventArgs e) { Player.MelodyOn = MelodyOnSwitch.IsChecked == true; Refresh(); }
    void MelodyOnly_Click(object sender, RoutedEventArgs e) { Player.MelodyOnly = MelodyOnlySwitch.IsChecked == true; Refresh(); }

    void MelodyVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updating) return;
        Prefs.MelodyVolume = e.NewValue;
        Player.MelodyVolume = (float)e.NewValue;
        MelodyVolumeText.Text = $"{(int)Math.Round(e.NewValue * 100)}%";
    }

    void CountIn_Click(object sender, RoutedEventArgs e) { Player.CountIn = CountInSwitch.IsChecked == true; Refresh(); }
    void Intro_Click(object sender, RoutedEventArgs e) { Player.IntroOn = IntroSwitch.IsChecked == true; Write("인트로", "introOn", Player.IntroOn ? "true" : "false"); Refresh(); }

    void BoxStyleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!updating && BoxStyleCombo.SelectedItem is ComboBoxItem { Tag: BoxStyle b }) SetBoxStyle(b);
    }

    void Opacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updating) return;
        Prefs.ScoreOpacity = e.NewValue;
        OpacityText.Text = $"{(int)Math.Round(e.NewValue * 100)}%";
        Score.ScoreOpacity = e.NewValue;
        Score.InvalidateVisual();
    }

    void OpenSettings()
    {
        if (settingsWindow is { IsLoaded: true }) { settingsWindow.Activate(); return; }
        settingsWindow = new SettingsWindow(this) { Owner = this };
        settingsWindow.Closed += (_, _) => { settingsWindow = null; Prefs.Save(); };
        settingsWindow.Show();
    }

    void DynamicsHelp_Click(object sender, RoutedEventArgs e)
    {
        if (helpWindow is { IsLoaded: true }) { helpWindow.Activate(); return; }
        helpWindow = new DynamicsHelpWindow { Owner = this };
        helpWindow.Closed += (_, _) => helpWindow = null;
        helpWindow.Show();
    }

    void About_Click(object sender, RoutedEventArgs e)
    {
        var v = typeof(MainWindow).Assembly.GetName().Version;
        if (MessageBox.Show(this,
            $"kampala-반주앱 (윈도우) {v?.ToString(3)}\n\n" +
            "기본 음원: GeneralUser GS v2.0.3 — S. Christian Collins\n" +
            "소리 합성: MeltySynth (MIT) — Nobuaki Tanaka, sfizz 1.2.3 (BSD-2) — SFZTools\n" +
            "Salamander 그랜드(따로 받는 음원, CC-BY): Accurate-Salamander V6.3, 원본 Salamander Grand Piano — Alexander Holm\n" +
            "소리 출력: NAudio (MIT) — Mark Heath\n\n" +
            $"소리 장치: {Player.Engine.SampleRate}Hz\n\n" +
            "GeneralUser GS·sfizz 라이선스 전문을 보려면 [예]를 누르세요.",
            "kampala-반주앱 정보", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
        {
            static string Read(string name)
            {
                using var s = typeof(SoundBank).Assembly.GetManifestResourceStream(name);
                return s is null ? "" : new StreamReader(s).ReadToEnd();
            }
            var text = Read("GeneralUser-GS-LICENSE.txt") + "\n\n\n" + Read("sfizz-LICENSES.txt");
            var w = new Window
            {
                Title = "라이선스", Width = 640, Height = 560, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    FontFamily = new FontFamily("Consolas"), Margin = new Thickness(12) },
            };
            w.Show();
        }
    }

    internal bool IsPlaying => Player.IsPlaying;
}
