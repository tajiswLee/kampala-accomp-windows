namespace Kampala.Accomp.Core;

/// <summary>고를 수 있는 음원 하나. File이 null이면 exe에 든 GeneralUser GS. GainDb는 Gains(측정값)</summary>
public sealed record SoundChoice(string Name, string? File, int Program, float GainDb, bool Percussion = false, bool Off = false)
{
    public static readonly SoundChoice None = new("없음", null, 0, 0, Off: true);
}

/// <summary>
/// 악기 메뉴 5개(Q30). 맥 Player.pianos·pads·leads·basses·drumKits와 같은 목록·순서(안드로이드 Sounds와 같음).
/// 맥 내장 음원(gs_instruments.dls)은 윈도우에 없어 그 자리는 GeneralUser로 바꿈(이름에 표시).
/// 크기(dB)는 tools/Calibrate가 MeltySynth로 재서 쓴 Gains 값
/// </summary>
public static class Sounds
{
    const string TOH = "TimbresOfHeaven.sf2", MS = "MuseScore_General.sf2";

    public static readonly IReadOnlyList<SoundChoice> Pianos =
    [
        new("기본 피아노 (GeneralUser)", null, 0, Gains.Piano[0]),
        new("업라이트 KW", "UprightPianoKW-20220221.sf2", 0, Gains.Piano[1]),
        new("업라이트 KW 밝은 소리", "UprightPianoKW-Bright.sf2", 0, Gains.Piano[2]),
        new("MuseScore 그랜드", MS, 0, Gains.Piano[3]),
        new("YDP 그랜드", "YDP-Grand.sf2", 0, Gains.Piano[4]),
        new("Salamander 그랜드 (sfz)", "AccurateSalamander-V6.3/sfz_live/Accurate-SalamanderGrandPiano_flat.Recommended.sfz", 0, Gains.Piano[5]),
        new("TOH 콘서트 그랜드", TOH, 0, Gains.Piano[6]),
        new("TOH 나일론 기타", TOH, 24, Gains.Piano[7]),
        new("TOH 스틸 기타", TOH, 25, Gains.Piano[8]),
        new("스패니시 클래식 기타", "SpanishClassicalGuitar.sf2", 0, Gains.Piano[9]),
        new("FSBS 일렉 기타 클린", "EGuitarFSBS-clean-small.sf2", 0, Gains.Piano[10]),
        new("FSBS 일렉 기타 재즈", "EGuitarFSBS-jazz-small.sf2", 0, Gains.Piano[11]),
    ];
    public static readonly IReadOnlyList<SoundChoice> Pads =
    [
        new("웜 패드 (GeneralUser)", null, 89, Gains.Pad[0]),
        new("웜 패드 (MuseScore)", MS, 89, Gains.Pad[1]),
        new("느린 스트링 (MuseScore)", MS, 49, Gains.Pad[2]),
        new("뉴에이지 패드", "Pad-NewAge.sf2", 0, Gains.Pad[3]),
        new("콰이어 패드", "Pad-Choir.sf2", 0, Gains.Pad[4]),
        new("스윕 패드", "Pad-Sweep.sf2", 0, Gains.Pad[5]),
        new("보우드 패드", "Pad-Bowed.sf2", 0, Gains.Pad[6]),
        new("신스 스트링", "Strings-Synth2.sf2", 0, Gains.Pad[7]),
        new("웜 스트링 (TOH)", TOH, 89, Gains.Pad[8]),
        new("느린 스트링 (TOH)", TOH, 49, Gains.Pad[9]),
        new("스윕 패드 (TOH)", TOH, 95, Gains.Pad[10]),
        SoundChoice.None,
    ];
    public static readonly IReadOnlyList<SoundChoice> Leads =
    [
        new("플루트 (GeneralUser)", null, 73, Gains.Lead[0]),
        new("플루트 (TOH)", TOH, 73, Gains.Lead[1]),
        new("피아노 (YDP 그랜드)", "YDP-Grand.sf2", 0, Gains.Lead[2]),
        new("피아노 (GeneralUser)", null, 0, Gains.Lead[3]),
        new("바이올린 (TOH)", TOH, 40, Gains.Lead[4]),
        new("오보에 (MuseScore)", MS, 68, Gains.Lead[5]),
        new("클라리넷 (MuseScore)", MS, 71, Gains.Lead[6]),
    ];
    public static readonly IReadOnlyList<SoundChoice> Basses =
    [
        new("핑거 베이스 (GeneralUser)", null, 33, Gains.Bass[0]),
        new("피크 베이스 (GeneralUser)", null, 34, Gains.Bass[1]),
        new("프렛리스 베이스 (GeneralUser)", null, 35, Gains.Bass[2]),
        new("콘트라베이스 (GeneralUser)", null, 32, Gains.Bass[3]),
        new("핑거 베이스 (MuseScore)", MS, 33, Gains.Bass[4]),
        new("일렉 베이스 (TOH)", TOH, 33, Gains.Bass[5]),
        new("콘트라베이스 (TOH)", TOH, 32, Gains.Bass[6]),
        SoundChoice.None,
    ];
    public static readonly IReadOnlyList<SoundChoice> DrumKits =
    [
        new("스탠다드 (GeneralUser)", null, 0, Gains.Drums[0], Percussion: true),
        new("룸 (GeneralUser)", null, 8, Gains.Drums[1], Percussion: true),
        new("재즈 (GeneralUser)", null, 32, Gains.Drums[2], Percussion: true),
        new("브러시 (GeneralUser)", null, 40, Gains.Drums[3], Percussion: true),
        new("스탠다드 (MuseScore)", MS, 0, Gains.Drums[4], Percussion: true),
        new("룸 (MuseScore)", MS, 8, Gains.Drums[5], Percussion: true),
        new("스탠다드 (TOH)", TOH, 0, Gains.Drums[6], Percussion: true),
        new("브러시 (TOH)", TOH, 40, Gains.Drums[7], Percussion: true),
        SoundChoice.None,
    ];

    /// <summary>악기 메뉴(가이드 멜로디 · 건반 · 베이스 · 패드 · 드럼 순)</summary>
    public static IReadOnlyList<SoundChoice> Menu(Part part) => part switch
    {
        Part.Melody => Leads, Part.Piano => Pianos, Part.Bass => Basses, Part.Pad => Pads, _ => DrumKits,
    };

    /// <summary>초기값(맥과 같음): 멜로디 피아노(YDP) · 건반 Salamander 그랜드(sfz, 사용자 선택 12/16) · 핑거 베이스 · 느린 스트링(MuseScore) · 스탠다드 드럼</summary>
    public static SoundChoice Default(Part part) => part switch
    {
        Part.Melody => Leads[2], Part.Piano => Pianos[5], Part.Bass => Basses[0], Part.Pad => Pads[2], _ => DrumKits[0],
    };

    /// <summary>Default의 메뉴 안 위치(측정 도구용)</summary>
    public static int DefaultIndex(Part part) => part switch
    {
        Part.Melody => 2, Part.Piano => 5, Part.Bass => 0, Part.Pad => 2, _ => 0,
    };
}
