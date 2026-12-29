using CsVideoEditing.Api;
using CsVideoEditing.Edl;
using CsVideoEditing.Media;
using CsVideoEditing.Projects;
using CsVideoEditing.Rendering;

namespace CsVideoEditing.Jobs;

/// <summary>渲染任务（02 契约 2.12 + 04 §3.5 编码器降级重试仅 1 次）。</summary>
public class RenderJob
{
    private readonly AppPaths _paths;
    private readonly ProjectStore _store;
    private readonly FfmpegRuntime _ff;
    private readonly FfmpegRunner _runner;
    private readonly ILogger<RenderJob> _logger;

    public RenderJob(AppPaths paths, ProjectStore store, FfmpegRuntime ff, FfmpegRunner runner, ILogger<RenderJob> logger)
    {
        _paths = paths;
        _store = store;
        _ff = ff;
        _runner = runner;
        _logger = logger;
    }

    public static (int Width, int Height, int Fps) PresetSize(string preset) => preset switch
    {
        "1080p60" => (1920, 1080, 60),
        "720p60" => (1280, 720, 60),
        _ => throw ApiException.BadRequest("preset 仅支持 1080p60 或 720p60")
    };

    public Func<JobContext, CancellationToken, Task> CreateWork(string projectId, string preset)
    {
        return (ctx, ct) => RunAsync(projectId, preset, ctx, ct);
    }

    private async Task RunAsync(string projectId, string preset, JobContext ctx, CancellationToken ct)
    {
        await _ff.EnsureInitializedAsync(ct).ConfigureAwait(false);
        if (_ff.FfmpegPath is null) throw ApiException.FfmpegMissing("未找到 ffmpeg");
        if (_ff.Encoders.Count == 0) throw ApiException.RenderFailed("没有可用编码器（ffmpeg 探测全部失败）");

        var meta = _store.RequireMeta(projectId);
        var edl = _store.ReadEdl(projectId);
        if (edl.Clips.Count == 0) throw ApiException.BadRequest("至少需要 1 个片段才能导出");
        var notReady = edl.Clips.Where(c => c.Media.Status != "ready").Select(c => c.Id).ToList();
        if (notReady.Count > 0) throw ApiException.BadRequest("以下片段素材未就绪（media.status != ready）: " + string.Join(", ", notReady));

        var (w, h, fps) = PresetSize(preset);
        edl = edl with { Output = new OutputSettings(w, h, fps) };

        var projectDir = _paths.ProjectDir(projectId);
        var outputDir = Path.Combine(projectDir, "output");
        Directory.CreateDirectory(outputDir);
        var safeName = SanitizeFileName(meta.Name);
        var fileName = $"{safeName}-{DateTime.Now:yyyyMMdd-HHmmss}.mp4";
        var outputPath = Path.Combine(outputDir, fileName);

        // 预探测每个输入路径是否有音频流（04 §3.2 无音频流 → anullsrc）
        var hasAudioMap = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var clip in TimelineMath.OrderedClips(edl))
        {
            var path = InputPathOf(edl, clip, projectDir);
            if (hasAudioMap.ContainsKey(path)) continue;
            if (!File.Exists(path)) throw ApiException.RenderFailed($"片段 {clip.Id} 的源文件不存在: {path}");
            var probe = await _ff.ProbeAsync(path, ct).ConfigureAwait(false);
            hasAudioMap[path] = probe.HasAudio;
        }

        var totalMs = TimelineMath.Layout(edl).Total;
        var totalSec = totalMs / 1000.0;

        var candidates = _ff.Encoders.ToList();
        var encoder = candidates.FirstOrDefault(e => e != "libx264") ?? "libx264";

        var (exit, lastErr) = await RunFfmpegAsync(edl, projectDir, outputPath, encoder, hasAudioMap, totalSec, ctx, ct).ConfigureAwait(false);
        if (exit != 0)
        {
            if (encoder == "libx264")
                throw ApiException.RenderFailed($"ffmpeg 渲染失败（libx264）: {lastErr}");

            var hw = encoder;
            encoder = "libx264";
            ctx.AddWarning($"硬编码器 {hw} 渲染失败，已自动降级 libx264 重试");
            _logger.LogWarning("硬编 {Hw} 失败，降级 libx264 重试项目 {ProjectId}", hw, projectId);
            ctx.ReportProgress(0);
            (exit, lastErr) = await RunFfmpegAsync(edl, projectDir, outputPath, encoder, hasAudioMap, totalSec, ctx, ct).ConfigureAwait(false);
            if (exit != 0)
                throw ApiException.RenderFailed($"ffmpeg 渲染失败（已降级 libx264 重试）: {lastErr}");
        }

        if (!File.Exists(outputPath) || new FileInfo(outputPath).Length == 0)
            throw ApiException.RenderFailed("ffmpeg 退出成功但输出文件缺失或为空");

        ctx.AddArtifact($"output/{fileName}");
    }

    private async Task<(int ExitCode, string LastLine)> RunFfmpegAsync(
        EdlDoc edl, string projectDir, string outputPath, string encoder,
        Dictionary<string, bool> hasAudioMap, double totalSec, JobContext ctx, CancellationToken ct)
    {
        var plan = EdlToFFmpeg.Compile(edl, projectDir, outputPath, encoder, p => hasAudioMap.TryGetValue(p, out var a) && a);
        _logger.LogInformation("渲染 {Out} 编码器={Encoder} 滤镜图长度={Len}", outputPath, encoder, plan.FilterGraph.Length);
        var res = await _runner.RunAsync(_ff.FfmpegPath!, plan.Args, line =>
        {
            var t = FfmpegProgress.ParseTimeSeconds(line);
            if (t is { } sec && totalSec > 0) ctx.ReportProgress(sec / totalSec);
        }, ct).ConfigureAwait(false);
        var lastLine = JobQueue.LastLine(res.StderrTail);
        if (res.ExitCode != 0)
        {
            _logger.LogWarning("ffmpeg 退出码 {Code}: {Tail}", res.ExitCode, res.StderrTail);
        }
        return (res.ExitCode, lastLine);
    }

    private static string InputPathOf(EdlDoc edl, Clip clip, string projectDir)
    {
        if (!string.IsNullOrWhiteSpace(clip.Media.MediaPath)) return clip.Media.MediaPath!;
        var source = edl.Sources.FirstOrDefault(s => s.Id == clip.SourceId)
                     ?? throw ApiException.RenderFailed($"片段 {clip.Id} 引用的源 {clip.SourceId} 不存在");
        if (Path.IsPathRooted(source.Path)) return source.Path;
        return Path.Combine(projectDir, source.Path.Replace('/', Path.DirectorySeparatorChar));
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var s = new string(chars).Trim();
        return string.IsNullOrEmpty(s) ? "output" : s;
    }
}