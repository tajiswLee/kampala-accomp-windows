using System.Text.Json.Nodes;
using Kampala.Accomp.Core;

namespace Kampala.Accomp.Core.Tests;

static class TestSongs
{
    static string Dir(string name) => Path.Combine(AppContext.BaseDirectory, "resources", name);
    public static IEnumerable<string> Names() =>
        Directory.GetFiles(Dir("songs"), "*.json").Select(Path.GetFileName).Order(StringComparer.Ordinal)!;
    public static Song Load(string name) => Song.Load(Path.Combine(Dir("songs"), name));
    public static JsonObject Golden(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(Dir("golden"), name)))!.AsObject();
}

/// <summary>
/// 맥(Swift)이 만든 기준 음 목록(안드로이드 저장소 tools/golden, resources/golden/SOURCE.txt의 맥 커밋)과
/// C#이 만든 음이 걸음마다 같은지 본다: 마디 순서, 박 수, 음(악기·음 높이·세기·시작·길이·누름·뗌)
/// </summary>
public class GoldenTest
{
    [Fact]
    public void MatchesMacForAllSongs()
    {
        var compared = 0;
        foreach (var name in TestSongs.Names())
        {
            var song = TestSongs.Load(name);
            foreach (var sc in TestSongs.Golden(name)["scenarios"]!.AsArray())
            {
                CompareScenario(song, sc!.AsObject(), $"{name} / {sc["name"]}");
                compared++;
            }
        }
        Assert.True(compared >= 7 * 6, $"비교한 시나리오 {compared}개");
    }

    static int I(JsonNode? n) => n!.GetValue<int>();
    static bool B(JsonNode? n) => n!.GetValue<bool>();

    static void CompareScenario(Song song, JsonObject sc, string label)
    {
        int SectionBar(int k) => song.Sections[k < 0 ? song.Sections.Count + k : k].Start;
        var start = sc["start"] as JsonObject;
        var seq = new Sequencer(song, new Conductor(song, intro: B(sc["intro"]) && start is null),
            (Dynamics)I(sc["dynamics"]), I(sc["transpose"]), B(sc["melodyOn"]), B(sc["melodyOnly"]));
        var c = seq.Conductor;
        if (start?["section"] is { } s) c.Request(SectionBar(I(s)), atPhraseEnd: false);
        if (start?["cue"] is { } cueIndex) { var cue = song.Cues![I(cueIndex)]; c.Request(cue.Bar, false, song.StartBeat(cue)); }
        var actions = sc["actions"]!.AsArray().Select(a => a!.AsObject()).ToList();
        var expected = sc["steps"]!.AsArray();

        void Apply(int i)
        {
            foreach (var a in actions.Where(a => I(a["at"]) == i))
                switch (a["op"]!.GetValue<string>())
                {
                    case "request": c.Request(SectionBar(I(a["section"])), B(a["phrase"])); break;
                    case "loop": c.Loop = B(a["on"]); break;
                    case "dynamics": seq.Dynamics = (Dynamics)I(a["value"]); break;
                    case "cancel": c.Cancel(); break;
                    case "keyUp": seq.PendingShift = I(a["value"]); break;
                    case "ending": c.RequestEnding(); break;
                    case "cue": { var cue = song.Cues![I(a["index"])]; c.Request(cue.Bar, false, song.StartBeat(cue)); break; }
                    default: Assert.Fail($"모르는 op {a["op"]}"); break;
                }
        }

        for (var i = 0; i < expected.Count; i++)
        {
            Apply(i);
            var step = seq.Next() ?? throw new Xunit.Sdk.XunitException($"{label}: {i}걸음에서 C#이 먼저 끝남");
            var e = expected[i]!.AsObject();
            Assert.True(I(e["bar"]) == step.Bar, $"{label}: {i}걸음 마디 맥={e["bar"]} C#={step.Bar}");
            Assert.True(Math.Abs(e["beats"]!.GetValue<double>() - step.Beats) < 1e-9, $"{label}: {i}걸음 박 수");
            var evs = e["events"]!.AsArray();
            Assert.True(evs.Count == step.Events.Count, $"{label}: {i}걸음({step.Bar}마디) 음 개수 맥={evs.Count} C#={step.Events.Count}");
            for (var j = 0; j < evs.Count; j++)
            {
                var x = evs[j]!.AsArray();
                var n = step.Events[j];
                var ok = x[0]!.GetValue<string>() == n.Part.ToString().ToLowerInvariant() && I(x[1]) == n.Note && I(x[2]) == n.Velocity &&
                         Math.Abs(x[3]!.GetValue<double>() - n.Start) < 1e-9 && Math.Abs(x[4]!.GetValue<double>() - n.Length) < 1e-9 &&
                         B(x[5]) == n.Attack && B(x[6]) == n.Release;
                Assert.True(ok, $"{label}: {i}걸음({step.Bar}마디) {j}번째 음 맥={x.ToJsonString()} C#={n}");
            }
        }
        // 맥에서 끝난 곳에서 C#도 끝나야 함(최대 걸음 수에 닿은 경우 제외)
        if (expected.Count < 400) { Apply(expected.Count); Assert.Null(seq.Next()); }
    }
}
