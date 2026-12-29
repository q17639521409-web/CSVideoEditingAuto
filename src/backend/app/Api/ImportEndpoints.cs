using CsVideoEditing.Edl;
using CsVideoEditing.Events;
using CsVideoEditing.Jobs;
using CsVideoEditing.Media;
using CsVideoEditing.Projects;

namespace CsVideoEditing.Api;

public static class ImportEndpoints
{
    private static readonly string[] AudioExts = [".mp3", ".wav", ".m4a", ".flac"];

    public static void MapImportEndpoints(this WebApplication app)
    {
        // 2.10 POST /api/projects/{id}/sources
        app.MapPost("/api/projects/{id}/sources", async (string id, PathRequest? req, ProjectStore store, FfmpegRuntime ff, JobQueue queue, SseHub hub, CancellationToken ct) =>
        {
            store.RequireMeta(id);
            if (string.IsNullOrWhiteSpace(req?.Path)) throw ApiException.BadRequest("path 不能为空");
            var srcPath = req.Path;
            if (Path.GetExtension(srcPath).Equals(".demo", StringComparison.OrdinalIgnoreCase))
                throw ApiException.BadRequest("CS2 demo 请通过 POST /api/demos/parse 导入");

            var probe = await ff.ProbeAsync(srcPath, ct);

            var ext = Path.GetExtension(srcPath).ToLowerInvariant();
            var type = ext == ".demo" ? "demo" : "mp4";
            var source = new Source(Ids.New("s"), type, srcPath)
            {
                DurationMs = probe.DurationMs,
                Width = probe.Width,
                Height = probe.Height,
                Fps = probe.Fps
            };

            var edl = store.ReadEdl(id);
            var updated = edl with { Sources = [.. edl.Sources, source] };
            var meta = store.SaveEdl(id, updated);
            hub.Publish("edl.saved", new { projectId = id, version = meta.CurrentVersion });

            var outputFps = edl.Output.Fps > 0 ? edl.Output.Fps : 60;
            var jobId = queue.EnqueueProxy(id, source.Id, srcPath, outputFps, probe.DurationMs);

            return Results.Json(new { source, jobId }, statusCode: 201);
        });

        // 2.11 POST /api/projects/{id}/audio
        app.MapPost("/api/projects/{id}/audio", (string id, PathRequest? req, AppPaths paths, ProjectStore store, SseHub hub) =>
        {
            store.RequireMeta(id);
            if (string.IsNullOrWhiteSpace(req?.Path)) throw ApiException.BadRequest("path 不能为空");
            var srcPath = req.Path;
            if (!File.Exists(srcPath)) throw ApiException.FileNotFound(srcPath);
            var ext = Path.GetExtension(srcPath).ToLowerInvariant();
            if (!AudioExts.Contains(ext)) throw ApiException.SourceUnsupported($"不支持的音频格式: {ext}");

            var audioDir = Path.Combine(paths.ProjectDir(id), "audio");
            Directory.CreateDirectory(audioDir);

            var baseName = Path.GetFileNameWithoutExtension(srcPath);
            var fileName = baseName + ext;
            var seq = 2;
            while (File.Exists(Path.Combine(audioDir, fileName)))
            {
                fileName = $"{baseName}-{seq}{ext}";
                seq++;
            }
            File.Copy(srcPath, Path.Combine(audioDir, fileName));

            var rel = $"audio/{fileName}";
            var edl = store.ReadEdl(id);
            var updated = edl with { Audio = edl.Audio with { MusicPath = rel } };
            var meta = store.SaveEdl(id, updated);
            hub.Publish("edl.saved", new { projectId = id, version = meta.CurrentVersion });

            return Results.Json(new { musicPath = rel });
        });
    }

    public record PathRequest(string? Path);
}