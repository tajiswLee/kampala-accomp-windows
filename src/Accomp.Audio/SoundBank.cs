using Kampala.Accomp.Core;
using MeltySynth;

namespace Kampala.Accomp.Audio;

/// <summary>
/// 음원 파일(sf2) 읽기와 캐시(sfz는 Engine이 sfizz로 바로 읽음). 기본 음원 GeneralUser GS v2.0.3(S. Christian Collins, 소프트웨어 포함 허용 라이선스:
/// Resources/GeneralUser-GS-LICENSE.txt)은 exe 안에 들어 있다. 추가 음원은 악기 라이브러리 폴더에서 읽는다(TOH는 재배포 금지라 exe에 넣지 않음)
/// </summary>
public sealed class SoundBank
{
    /// <summary>기본 악기 라이브러리 폴더: 윈도우 %APPDATA%\kampala-반주앱\SoundBanks (기존 윈도우판과 같음)</summary>
    public static string DefaultFolder => OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library/Application Support/AccompMac/SoundBanks")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "kampala-반주앱", "SoundBanks");

    public string Folder { get; set; } = DefaultFolder;
    readonly Dictionary<string, SoundFont> cache = [];
    readonly object gate = new();

    static SoundFont LoadBuiltIn()
    {
        using var s = typeof(SoundBank).Assembly.GetManifestResourceStream("GeneralUser-GS.sf2")
            ?? throw new InvalidOperationException("기본 음원이 exe에 없습니다.");
        return new SoundFont(s);
    }

    /// <summary>파일 이름(null이면 기본 음원)의 전체 경로. 기본 음원이면 null</summary>
    public string? PathOf(string? file) => file is null ? null : Path.Combine(Folder, file);

    /// <summary>그 음원을 쓸 수 있는지(파일이 있는지). 기본 음원은 항상 true</summary>
    public bool Available(SoundChoice c) => c.Off || c.File is null || File.Exists(PathOf(c.File));

    /// <summary>경로(null이면 기본 음원)의 SoundFont. 같은 파일은 한 번만 읽는다</summary>
    public SoundFont Font(string? path)
    {
        var key = path ?? "<built-in>";
        lock (gate)
        {
            if (!cache.TryGetValue(key, out var sf))
            {
                sf = path is null ? LoadBuiltIn() : new SoundFont(path);
                cache[key] = sf;
            }
            return sf;
        }
    }

    /// <summary>엔진의 악기 하나를 고른 음원으로. 파일이 없으면 fallback(그 메뉴의 기본 음원). 실제로 쓴 것을 돌려줌</summary>
    public SoundChoice Select(Engine engine, Part part, SoundChoice choice, SoundChoice fallback)
    {
        var c = Available(choice) ? choice : fallback;
        try { engine.Select(part, PathOf(c.File), c.Program, c.Percussion, c.GainDb, c.Off); }
        catch (InvalidDataException) when (c != fallback)
        {
            engine.Select(part, PathOf(fallback.File), fallback.Program, fallback.Percussion, fallback.GainDb, fallback.Off);
            throw; // 소리는 기본 음원으로 나게 하고 까닭은 화면에 알림
        }
        return c;
    }
}
