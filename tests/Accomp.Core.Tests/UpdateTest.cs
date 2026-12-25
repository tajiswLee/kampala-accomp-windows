using Kampala.Accomp.Core;

namespace Kampala.Accomp.Core.Tests;

/// <summary>0.2에서 맥(12/25)으로부터 옮긴 기능: 페르마타, 코드 종류, 카운트인, 일시 정지, 늦은 필인, 조 올리기, 탭 템포, 악보 맞춤, 곡 파일 점검(안드로이드 UpdateTest와 같음)</summary>
public class UpdateTest
{
    static Song Make(string[] bars, string[]? melody = null, Song.Section[]? sections = null, params Fermata[] fermatas) => new()
    {
        Key = "C", Tempo = 60, Sections = [.. sections ?? [new("절", 1)]], Bars = [.. bars], Order = [[1, bars.Length]],
        Melody = melody?.ToList(), Fermatas = [.. fermatas],
    };
    static string[] Same(int n, string s = "C . . .") => Enumerable.Repeat(s, n).ToArray();
    static bool On(Scheduler.Event e) => e.Status == 0x90;
    static Scheduler Sched(Song s) => new(s, 1000, 0, countIn: false, dynamics: Dynamics.Full, melodyOn: true, random: new Random(1));
    const int Bass = (int)Part.Bass, Pad = (int)Part.Pad, Mel = (int)Part.Melody, Drums = (int)Part.Drums;

    [Fact]
    public void ChordKinds()
    {
        static IReadOnlyList<int> Iv(string s) => Chord.Parse(s)!.Intervals;
        Assert.Equal([0, 4, 7, 11], Iv("CM7")); Assert.Equal([0, 4, 7, 14], Iv("C2")); Assert.Equal([0, 7], Iv("C5"));
        Assert.Equal([0, 4, 7, 10, 13], Iv("G7(b9)")); Assert.Equal([0, 3, 6, 9], Iv("Bdim7")); Assert.Equal([0, 5, 7], Iv("Gsus"));
        Assert.Equal([4, 10, 14, 21], Chord.Parse("G9(13)")!.HandIntervals);
        foreach (var c in new[] { "G9(13)", "Dm11", "C13", "B7(#9)" })
            for (var t = 0; t < 12; t++)
                Assert.Contains(new Arranger().Notes(new Bar(c + " . . ."), t), n => n.Part == Part.Piano && n.Note >= 55); // 오른손이 비지 않음
    }

    [Fact]
    public void FermataPlacement()
    {
        static List<Hold> H(string bar, string? melody, params Fermata[] f) => Make([bar], melody is null ? null : [melody], null, f).Holds(1);
        Assert.Equal([new Hold(1, 2, 1)], H("Ab . Db", "C5:4 Eb5:4 Db5:4", new Fermata(1, 2)));
        Assert.Equal([new Hold(2, 3, 2)], H("Ab . Db", "C5:2.", new Fermata(1, 2, 2)));
        Assert.Equal([new Hold(0, 3, 1)], H("C . .", "r:2.", new Fermata(1, 1)));
        Assert.Equal([new Hold(2, 3, 1), new Hold(0, 1, 1)], H("Ab . Db", null, new(1, 1), new(1, 3), new(1, 9), new(1, 2, 0), new(7, 1)));
    }

    [Fact]
    public void CountInFollowsMeter()
    {
        Assert.Equal(3, Make(Same(3, "C . .")).CountInBeats(1));
        Assert.Equal(3, Make(["C", "C . . .", "C . . ."]).CountInBeats(1));
        Assert.Equal(4, Make(["C . . .", "C .", "C . . .", "C . . ."]).CountInBeats(2)); // 중간에 2/4로 바뀐 마디
        Assert.Equal(3, new Scheduler(Make(Same(2, "C . .")), 1000, 0).Due(3000).Count(e => e.Channel == Scheduler.ClickChannel && On(e)));
    }

    [Fact]
    public void PauseAndResumeKeepTheBeat()
    {
        var s = Sched(Make(["C . . .", "F . . ."], ["C5:1", "A4:1"]));
        var sounding = new HashSet<(int, int)>();
        void Play(List<Scheduler.Event> l) { foreach (var e in l) if (On(e)) sounding.Add((e.Channel, e.Data1)); else sounding.Remove((e.Channel, e.Data1)); }
        Play(s.Due(1500));
        Assert.Contains(sounding, k => k.Item1 == Mel); Assert.Contains(sounding, k => k.Item1 == Pad);
        Play(s.Pause());
        Assert.Empty(sounding); // 멈추면 남는 음이 없음
        s.Resume(9000);         // 1.5박에서 멈췄다가 9000에서 이어 감
        s.CatchUp(9000);
        var rest = s.Due(20000);
        var again = rest.Where(e => On(e) && e.Frame == 9000).Select(e => e.Channel).ToHashSet();
        Assert.Contains(Mel, again); Assert.Contains(Pad, again); Assert.DoesNotContain(Drums, again);
        Assert.Equal(4000 + 7500, rest.First(e => e.Channel == Mel && e.Data1 == 81 && On(e)).Frame); // 2마디 첫 음
        Play(rest);
        Assert.Empty(sounding);
    }

    [Fact]
    public void LateTickShiftsInsteadOfBursting()
    {
        var s = Sched(Make(Same(4), Same(4, "C5:4 D5:4 E5:4 F5:4")));
        s.Due(1100);
        s.CatchUp(5000); // 4초 멈춤
        var next = s.Due(5150).Concat(s.Due(6200)).ToList();
        Assert.All(next, e => Assert.True(e.Frame >= 5000));
        Assert.Single(next, e => e.Channel == Mel && On(e) && e.Data1 == 88); // 3박 E5(한 옥타브 위)가 한 번
    }

    [Fact]
    public void LateRequestAddsFillAndCancelRemovesIt()
    {
        int[] toms = [50, 47, 45, 43];
        var s = Sched(Make(Same(8)));
        s.Due(1000);
        s.Conductor.Request(5, false); s.RequestChanged();
        s.Conductor.Request(5, false); s.RequestChanged(); // 취소
        Assert.DoesNotContain(s.Due(3990), e => e.Channel == Drums && On(e) && toms.Contains(e.Data1));
        var t = Sched(Make(Same(8)));
        t.Due(1000);
        t.Conductor.Request(5, false); t.RequestChanged();
        var hits = t.Due(3990).Where(e => e.Channel == Drums && On(e)).ToList();
        Assert.Equal(4, hits.Count(e => toms.Contains(e.Data1)));
        Assert.DoesNotContain(hits, e => e.Data1 == 51 && e.Frame > 2990); // 마지막 박 라이드는 필인으로 바뀜
        t.Due(4100);
        Assert.Equal(5, t.LabelAt(4000));
    }

    [Fact]
    public void RaiseKeyAtNextSection()
    {
        var s = Sched(Make(Same(4), null, [new("A", 1), new("B", 3)]));
        s.Due(100);
        s.RaiseKey(1); Assert.Equal(1, s.PendingShift);
        s.RaiseKey(2); Assert.Equal(2, s.PendingShift);
        var bass = s.Due(16000).Where(e => e.Channel == Bass && On(e) && e.Data1 < 45).ToList();
        Assert.All(bass, e => Assert.Equal(e.Frame < 8000 ? 36 : 38, e.Data1));
        Assert.Contains(bass, e => e.Data1 == 38);
        Assert.Equal((2, 0), (s.LiveShift, s.PendingShift));
    }

    [Fact]
    public void MuteMelodyDropsRestOfBar()
    {
        var s = Sched(Make(Same(1), ["C5:4 D5:4 E5:4 F5:4"]));
        s.Due(1100); s.MelodyOn = false; s.MuteMelody();
        Assert.DoesNotContain(s.Due(6000), e => e.Channel == Mel && On(e));
    }

    [Fact]
    public void NextSection()
    {
        var c = new Conductor(Make(Same(4), null, [new("A", 1), new("B", 3)]));
        Assert.Equal(1, c.NextSectionBar); c.Next(); Assert.Equal(3, c.NextSectionBar); c.Next(); c.Next(); Assert.Null(c.NextSectionBar);
        while (c.Next() is not null) { }
        Assert.Null(c.NextSectionBar);
    }

    [Fact]
    public void Taps()
    {
        var t = new TapTempo();
        Assert.Null(t.Tap(0)); Assert.Null(t.Tap(0.75)); Assert.Equal(80, t.Tap(1.5)!.Value, 6);
        Assert.Null(t.Tap(10));
    }

    [Theory]
    [InlineData("\"order\":[],\"bars\":[\"C .\"]", "비어")]
    [InlineData("\"order\":[[1,3]],\"bars\":[\"C .\"]", "1~1마디")]
    [InlineData("\"order\":[[1,1]],\"bars\":[\" \"]", "1마디가 비어")]
    [InlineData("\"sections\":[{\"name\":\"A\",\"start\":2},{\"name\":\"B\",\"start\":1}],\"order\":[[1,2]],\"bars\":[\"C .\",\"C .\"]", "구간")]
    [InlineData("\"order\":[[1,1]],\"bars\":[\"C .\"],\"barBoxes\":[[0,1]]", "숫자 4개")]
    public void BadFilesExplainWhy(string rest, string why) =>
        Assert.Contains(why, Assert.Throws<Song.FileError>(() => Song.Parse("{\"title\":\"t\",\"key\":\"C\",\"tempo\":72," + rest + "}")).Message);

    [Fact]
    public void Layout()
    {
        var p = new ScoreLayout(ScoreFit.Page, 1.4, 1000, 700, null);
        Assert.Equal(500, p.Width, 6); Assert.Equal(250, p.Columns[0].X, 6);
        var b = new ScoreLayout(ScoreFit.Columns, 1.4, 1000, 700, 0.5).Box([0, 0.6, 0.5, 0.7]);
        Assert.True(b.X > 500 && b.Y > 0 && b.Y + b.Height < 700);
        // 줄 사이(0.4~0.6)에 가사(0.42~0.48)가 있으면 그 아래 빈 곳에서 나눔
        var split = ScoreLayout.Split([[0, 0.2, 1, 0.4], [0, 0.6, 1, 0.8]], 200, 1000, (y0, n) =>
            Enumerable.Range(0, n * 200).Select(i => (byte)(y0 + i / 200 is >= 420 and <= 480 ? 0 : 255)).ToArray());
        Assert.InRange(split!.Value, 0.5, 0.6);
    }
}
