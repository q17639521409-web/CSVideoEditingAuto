using CsVideoEditing.Edl;

namespace CsVideoEditing.Tests;

public class TimelineMathTests
{
    private static void Eq(double expected, double actual, double tol = 1e-6) =>
        Assert.True(Math.Abs(expected - actual) <= tol, $"expected {expected}, actual {actual}");

    private static EdlDoc FixtureEdl() =>
        EdlJson.Deserialize<EdlDoc>(TestUtils.ReadFixture("edl-valid-1.json"));

    // ---------- F1 ----------
    [Theory]
    [InlineData(46100, 64, 720312.5)]
    [InlineData(6400, 64, 100000)]
    public void F1_TickToMs(double tick, double tickrate, double expectedMs)
        => Eq(expectedMs, TimelineMath.TickToMs(tick, tickrate));

    [Fact]
    public void F1_MsToTick_roundtrip()
        => Eq(46100, TimelineMath.MsToTick(720312.5, 64));

    // ---------- F2 ----------
    [Theory]
    [InlineData(new double[] { 3000, 4000 }, 0.25, 4000)]
    [InlineData(new double[] { 1000, 3000 }, 1.0, 2000)]
    [InlineData(new double[] { 0, 6000 }, 2.0, 3000)]
    public void F2_Mp4_SegOutDur(double[] msRange, double rate, double expectedOut)
    {
        var seg = new SpeedSegment(rate) { MsRange = msRange };
        Eq(expectedOut, TimelineMath.SegOutDur(seg, 64));
    }

    [Fact]
    public void F2_Demo_SegOutDur()
    {
        var seg = new SpeedSegment(0.2) { TickRange = [46000, 46300], RecordFps = 300 };
        Eq(23437.5, TimelineMath.SegOutDur(seg, 64));
    }

    // ---------- F3 ----------
    [Fact]
    public void F3_ClipOutDur_fixture_c1_is_9000()
    {
        var edl = FixtureEdl();
        Eq(9000, TimelineMath.ClipOutDur(edl, edl.Clips[0]));
        Eq(6000, TimelineMath.ClipOutDur(edl, edl.Clips[1]));
    }

    // ---------- F4 / F5 ----------
    [Fact]
    public void F4_F5_CaseA()
    {
        var layout = TimelineMath.ComputeLayout([5000, 4000, 6000], [400, 600]);
        Eq(0, layout.Start[0]);
        Eq(4600, layout.Start[1]);
        Eq(8000, layout.Start[2]);
        Eq(14000, layout.Total);
        Eq(4600, layout.XfadeOffsets[0]);
        Eq(8000, layout.XfadeOffsets[1]);
    }

    [Fact]
    public void F4_F5_CaseB_fixture()
    {
        var layout = TimelineMath.Layout(FixtureEdl());
        Eq(0, layout.Start[0]);
        Eq(8600, layout.Start[1]);
        Eq(14600, layout.Total);
        Eq(8600, layout.XfadeOffsets[0]);
    }

    [Fact]
    public void F4_CaseC_no_transition()
    {
        var layout = TimelineMath.ComputeLayout([9000, 6000], [0]);
        Eq(0, layout.Start[0]);
        Eq(9000, layout.Start[1]);
        Eq(15000, layout.Total);
    }

    // ---------- F6 ----------
    [Fact]
    public void F6_EventToTimeline_CaseA_fixture()
    {
        var edl = FixtureEdl();
        var pos = TimelineMath.SourceToTimeline(edl, 0, 3500);
        Eq(4000, pos);
    }

    [Fact]
    public void F6_EventToTimeline_CaseB_demo()
    {
        var source = new Source("s-demo0001", "demo", "D:/x.dem") { Tickrate = 64 };
        var clip = new Clip("c-demo0001", source.Id, 0)
        {
            TickStart = 45200, TickEnd = 46800,
            SpeedSegments =
            [
                new SpeedSegment(1.0) { TickRange = [45200, 46000], RecordFps = 60 },
                new SpeedSegment(0.2) { TickRange = [46000, 46300], RecordFps = 300 },
                new SpeedSegment(1.0) { TickRange = [46300, 46800], RecordFps = 60 }
            ]
        };
        var edl = new EdlDoc(1, new OutputSettings(1920, 1080, 60), new EdlMeta("demo", "t", "t"))
        {
            Sources = [source],
            Clips = [clip]
        };
        Eq(12500, TimelineMath.SegOutDur(clip.SpeedSegments[0], 64));
        Eq(20312.5, TimelineMath.SourceToTimeline(edl, 0, TimelineMath.TickToMs(46100, 64)));
    }

    // ---------- F8 ----------
    [Fact]
    public void F8_TimelineToSource_fixture()
    {
        var edl = FixtureEdl();
        var p1 = TimelineMath.TimelineToSource(edl, 4000)!;
        Assert.Equal(0, p1.ClipIndex);
        Eq(3500, p1.SourceMs);
        Eq(0.25, p1.Rate);

        var p2 = TimelineMath.TimelineToSource(edl, 9000)!;
        Assert.Equal(1, p2.ClipIndex);
        Assert.Equal("c-eeee5555", p2.ClipId);
        Eq(400, p2.SourceMs);
        Eq(1.0, p2.Rate);
    }

    [Fact]
    public void F8_overlap_region_belongs_to_later_clip()
    {
        var edl = FixtureEdl();
        // c2 起点 8600，转场重叠区 [8600,9000]
        var p = TimelineMath.TimelineToSource(edl, 8700)!;
        Assert.Equal(1, p.ClipIndex);
        Eq(100, p.SourceMs);
    }

    // ---------- F7 ----------
    [Theory]
    [InlineData(0.25, "atempo=0.5|atempo=0.5")]
    [InlineData(0.1, "atempo=0.5|atempo=0.5|atempo=0.5|atempo=0.8")]
    [InlineData(4.0, "atempo=2|atempo=2")]
    [InlineData(1.0, "")]
    public void F7_AtempoChain(double rate, string expected)
    {
        var chain = TimelineMath.AtempoChain(rate);
        Assert.Equal(expected, string.Join("|", chain));
    }
}