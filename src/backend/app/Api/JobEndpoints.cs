using CsVideoEditing.Jobs;
using CsVideoEditing.Projects;

namespace CsVideoEditing.Api;

public static class JobEndpoints
{
    public static void MapJobEndpoints(this WebApplication app)
    {
        app.MapGet("/api/jobs/{id}", (string id, JobQueue queue) =>
        {
            var info = queue.Get(id);
            if (info is null) throw ApiException.JobNotFound(id);
            return Results.Json(info);
        });

        // 供 SSE 重连后兜底拉取（02 §3）
        app.MapGet("/api/projects/{id}/jobs", (string id, JobQueue queue, ProjectStore store) =>
        {
            store.RequireMeta(id);
            return Results.Json(queue.ListByProject(id));
        });

        // 2.12 POST /api/projects/{id}/jobs/render
        app.MapPost("/api/projects/{id}/jobs/render", (string id, RenderRequest? req, ProjectStore store, JobQueue queue, RenderJob renderJob) =>
        {
            store.RequireMeta(id);
            var preset = req?.Preset ?? "";
            if (preset is not ("1080p60" or "720p60"))
                throw ApiException.BadRequest("preset 仅支持 1080p60 或 720p60");

            var edl = store.ReadEdl(id);
            if (edl.Clips.Count == 0)
                throw ApiException.BadRequest("至少需要 1 个片段才能导出");
            var notReady = edl.Clips.Where(c => c.Media.Status != "ready").Select(c => c.Id).ToList();
            if (notReady.Count > 0)
                throw ApiException.BadRequest("以下片段素材未就绪（media.status 不是 ready）: " + string.Join(", ", notReady));

            var jobId = queue.EnqueueRender(id, preset, renderJob);
            return Results.Json(new { jobId }, statusCode: 202);
        });
    }

    public record RenderRequest(string? Preset);
}