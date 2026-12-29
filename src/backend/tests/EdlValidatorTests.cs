using CsVideoEditing.Edl;

namespace CsVideoEditing.Tests;

public class EdlValidatorTests
{
    private static EdlDoc Fixture() => EdlJson.Deserialize<EdlDoc>(TestUtils.ReadFixture("edl-valid-1.json"));

    private static List<ValidationError> Validate(EdlDoc edl) => EdlValidator.Validate(edl, null, checkMusicFile: false);

    private static void AssertRule(List<ValidationError> errors, string rule, string pathContains)
    {
        Assert.True(errors.Any(e => e.Rule == rule && e.Path.Contains(pathContains)),
            $"期望命中 {rule} @ {pathContains}，实际: {string.Join("; ", errors.Select(e => $"{e.Rule}:{e.Path}:{e.Reason}"))}");
    }

    [Fact]
    public void Valid_fixture_passes()
    {
        var errors = Validate(Fixture());
        Assert.True(errors.Count == 0, string.Join("; ", errors.Select(e => $"{e.Rule}:{e.Path}:{e.Reason}")));
    }

    [Fact]
    public void V1_duplicate_ids_are_rejected()
    {
        var edl = Fixture();
        edl.Clips[1] = edl.Clips[1] with { Id = edl.Clips[0].Id };
        AssertRule(Validate(edl), "V1", "clips[1].id");

        var e2 = Fixture();
        e2.Sources[1] = e2.Sources[1] with { Id = e2.Sources[0].Id };
        AssertRule(Validate(e2), "V1", "sources[1].id");
    }

    [Fact]
    public void V2_unknown_source_and_bad_order_rejected()
    {
        var e1 = Fixture();
        e1.Clips[1] = e1.Clips[1] with { SourceId = "s-nope" };
        AssertRule(Validate(e1), "V2", "clips[1].sourceId");

        var e2 = Fixture();
        e2.Clips[1] = e2.Clips[1] with { Order = 5 };
        AssertRule(Validate(e2), "V2", "clips[1].order");
    }

    [Fact]
    public void V3_mp4_range_rules()
    {
        var e1 = Fixture();
        e1.Clips[0] = e1.Clips[0] with { MsEnd = 12000 };
        AssertRule(Validate(e1), "V3", "clips[0].msEnd");

        var e2 = Fixture();
        e2.Clips[0] = e2.Clips[0] with { TickStart = 0 }; // mp4 不得带 tick
        AssertRule(Validate(e2), "V3", "clips[0].tickStart");

        var e3 = Fixture();
        e3.Clips[0] = e3.Clips[0] with { MsStart = 7000, MsEnd = 7000 };
        AssertRule(Validate(e3), "V3", "clips[0].msEnd");
    }

    [Fact]
    public void V4_rate_and_record_fps_rules()
    {
        var e1 = Fixture();
        var segs = e1.Clips[0].SpeedSegments.ToList();
        segs[1] = new SpeedSegment(0.05) { MsRange = [3000, 4000] };
        e1.Clips[0] = e1.Clips[0] with { SpeedSegments = segs };
        AssertRule(Validate(e1), "V4", "clips[0].speedSegments[1].rate");

        var e2 = Fixture();
        var segs2 = e2.Clips[0].SpeedSegments.ToList();
        segs2[1] = new SpeedSegment(0.25) { MsRange = [3000, 4000], RecordFps = 60 };
        e2.Clips[0] = e2.Clips[0] with { SpeedSegments = segs2 };
        AssertRule(Validate(e2), "V4", "clips[0].speedSegments[1].recordFps");
    }

    [Fact]
    public void V5_segments_must_cover_contiguously()
    {
        var e1 = Fixture();
        var segs = e1.Clips[0].SpeedSegments.ToList();
        segs[1] = new SpeedSegment(0.25) { MsRange = [3100, 4000] }; // 中间空洞
        e1.Clips[0] = e1.Clips[0] with { SpeedSegments = segs };
        AssertRule(Validate(e1), "V5", "clips[0].speedSegments[1].msRange");

        var e2 = Fixture();
        var segs2 = e2.Clips[0].SpeedSegments.Take(2).ToList(); // 没覆盖到 msEnd
        e2.Clips[0] = e2.Clips[0] with { SpeedSegments = segs2 };
        AssertRule(Validate(e2), "V5", "clips[0].speedSegments[1].msRange");

        var e3 = Fixture();
        e3.Clips[0] = e3.Clips[0] with { SpeedSegments = [] };
        AssertRule(Validate(e3), "V5", "clips[0].speedSegments");
    }

    [Fact]
    public void V6_kill_events_must_be_in_clip_range()
    {
        var edl = Fixture();
        edl.Clips[0] = edl.Clips[0] with { KillEvents = [new KillEvent("k-bad") { Ms = 9000 }] };
        AssertRule(Validate(edl), "V6", "clips[0].killEvents[0].ms");
    }

    [Fact]
    public void V7_mp4_pov_must_be_null()
    {
        var edl = Fixture();
        edl.Clips[0] = edl.Clips[0] with { Pov = new Pov("7656119", "in-eye") };
        AssertRule(Validate(edl), "V7", "clips[0].pov");
    }

    [Fact]
    public void V8_transition_must_be_adjacent_and_typed()
    {
        var e1 = Fixture();
        e1 = e1 with { Transitions = [new Transition("fade", 400) { BetweenClipIds = ["c-eeee5555", "c-cccc3333"] }] };
        AssertRule(Validate(e1), "V8", "transitions[0].betweenClipIds");

        var e2 = Fixture();
        e2 = e2 with { Transitions = [new Transition("bogus", 400) { BetweenClipIds = ["c-cccc3333", "c-eeee5555"] }] };
        AssertRule(Validate(e2), "V8", "transitions[0].type");
    }

    [Fact]
    public void V9_transition_duration_bounded_by_half_of_shorter_clip()
    {
        // 片段时长 c1=9000 c2=6000 → 上限 3000
        var e1 = Fixture();
        e1 = e1 with { Transitions = [new Transition("fade", 3000) { BetweenClipIds = ["c-cccc3333", "c-eeee5555"] }] };
        Assert.Empty(Validate(e1));

        var e2 = Fixture();
        e2 = e2 with { Transitions = [new Transition("fade", 3000.01) { BetweenClipIds = ["c-cccc3333", "c-eeee5555"] }] };
        AssertRule(Validate(e2), "V9", "transitions[0].durationMs");

        var e3 = Fixture();
        e3 = e3 with { Transitions = [new Transition("fade", 0) { BetweenClipIds = ["c-cccc3333", "c-eeee5555"] }] };
        AssertRule(Validate(e3), "V9", "transitions[0].durationMs");
    }

    [Fact]
    public void V10_audio_rules()
    {
        var e1 = Fixture();
        e1 = e1 with { Audio = e1.Audio with { GameVolume = 1.5 } };
        AssertRule(Validate(e1), "V10", "audio.gameVolume");

        var e2 = Fixture();
        e2 = e2 with { Audio = e2.Audio with { MusicOffsetMs = -1 } };
        AssertRule(Validate(e2), "V10", "audio.musicOffsetMs");

        // 音乐文件存在性：projectDir 给定且 checkMusicFile=true
        var e3 = Fixture();
        var errors = EdlValidator.Validate(e3, TestUtils.NewTempDir("val"), checkMusicFile: true);
        AssertRule(errors, "V10", "audio.musicPath");
    }

    [Fact]
    public void V11_output_rules()
    {
        var e1 = Fixture();
        e1 = e1 with { Output = new OutputSettings(1920, 1080, 25) };
        AssertRule(Validate(e1), "V11", "output.fps");

        var e2 = Fixture();
        e2 = e2 with { Output = new OutputSettings(1919, 1080, 60) };
        AssertRule(Validate(e2), "V11", "output.width");

        var e3 = Fixture();
        e3 = e3 with { Output = new OutputSettings(4000, 1080, 60) };
        AssertRule(Validate(e3), "V11", "output.width");
    }

    [Fact]
    public void V12_overlays_not_supported_yet_and_m2_allows_demo_and_beats()
    {
        // M2：demo 源与 audio.beats 已放开
        var e1 = Fixture();
        e1 = e1 with
        {
            Sources = [.. e1.Sources, new Source("s-demo0001", "demo", "D:/x.dem") { Tickrate = 64 }],
            Audio = e1.Audio with { Beats = [100, 200] }
        };
        Assert.Empty(Validate(e1));

        // overlays 仍属 M3，当前阶段必须为空
        var e2 = Fixture();
        e2 = e2 with { Overlays = [new Overlay("rain", "c-cccc3333", 0.5)] };
        AssertRule(Validate(e2), "V12", "overlays");
    }

    [Fact]
    public void Collects_multiple_errors_at_once()
    {
        var edl = Fixture();
        edl.Clips[0] = edl.Clips[0] with { MsEnd = 12000 };
        edl = edl with { Output = new OutputSettings(1920, 1080, 25) };
        var errors = Validate(edl);
        Assert.True(errors.Count >= 2);
        Assert.Contains(errors, e => e.Rule == "V3");
        Assert.Contains(errors, e => e.Rule == "V11");
    }
}