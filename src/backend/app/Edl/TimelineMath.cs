using System.Globalization;

namespace CsVideoEditing.Edl;

public record TimelineLayout(double[] Start, double Total, double[] XfadeOffsets, double[] ClipOutDurs);

public record TimelinePos(int ClipIndex, string ClipId, double SourceMs, double Rate);

/// <summary>时间推导公式 F1~F8（03-公式与算例）。全部数值为毫秒，除非注明 tick。</summary>
public static class TimelineMath
{
    public const double Eps = 1e-6;

    // ---------- F1 tick <-> ms ----------
    public static double TickToMs(double tick, double tickrate) => tick * 1000.0 / tickrate;
    public static double MsToTick(double ms, double tickrate) => ms * tickrate / 1000.0;

    // ---------- F2 速度段 ----------
    public static (double StartMs, double EndMs) SegSourceRangeMs(SpeedSegment seg, double tickrate)
    {
        if (seg.TickRange is { Length: 2 } tr)
            return (TickToMs(tr[0], tickrate), TickToMs(tr[1], tickrate));
        if (seg.MsRange is { Length: 2 } mr)
            return (mr[0], mr[1]);
        return (0, 0);
    }

    public static double SegSourceDurMs(SpeedSegment seg, double tickrate)
    {
        var (s, e) = SegSourceRangeMs(seg, tickrate);
        return e - s;
    }

    public static double SegOutDur(SpeedSegment seg, double tickrate)
    {
        if (seg.Rate <= 0) return 0;
        return SegSourceDurMs(seg, tickrate) / seg.Rate;
    }

    // ---------- F3 片段时长 ----------
    public static double ClipOutDur(Clip clip, double tickrate) =>
        clip.SpeedSegments.Sum(s => SegOutDur(s, tickrate));

    public static double TickrateOf(EdlDoc edl, Clip clip) =>
        edl.Sources.FirstOrDefault(s => s.Id == clip.SourceId)?.Tickrate ?? 64;

    public static double ClipOutDur(EdlDoc edl, Clip clip) => ClipOutDur(clip, TickrateOf(edl, clip));

    public static Clip[] OrderedClips(EdlDoc edl) => edl.Clips.OrderBy(c => c.Order).ToArray();

    /// <summary>tr[k] = 排序后第 k 与 k+1 片段之间的转场时长，无转场为 0。</summary>
    public static double[] TransitionDurs(EdlDoc edl)
    {
        var clips = OrderedClips(edl);
        var tr = new double[Math.Max(0, clips.Length - 1)];
        for (var k = 0; k < tr.Length; k++)
        {
            var a = clips[k].Id;
            var b = clips[k + 1].Id;
            var t = edl.Transitions.FirstOrDefault(x =>
                x.BetweenClipIds.Length == 2 && x.BetweenClipIds[0] == a && x.BetweenClipIds[1] == b);
            tr[k] = t?.DurationMs ?? 0;
        }
        return tr;
    }

    // ---------- F4 + F5 ----------
    public static TimelineLayout ComputeLayout(double[] clipDurs, double[] transDurs)
    {
        var n = clipDurs.Length;
        if (n == 0) return new TimelineLayout([], 0, [], []);

        double Tr(int k) => k < transDurs.Length ? transDurs[k] : 0;

        var start = new double[n];
        start[0] = 0;
        for (var i = 1; i < n; i++)
            start[i] = start[i - 1] + clipDurs[i - 1] - Tr(i - 1);

        var offsets = new double[Math.Max(0, n - 1)];
        var acc = clipDurs[0];
        for (var k = 0; k < n - 1; k++)
        {
            offsets[k] = acc - Tr(k);
            acc = acc + clipDurs[k + 1] - Tr(k);
        }

        var total = 0.0;
        for (var i = 0; i < n; i++) total += clipDurs[i];
        for (var k = 0; k < n - 1; k++) total -= Tr(k);

        return new TimelineLayout(start, total, offsets, (double[])clipDurs.Clone());
    }

    public static TimelineLayout Layout(EdlDoc edl)
    {
        var clips = OrderedClips(edl);
        var durs = clips.Select(c => ClipOutDur(edl, c)).ToArray();
        return ComputeLayout(durs, TransitionDurs(edl));
    }

    // ---------- F6 / F8 正向：源时间 -> 时间线 ----------
    public static double SourceMsOfKill(KillEvent k, double tickrate) =>
        k.Ms ?? (k.Tick.HasValue ? TickToMs(k.Tick.Value, tickrate) : 0);

    /// <summary>clipIndex 为 order 排序后的下标。</summary>
    public static double SourceToTimeline(EdlDoc edl, int clipIndex, double sourceMs)
    {
        var clips = OrderedClips(edl);
        if (clipIndex < 0 || clipIndex >= clips.Length) throw new ArgumentOutOfRangeException(nameof(clipIndex));
        var clip = clips[clipIndex];
        var tickrate = TickrateOf(edl, clip);
        var layout = Layout(edl);

        double accOut = 0;
        foreach (var seg in clip.SpeedSegments)
        {
            var (s, e) = SegSourceRangeMs(seg, tickrate);
            var outDur = SegOutDur(seg, tickrate);
            if (sourceMs <= e + Eps)
            {
                accOut += (sourceMs - s) / seg.Rate;
                return layout.Start[clipIndex] + accOut;
            }
            accOut += outDur;
        }
        // 超出末尾：落在片段输出末尾
        return layout.Start[clipIndex] + accOut;
    }

    // ---------- F8 反向：时间线 -> 源 ----------
    public static TimelinePos? TimelineToSource(EdlDoc edl, double timelineMs)
    {
        var clips = OrderedClips(edl);
        if (clips.Length == 0) return null;
        var layout = Layout(edl);
        if (timelineMs < 0) timelineMs = 0;

        // 取满足 start[i] <= timelineMs 的最后一个 i（转场重叠区归属后一片段）
        var idx = 0;
        for (var i = 0; i < clips.Length; i++)
            if (layout.Start[i] <= timelineMs + Eps) idx = i;

        var clip = clips[idx];
        var tickrate = TickrateOf(edl, clip);
        var clipDur = layout.ClipOutDurs[idx];
        var local = Math.Clamp(timelineMs - layout.Start[idx], 0, clipDur);

        double accOut = 0;
        foreach (var seg in clip.SpeedSegments)
        {
            var (s, e) = SegSourceRangeMs(seg, tickrate);
            var outDur = SegOutDur(seg, tickrate);
            if (local <= accOut + outDur + Eps || seg == clip.SpeedSegments[^1])
            {
                var src = s + (local - accOut) * seg.Rate;
                src = Math.Clamp(src, s, e);
                return new TimelinePos(idx, clip.Id, src, seg.Rate);
            }
            accOut += outDur;
        }
        return new TimelinePos(idx, clip.Id, 0, 1);
    }

    // ---------- F7 atempo 分解 ----------
    public static List<string> AtempoChain(double rate)
    {
        var list = new List<string>();
        if (Math.Abs(rate - 1.0) < Eps) return list;
        var r = rate;
        while (r < 0.5 - 1e-12)
        {
            list.Add("atempo=0.5");
            r /= 0.5;
        }
        while (r > 2.0 + 1e-12)
        {
            list.Add("atempo=2");
            r /= 2.0;
        }
        if (Math.Abs(r - 1.0) > 1e-9)
            list.Add("atempo=" + Num(r));
        return list;
    }

    public static string Num(double v) => Math.Round(v, 4).ToString("0.####", CultureInfo.InvariantCulture);
}