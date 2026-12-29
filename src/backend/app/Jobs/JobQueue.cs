using System.Threading.Channels;
using CsVideoEditing.Api;
using CsVideoEditing.Edl;
using CsVideoEditing.Events;
using CsVideoEditing.Media;
using CsVideoEditing.Projects;

namespace CsVideoEditing.Jobs;

using CsVideoEditing.Projects;

public record JobInfo(string Id, string ProjectId, string Type, string State, double Progress, string? Error, string[] Artifacts, string CreatedAt, string? FinishedAt);

/// <summary>任务执行上下文：工作逻辑通过它上报进度与产物。</summary>
public class JobContext
{
    public required string JobId { get; init; }
    public required string ProjectId { get; init; }
    public required Action<double> ReportProgress { get; init; }
    public required Action<string> AddArtifact { get; init; }
    public required Action<string> AddWarning { get; init; }
}

/// <summary>串行任务队列（proxy / render），状态经 SSE 推送（02-API契约 2.13/2.14）。</summary>
public class JobQueue : BackgroundService
{
    private readonly AppPaths _paths;
    private readonly ProjectStore _store;
    private readonly SseHub _hub;
    private readonly FfmpegRuntime _ff;
    private readonly FfmpegRunner _runner;
    private readonly ILogger<JobQueue> _logger;

    private sealed class JobRecord
    {
        public required JobInfo Info;
        public Func<JobContext, CancellationToken, Task>? Work;
        public List<string> Warnings = [];
        public DateTime LastProgressPublishUtc;
        public readonly object Lock = new();
    }

    private readonly Channel<JobRecord> _channel = Channel.CreateUnbounded<JobRecord>(new UnboundedChannelOptions { SingleReader = true });
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, JobRecord> _jobs = new();

    public JobQueue(AppPaths paths, ProjectStore store, SseHub hub, FfmpegRuntime ff, FfmpegRunner runner, ILogger<JobQueue> logger)
    {
        _paths = paths;
        _store = store;
        _hub = hub;
        _ff = ff;
        _runner = runner;
        _logger = logger;
    }

    public string Enqueue(string projectId, string type, Func<JobContext, CancellationToken, Task> work)
    {
        var id = Ids.New("j");
        var info = new JobInfo(id, projectId, type, "queued", 0, null, [], DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz"), null);
        var rec = new JobRecord { Info = info, Work = work };
        _jobs[id] = rec;
        _channel.Writer.TryWrite(rec);
        Publish(rec);
        return id;
    }

    public JobInfo? Get(string jobId) => _jobs.TryGetValue(jobId, out var rec) ? Snapshot(rec) : null;

    public List<JobInfo> ListByProject(string projectId) =>
        _jobs.Values.Where(r => r.Info.ProjectId == projectId).OrderByDescending(r => r.Info.CreatedAt, StringComparer.Ordinal)
            .Select(Snapshot).ToList();

    private static JobInfo Snapshot(JobRecord rec)
    {
        lock (rec.Lock) return rec.Info;
    }

    private void Publish(JobRecord rec)
    {
        var info = Snapshot(rec);
        _hub.Publish("job", new
        {
            jobId = info.Id, state = info.State, progress = info.Progress, error = info.Error, artifacts = info.Artifacts
        });
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var rec in _channel.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                await RunOneAsync(rec, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("任务队列停止");
        }
    }

    private async Task RunOneAsync(JobRecord rec, CancellationToken ct)
    {
        lock (rec.Lock) rec.Info = rec.Info with { State = "running" };
        Publish(rec);

        var ctx = new JobContext
        {
            JobId = rec.Info.Id,
            ProjectId = rec.Info.ProjectId,
            ReportProgress = p =>
            {
                var clamped = Math.Clamp(p, 0, 1);
                bool shouldPublish;
                lock (rec.Lock)
                {
                    rec.Info = rec.Info with { Progress = clamped };
                    var now = DateTime.UtcNow;
                    shouldPublish = (now - rec.LastProgressPublishUtc).TotalMilliseconds >= 500 || clamped >= 1;
                    if (shouldPublish) rec.LastProgressPublishUtc = now;
                }
                // 节流：≥500ms 推送一次（02-API契约 2.14）
                if (shouldPublish) Publish(rec);
            },
            AddArtifact = a =>
            {
                lock (rec.Lock) rec.Info = rec.Info with { Artifacts = [.. rec.Info.Artifacts, a] };
            },
            AddWarning = w =>
            {
                lock (rec.Lock) rec.Warnings.Add(w);
            }
        };

        try
        {
            if (rec.Work is not null) await rec.Work(ctx, ct).ConfigureAwait(false);
            lock (rec.Lock)
            {
                var warn = rec.Warnings.Count > 0 ? "警告: " + string.Join("; ", rec.Warnings) : null;
                rec.Info = rec.Info with { State = "succeeded", Progress = 1, Error = warn, FinishedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz") };
            }
            _logger.LogInformation("任务 {JobId} ({Type}) 成功", rec.Info.Id, rec.Info.Type);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            lock (rec.Lock) rec.Info = rec.Info with { State = "failed", Error = "服务停止，任务中断", FinishedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz") };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "任务 {JobId} ({Type}) 失败", rec.Info.Id, rec.Info.Type);
            lock (rec.Lock)
            {
                var msg = rec.Warnings.Count > 0 ? ex.Message + "（" + string.Join("; ", rec.Warnings) + "）" : ex.Message;
                rec.Info = rec.Info with { State = "failed", Error = msg, FinishedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz") };
            }
        }
        Publish(rec);
    }

    /// <summary>入渲染队列（串行执行，同时只跑 1 个任务）。</summary>
    public string EnqueueRender(string projectId, string preset, RenderJob renderJob)
    {
        return Enqueue(projectId, "render", renderJob.CreateWork(projectId, preset));
    }

    // ---------------- 代理任务（04 §2） ----------------

    public string EnqueueProxy(string projectId, string sourceId, string srcPath, int outputFps, double durationMs)
    {
        var rel = $"proxy/{sourceId}.mp4";
        var outAbs = Path.Combine(_paths.ProjectDir(projectId), "proxy", $"{sourceId}.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(outAbs)!);

        return Enqueue(projectId, "proxy", async (ctx, ct) =>
        {
            await _ff.EnsureInitializedAsync(ct).ConfigureAwait(false);
            if (_ff.FfmpegPath is null) throw ApiException.FfmpegMissing("未找到 ffmpeg");
            var args = FfmpegArgs.Proxy(srcPath, outputFps, outAbs);
            var durSec = durationMs / 1000.0;
            var res = await _runner.RunAsync(_ff.FfmpegPath, args, line =>
            {
                var t = FfmpegProgress.ParseTimeSeconds(line);
                if (t is { } sec && durSec > 0) ctx.ReportProgress(sec / durSec);
            }, ct).ConfigureAwait(false);
            if (res.ExitCode != 0) throw ApiException.RenderFailed("代理生成失败: " + LastLine(res.StderrTail));

            var edl = _store.ReadEdl(projectId);
            var updated = edl with
            {
                Sources = edl.Sources.Select(s => s.Id == sourceId ? s with { ProxyPath = rel } : s).ToList()
            };
            _store.SaveEdl(projectId, updated);
            ctx.AddArtifact(rel);
            _hub.Publish("source.ready", new { projectId, sourceId, proxyPath = rel });
        });
    }

    internal static string LastLine(string text)
    {
        var lines = text.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        return lines.Length == 0 ? "" : lines[^1].Trim();
    }
}