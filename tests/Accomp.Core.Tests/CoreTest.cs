using Kampala.Accomp.Core;

namespace Kampala.Accomp.Core.Tests;

public class CoreTest
{
    [Fact]
    public void AllTestSongsLoad()
    {
        foreach (var name in TestSongs.Names())
        {
            var song = TestSongs.Load(name);
            Assert.NotEmpty(song.Bars);
            Assert.NotEmpty(song.PlayOrder);
        }
    }

    [Fact]
    public void MeasuresNumberMustBeSequential()
    {
        var json = """{"format":1,"title":"t","key":"C","tempo":72,"transpose":0,"sections":[{"name":"A","start":1}],"order":[[1,2]], "measures":[{"n":1,"bar":"C . . ."},{"n":3,"bar":"G . . ."}]}""";
        var e = Assert.Throws<Song.FileError>(() => Song.Parse(json));
        Assert.Contains("2번째 마디 번호", e.Message);
    }

    [Fact]
    public void MeasuresWithoutAllBoxesHaveNoBoxes()
    {
        var json = """{"format":1,"title":"t","key":"C","tempo":72,"transpose":0,"sections":[],"order":[[1,2]], "measures":[{"n":1,"bar":"C . . .","box":[0,0,0.5,0.1]},{"n":2,"bar":"G . . ."}]}""";
        var s = Song.Parse(json);
        Assert.Null(s.BarBoxes);
        Assert.Null(s.Melody);
        Assert.Equal(["C . . .", "G . . ."], s.Bars);
    }

    [Fact]
    public void ParsesMelodyTokens()
    {
        Assert.Equal((61, 0.75, true), MelodyNote.ParseToken("C#4:8.~")!.Value);
        Assert.Equal((null, 1.0, false), MelodyNote.ParseToken("r:4")!.Value);
        Assert.Null(MelodyNote.ParseToken("H4:4"));
    }

    [Fact]
    public void SaveValueChangesOnlyOneValue()
    {
        var path = Path.GetTempFileName();
        var text = "{\r\n  \"tempo\": 77,\r\n  \"transpose\" : 0, \"key\": \"A\", \"title\": \"tempo\", \"order\": [[1, 1]], \"bars\": [\"A .\"]\r\n}";
        File.WriteAllText(path, text);
        Song.SaveValue("tempo", "85", path);
        Assert.Equal(text.Replace("77", "85"), File.ReadAllText(path));
        Song.SaveValue("introOn", "true", path); // 없던 항목은 새로 넣음
        Assert.True(Song.Load(path).IntroOn);
        var before = File.ReadAllText(path);
        Assert.Throws<Song.FileError>(() => Song.SaveValue("tempo", "7000", path)); // 읽을 수 없게 될 값은 쓰지 않음
        Assert.Equal(before, File.ReadAllText(path));
        File.Delete(path);
    }

    [Fact]
    public void CueStartBeatSkipsToNoteAfterLastRest()
    {
        var json = """{"format":1,"title":"t","key":"C","tempo":72,"transpose":0,"sections":[],"order":[[1,1]], "measures":[{"n":1,"bar":"C . . .","melody":"G4:2 r:4 r:8 D4:8"}],"cues":[{"bar":1,"name":"주가"}]}""";
        var s = Song.Parse(json);
        Assert.Equal(3, s.StartBeat(s.Cues![0]));
        Assert.Equal(0.5, s.LeadingRest(1, 3));
        Assert.Equal(0, s.TrailingRest(1));
    }
}
