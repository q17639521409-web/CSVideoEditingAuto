using CsVideoEditing.Jobs;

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
        app.MapGet("/api/projects/{id}/jobs", (string id, JobQueue queue, Projects.ProjectStore store) =>
        {
            store.RequireMeta(id);
            return Results.Json(queue.ListByProject(id));
        });
    }
}