using CsVideoEditing.Edl;
using CsVideoEditing.Rendering;

namespace CsVideoEditing.Tests;

public class RendererGoldenTests
{
    private static EdlDoc LoadFixture() => EdlJson.Deserialize<EdlDoc>(TestUtils.ReadFixture("edl-valid-1.json"));

    private static RenderPlan Compile(EdlDoc edl) =>
        EdlToFFmpeg.Compile(edl, @"C:\proj", @"C:\proj\output\out.mp4", "libx264");

    [Fact]
    public void Golden_MatchesSpec04_Section4()
    {
        var plan = Compile(LoadFixture());
        var args = plan.Args;
        var graph = plan.FilterGraph;

        // 1. xfade
        Assert.Contains("xfade=transition=fade:duration=0.4:offset=8.6", graph);
        // 2. 慢放 setpts + atempo 链
        Assert.Contains("setpts=(PTS-STARTPTS)/0.25", graph);
        Assert.Contains("atempo=0.5,atempo=0.5", graph);
        // 3. concat：视频片段内 3 段 1 次；游戏声总拼接 2 段 1 次
        Assert.Equal(1, CountOccurrences(graph, "concat=n=3:v=1:a=0"));
        Assert.Equal(1, CountOccurrences(graph, "concat=n=2:v=0:a=1"));
        Assert.Equal(1, CountOccurrences(graph, "concat=n=1:v=1:a=0"));
        // 4. 音乐延迟与截取
        Assert.Contains("adelay=500|500", graph);
        Assert.Contains("atrim=0:14.6", graph);
        // 5. 输入参数顺序 a.mp4、b.mp4、bgm.mp3
        var inputs = ExtractInputs(args);
        Assert.Equal(3, inputs.Count);
        Assert.EndsWith("a.mp4", inputs[0]);
        Assert.EndsWith("b.mp4", inputs[1]);
        Assert.EndsWith(Path.Combine("audio", "bgm.mp3"), inputs[2]);
        // 总时长 F4 算例 B
        Assert.Equal(14600, plan.TotalMs, 6);
        // 6. 混音链
        Assert.Contains("sidechaincompress=threshold=0.05:ratio=8:attack=20:release=300", graph);
        Assert.Contains("amix=inputs=2:duration=first:dropout_transition=0:normalize=0", graph);
        Assert.Contains("volume=0.3", graph);
        Assert.Contains("volume=0.9", graph);
    }

    [Fact]
    public void Golden_OutputArgs_ContainMapsEncodersFaststart()
    {
        var plan = Compile(LoadFixture());
        var args = plan.Args.ToList();
        var mapIdx = args.IndexOf("-map");
        Assert.True(mapIdx >= 0);
        Assert.Equal("[vout]", args[mapIdx + 1]);
        Assert.Equal("[aout]", args[mapIdx + 3]);
        Assert.Equal("-filter_complex", args[mapIdx - 2]);
        Assert.Contains("-c:v", args);
        Assert.Contains("libx264", args);
        Assert.Contains("+faststart", args);
        Assert.Equal($"-y", args[^2]);
        Assert.Equal(@"C:\proj\output\out.mp4", args[^1]);
        // 禁止 -vf
        Assert.DoesNotContain("-vf", args);
    }

    [Fact]
    public void Golden_NoMusic_Variant()
    {
        var edl = LoadFixture();
        edl = edl with { Audio = edl.Audio with { MusicPath = null } };
        var plan = Compile(edl);
        Assert.DoesNotContain("sidechaincompress", plan.FilterGraph);
        Assert.Contains("[game]anull[aout]", plan.FilterGraph);
        Assert.Equal(2, ExtractInputs(plan.Args).Count);
    }

    [Fact]
    public void Golden_NoDucking_UsesDirectAmix()
    {
        var edl = LoadFixture();
        edl = edl with { Audio = edl.Audio with { Ducking = false } };
        var plan = Compile(edl);
        Assert.DoesNotContain("sidechaincompress", plan.FilterGraph);
        Assert.Contains("[mus][game]amix=inputs=2:duration=first:dropout_transition=0:normalize=0[aout]", plan.FilterGraph);
    }

    [Fact]
    public void Golden_SilentSource_UsesAnullsrc()
    {
        var edl = LoadFixture();
        var plan = EdlToFFmpeg.Compile(edl, @"C:\proj", "out.mp4", "libx264", path => !path.EndsWith("b.mp4"));
        Assert.Contains("anullsrc=sample_rate=48000:channel_layout=stereo,atrim=0:6,asetpts=PTS-STARTPTS[ai1]", plan.FilterGraph);
        Assert.Contains("[0:a]", plan.FilterGraph); // a.mp4 仍有音频链
        Assert.DoesNotContain("[1:a]", plan.FilterGraph); // b.mp4 整段静音替代
    }

    [Fact]
    public void Golden_NoTransition_UsesConcat_AndSingleClipEndsAtVout()
    {
        var edl = LoadFixture();
        var noTr = edl with { Transitions = [] };
        var plan = Compile(noTr);
        Assert.DoesNotContain("xfade", plan.FilterGraph);
        Assert.Contains("[v0][v1]concat=n=2:v=1:a=0[vout]", plan.FilterGraph);
        Assert.Equal(15000, plan.TotalMs, 6);

        var single = edl with { Clips = [edl.Clips[0]], Transitions = [] };
        var p2 = Compile(single);
        Assert.Contains("concat=n=3:v=1:a=0[vout]", p2.FilterGraph);

        // 混合：c0→c1 转场、c1→c2 无转场（左结合）
        var clip2 = edl.Clips[1] with { Id = "c-third", Order = 2 };
        var edl3 = edl with { Clips = [edl.Clips[0], edl.Clips[1], clip2], Transitions = [edl.Transitions[0]] };
        var p3 = Compile(edl3);
        Assert.Contains("xfade=transition=fade:duration=0.4:offset=8.6[vx0]", p3.FilterGraph);
        Assert.Contains("[vx0][v2]concat=n=2:v=1:a=0[vout]", p3.FilterGraph);
    }

    [Fact]
    public void Golden_MusicOffset_AndAtempoRate0Point1()
    {
        var edl = LoadFixture();
        var c0 = edl.Clips[0] with
        {
            SpeedSegments = [new SpeedSegment(0.1) { MsRange = [1000, 2000] }]
        };
        var edl2 = edl with { Clips = [c0], Transitions = [], Audio = edl.Audio with { MusicOffsetMs = 0, Ducking = false } };
        var plan = Compile(edl2);
        Assert.Contains("atempo=0.5,atempo=0.5,atempo=0.5,atempo=0.8", plan.FilterGraph);
        Assert.Contains("adelay=0|0", plan.FilterGraph);
        // 单片段总时长 = 1000ms/0.1 = 10000ms
        Assert.Equal(10000, plan.TotalMs, 6);
        Assert.Contains("atrim=0:10,", plan.FilterGraph);
    }

    private static int CountOccurrences(string text, string sub)
    {
        var count = 0;
        var idx = 0;
        while ((idx = text.IndexOf(sub, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += sub.Length;
        }
        return count;
    }

    private static List<string> ExtractInputs(IReadOnlyList<string> args)
    {
        var list = new List<string>();
        for (var i = 0; i < args.Count - 1; i++)
            if (args[i] == "-i") list.Add(args[i + 1]);
        return list;
    }
}