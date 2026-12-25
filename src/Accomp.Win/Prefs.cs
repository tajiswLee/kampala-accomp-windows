using System.IO;
using System.Text.Json;
using Kampala.Accomp.Core;

namespace Kampala.Accomp.Win;

/// <summary>
/// 앱 설정 한 벌(맥 AppSettings와 같은 항목). "설정 초기화"는 Factory, "현재 설정 저장/불러오기"는 Prefs.Saved에 둠.
/// 템포·조옮김·인트로는 곡 파일에 저장되므로 빠짐
/// </summary>
public sealed record AppSettings(
    string Lead, string Piano, string Bass, string Pad, string Drums,
    int Dynamics, bool MelodyOn, double MelodyVolume, bool CountIn, bool AtPhraseEnd, double ScoreOpacity, string? BoxStyle)
{
    /// <summary>초기값(맥과 같음, 사용자 지정 11/28): 가이드 멜로디 피아노(YDP), 반주법 풀, 가이드 멜로디·카운트인 켬</summary>
    public static readonly AppSettings Factory = new(
        Sounds.Default(Part.Melody).Name, Sounds.Default(Part.Piano).Name, Sounds.Default(Part.Bass).Name,
        Sounds.Default(Part.Pad).Name, Sounds.Default(Part.Drums).Name,
        (int)Core.Dynamics.Full, true, 1, true, false, 0.6, nameof(Win.BoxStyle.Thin));
}

/// <summary>
/// 앱 설정 파일: %APPDATA%\kampala-반주앱\settings.json. 맥 UserDefaults 자리.
/// 악기 음원·멜로디 크기·악보 배경·칸 모양·폴더·패널은 마지막 값, 반주법·멜로디 켬·카운트인은 켤 때마다 초기값(맥과 같음)
/// </summary>
public sealed class Prefs
{
    public string? SongFolder { get; set; }
    public string Lead { get; set; } = AppSettings.Factory.Lead;
    public string Piano { get; set; } = AppSettings.Factory.Piano;
    public string Bass { get; set; } = AppSettings.Factory.Bass;
    public string Pad { get; set; } = AppSettings.Factory.Pad;
    public string Drums { get; set; } = AppSettings.Factory.Drums;
    public double MelodyVolume { get; set; } = 1;
    public double ScoreOpacity { get; set; } = 0.6;
    public string BoxStyle { get; set; } = nameof(Win.BoxStyle.Thin);
    /// <summary>악보 맞춤: 너비·한눈에·두 단</summary>
    public string ScoreFit { get; set; } = nameof(Core.ScoreFit.Width);
    /// <summary>페달 동작: 오른쪽(→·Page Down), 왼쪽(←·Page Up)</summary>
    public string RightPedal { get; set; } = nameof(PedalAction.NextSection);
    public string LeftPedal { get; set; } = nameof(PedalAction.RepeatSection);
    /// <summary>그날 부를 곡 순서(파일 이름)</summary>
    public List<string> Setlist { get; set; } = [];
    /// <summary>악기 라이브러리 폴더. 비어 있으면 기본 폴더</summary>
    public string SoundBankFolder { get; set; } = "";
    /// <summary>true면 새 기본 건반(Salamander, 12/16)으로 이미 한 번 바꿈. 예전 설정 파일에는 예전 기본값 YDP가 늘 적혀 있어 기본값만 바꿔서는 안 바뀜</summary>
    public bool PianoDefaultMoved { get; set; }
    public AppSettings? Saved { get; set; }
    public bool ShowSidebar { get; set; } = true;
    public bool ShowInspector { get; set; } = true;
    public double Width { get; set; } = 1280;
    public double Height { get; set; } = 840;
    public bool Maximized { get; set; }

    static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "kampala-반주앱");
    static string FilePath => Path.Combine(Folder, "settings.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Prefs Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Prefs>(File.ReadAllText(FilePath), Json) ?? new(); }
        catch { /* 망가진 설정은 버리고 기본값 */ }
        return new();
    }

    public void Save()
    {
        try { Directory.CreateDirectory(Folder); File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json)); }
        catch { /* 저장 실패는 다음 실행에서 기본값이 될 뿐 */ }
    }

    /// <summary>예전 기본 건반(YDP)을 쓰던 설정을 새 기본 건반으로 한 번만 바꿈. 새 음원이 없는 PC는 그대로 두고, 바꾼 뒤 YDP를 다시 고르면 그것을 지킴</summary>
    public void MoveOldDefaultPiano(Func<SoundChoice, bool> available)
    {
        var now = Sounds.Default(Part.Piano);
        if (PianoDefaultMoved || !available(now)) return;
        if (Piano == "YDP 그랜드") Piano = now.Name;
        PianoDefaultMoved = true;
        Save();
    }

    public string SoundName(Part p) => p switch
    {
        Part.Melody => Lead, Part.Piano => Piano, Part.Bass => Bass, Part.Pad => Pad, _ => Drums,
    };

    public void SetSoundName(Part p, string name)
    {
        switch (p)
        {
            case Part.Melody: Lead = name; break;
            case Part.Piano: Piano = name; break;
            case Part.Bass: Bass = name; break;
            case Part.Pad: Pad = name; break;
            default: Drums = name; break;
        }
    }
}

/// <summary>악보 위 마디 칸 모양(맥 BoxStyle과 같음). 기능은 모두 같음</summary>
public enum BoxStyle { Classic, Thin, Corner, Strip, Tile }

public static class Names
{
    public static string Of(BoxStyle s) => s switch
    {
        BoxStyle.Classic => "기존 (진한 테두리)",
        BoxStyle.Thin => "얇은 선",
        BoxStyle.Corner => "모서리 표시",
        BoxStyle.Strip => "아래 띠",
        _ => "교대 바탕",
    };

    public static string Of(ScoreFit f) => f switch { ScoreFit.Width => "너비 맞춤", ScoreFit.Page => "한눈에", _ => "두 단" };

    public static string Of(PedalAction a) => a switch
    {
        PedalAction.PlayPause => "재생 / 일시 정지",
        PedalAction.NextSection => "다음 구간으로",
        PedalAction.RepeatSection => "지금 구간 한 번 더",
        PedalAction.Cue => "시작 지점(▶)으로",
        PedalAction.Ending => "엔딩",
        PedalAction.KeyUp => "다음 구간부터 반음 올리기",
        PedalAction.NextSong => "세트리스트 다음 곡",
        PedalAction.PreviousSong => "세트리스트 이전 곡",
        _ => "쓰지 않음",
    };

    public static string Short(Dynamics d) => d switch { Dynamics.Soft => "소프트", Dynamics.Normal => "보통", _ => "풀" };

    /// <summary>한 줄 설명(맥 DynamicsHelp.swift와 같은 글)</summary>
    public static string Explain(Dynamics d) => d switch
    {
        Dynamics.Soft => "소프트: 건반은 화음을 길게 한 번, 베이스·드럼은 쉼, 패드는 조금 크게. 누르는 세기 −14",
        Dynamics.Normal => "보통(기준): 건반 오른손 2박마다·왼손 8분음 펼침, 베이스 근음, 드럼 하이햇·킥·사이드 스틱",
        _ => "풀: 건반 오른손 매 박, 베이스가 마디 끝에서 옥타브 위로 밀어 줌, 드럼 라이드·킥·스네어. 누르는 세기 +14",
    };

    public static string AllExplained =>
        "반주 세기는 볼륨이 아니라 반주 방식입니다(다음 마디부터 적용).\n" +
        string.Join("\n", Enum.GetValues<Dynamics>().Select(Explain));

    /// <summary>악기 메뉴 순서와 이름(찬양팀 악기 순서)</summary>
    public static readonly Part[] PartOrder = [Part.Melody, Part.Piano, Part.Bass, Part.Pad, Part.Drums];

    public static string Title(Part p) => p switch
    {
        Part.Melody => "가이드 멜로디", Part.Piano => "건반", Part.Bass => "베이스", Part.Pad => "패드", _ => "드럼",
    };

    public static string KeyName(string key, int shift)
    {
        if (Chord.Parse(key) is not { } c) return key;
        string[] names = ["C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B"];
        return names[(c.Root + shift + 120) % 12] + (key.EndsWith('m') ? "m" : "");
    }
}
