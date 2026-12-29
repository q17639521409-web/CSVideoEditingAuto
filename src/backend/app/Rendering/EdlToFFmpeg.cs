using CsVideoEditing.Edl;
using CsVideoEditing.Media;

namespace CsVideoEditing.Rendering;

public record RenderPlan(IReadOnlyList<string> Args, double TotalMs, string FilterGraph, string OutputPath);

/// <summary>EDL → 单条 FFmpeg 命令（04-FFmpeg模板 §3 唯一实现，禁止自创滤镜写法）。</summary>
public static class EdlToFFmpeg
{
    /// <summary>
    /// 编译渲染参数列表。
    /// </summary>
    /// <param name="edl">EDL</param>
    /// <param name="projectDir">项目目录（拼音乐相对路径）</param>
    /// <param name="outputPath">输出文件绝对路径</param>
    /// <param name="encoder">编码器名（见 FfmpegArgs.EncoderArgs）</param>
    /// <param name="sourceHasAudio">按源路径查“是否有音频流”；为 null 时一律按有音频处理（黄金单测）</param>
    public static RenderPlan Compile(
        EdlDoc edl, string projectDir, string outputPath, string encoder,
        Func<string, bool>? sourceHasAudio = null)
    {
        var clips = TimelineMath.OrderedClips(edl);
        if (clips.Length == 0) throw new ArgumentException("EDL 至少需要 1 个片段");

        var durs = clips.Select(c => TimelineMath.ClipOutDur(edl, c)).ToArray();
        var trDurs = TimelineMath.TransitionDurs(edl);
        var layout = TimelineMath.ComputeLayout(durs, trDurs);

        var w = edl.Output.Width;
        var h = edl.Output.Height;
        var fps = edl.Output.Fps;

        var inputs = new List<string>();
        var graph = new List<string>();

        // ---------- 输入（按片段序，同一源重复 -i；音乐放最后） ----------
        var clipInputPaths = new List<string>();
        for (var i = 0; i < clips.Length; i++)
        {
            var clip = clips[i];
            var path = ResolveClipInput(edl, clip, projectDir);
            clipInputPaths.Add(path);
            inputs.Add("-i");
            inputs.Add(path);
        }

        string? musicAbs = null;
        if (!string.IsNullOrWhiteSpace(edl.Audio.MusicPath))
        {
            musicAbs = Path.IsPathRooted(edl.Audio.MusicPath)
                ? edl.Audio.MusicPath
                : Path.Combine(projectDir, edl.Audio.MusicPath.Replace('/', Path.DirectorySeparatorChar));
            inputs.Add("-i");
            inputs.Add(musicAbs);
        }

        // ---------- 每片段视频链（§3.1） ----------
        for (var i = 0; i < clips.Length; i++)
        {
            var clip = clips[i];
            var tickrate = TimelineMath.TickrateOf(edl, clip);
            var segs = clip.SpeedSegments;
            if (segs.Count == 0) throw new ArgumentException($"片段 {clip.Id} 没有速度段");

            for (var j = 0; j < segs.Count; j++)
            {
                var seg = segs[j];
                var (sMs, eMs) = TimelineMath.SegSourceRangeMs(seg, tickrate);
                graph.Add(
                    $"[{i}:v]trim=start={Sec(sMs)}:end={Sec(eMs)},setpts=(PTS-STARTPTS)/{Num(seg.Rate)},fps={fps}," +
                    $"scale={w}:{h}:force_original_aspect_ratio=decrease,pad={w}:{h}:(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p[v{i}s{j}]");
            }

            var vLabels = string.Concat(Enumerable.Range(0, segs.Count).Select(j => $"[v{i}s{j}]"));
            var videoOutLabel = clips.Length == 1 ? "[vout]" : $"[v{i}]";
            graph.Add($"{vLabels}concat=n={segs.Count}:v=1:a=0{videoOutLabel}");
        }

        // ---------- 每片段音频链（§3.2） ----------
        var gameVolume = Num(edl.Audio.GameVolume);
        for (var i = 0; i < clips.Length; i++)
        {
            var clip = clips[i];
            var tickrate = TimelineMath.TickrateOf(edl, clip);
            var hasAudio = sourceHasAudio?.Invoke(clipInputPaths[i]) ?? true;
            var clipOutDurMs = durs[i];

            if (!hasAudio)
            {
                graph.Add($"anullsrc=sample_rate=48000:channel_layout=stereo,atrim=0:{Sec(clipOutDurMs)},asetpts=PTS-STARTPTS[ai{i}]");
                continue;
            }

            var segs = clip.SpeedSegments;
            for (var j = 0; j < segs.Count; j++)
            {
                var seg = segs[j];
                var (sMs, eMs) = TimelineMath.SegSourceRangeMs(seg, tickrate);
                var atempo = TimelineMath.AtempoChain(seg.Rate);
                var atempoPart = atempo.Count > 0 ? "," + string.Join(",", atempo) : "";
                graph.Add(
                    $"[{i}:a]atrim=start={Sec(sMs)}:end={Sec(eMs)},asetpts=PTS-STARTPTS{atempoPart},volume={gameVolume}[a{i}s{j}]");
            }

            var aLabels = string.Concat(Enumerable.Range(0, segs.Count).Select(j => $"[a{i}s{j}]"));
            graph.Add($"{aLabels}concat=n={segs.Count}:v=0:a=1[ai{i}]");
        }

        // 全片段游戏声拼接（§3.2）
        var aiLabels = string.Concat(Enumerable.Range(0, clips.Length).Select(i => $"[ai{i}]"));
        graph.Add($"{aiLabels}concat=n={clips.Length}:v=0:a=1[game]");

        // ---------- 视频拼接 / 转场（§3.3，左结合两两归并，F5 offset 链式累计） ----------
        if (clips.Length >= 2)
        {
            var cur = "[v0]";
            var acc = durs[0];
            var vxIndex = 0;
            for (var k = 0; k < clips.Length - 1; k++)
            {
                var tr = trDurs[k];
                var off = acc - tr;
                var next = k == clips.Length - 2 ? "[vout]" : $"[vx{vxIndex++}]";
                if (tr > 0)
                {
                    var type = TransitionTypeBetween(edl, clips[k].Id, clips[k + 1].Id);
                    graph.Add($"{cur}[v{k + 1}]xfade=transition={type}:duration={Sec(tr)}:offset={Sec(off)}{next}");
                }
                else
                {
                    graph.Add($"{cur}[v{k + 1}]concat=n=2:v=1:a=0{next}");
                }
                cur = next;
                acc = acc + durs[k + 1] - tr;
            }
        }

        // ---------- 音乐与混音（§3.4） ----------
        var totalSec = Sec(layout.Total);
        if (musicAbs is not null)
        {
            var m = clips.Length; // 音乐输入索引
            var offMs = Num(Math.Max(0, edl.Audio.MusicOffsetMs));
            graph.Add($"[{m}:a]adelay={offMs}|{offMs},apad,atrim=0:{totalSec},volume={Num(edl.Audio.MusicVolume)}[mus]");
            if (edl.Audio.Ducking)
            {
                graph.Add("[mus][game]sidechaincompress=threshold=0.05:ratio=8:attack=20:release=300[mduck]");
                graph.Add("[mduck][game]amix=inputs=2:duration=first:dropout_transition=0:normalize=0[aout]");
            }
            else
            {
                graph.Add("[mus][game]amix=inputs=2:duration=first:dropout_transition=0:normalize=0[aout]");
            }
        }
        else
        {
            graph.Add("[game]anull[aout]");
        }

        // ---------- 输出参数（§3.5） ----------
        var args = new List<string>();
        args.AddRange(inputs);
        args.Add("-filter_complex");
        args.Add(string.Join(";", graph));
        args.Add("-map");
        args.Add("[vout]");
        args.Add("-map");
        args.Add("[aout]");
        args.Add("-r");
        args.Add(fps.ToString(System.Globalization.CultureInfo.InvariantCulture));
        args.AddRange(FfmpegArgs.EncoderArgs(encoder));
        args.AddRange(["-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", "-y", outputPath]);

        return new RenderPlan(args, layout.Total, string.Join(";", graph), outputPath);
    }

    /// <summary>片段输入文件：优先 clip.media.mediaPath，其次 source.path，最后项目内代理。</summary>
    private static string ResolveClipInput(EdlDoc edl, Clip clip, string projectDir)
    {
        if (!string.IsNullOrWhiteSpace(clip.Media.MediaPath)) return clip.Media.MediaPath;
        var source = edl.Sources.FirstOrDefault(s => s.Id == clip.SourceId)
                     ?? throw new ArgumentException($"片段 {clip.Id} 引用的源 {clip.SourceId} 不存在");
        return source.Path;
    }

    private static string TransitionTypeBetween(EdlDoc edl, string a, string b)
    {
        var t = edl.Transitions.FirstOrDefault(x => x.BetweenClipIds.Length == 2 && x.BetweenClipIds[0] == a && x.BetweenClipIds[1] == b);
        return t?.Type ?? "fade";
    }

    /// <summary>毫秒 → 秒字符串（最多 4 位小数、去尾零，符合 04 §4 黄金样例格式）。</summary>
    public static string Sec(double ms) => TimelineMath.Num(ms / 1000.0);

    public static string Num(double v) => TimelineMath.Num(v);
}