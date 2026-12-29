using CsVideoEditing.Edl;
using CsVideoEditing.Projects;

namespace CsVideoEditing.Api;

public record CreateProjectRequest(string? Name, OutputSettings? Output);
public record CreatedProject(string Id, string Name, string CreatedAt, int CurrentVersion);
public record ProjectDetail(ProjectMeta Project, EdlDoc Edl);

public static class ProjectEndpoints
{
    public static void MapProjectEndpoints(this WebApplication app)
    {
        app.MapPost("/api/projects", (CreateProjectRequest req, ProjectStore store) =>
        {
            if (string.IsNullOrWhiteSpace(req.Name)) throw ApiException.BadRequest("项目名不能为空");
            var output = req.Output ?? new OutputSettings(1920, 1080, 60);
            var meta = store.Create(req.Name, output);
            var dto = new CreatedProject(meta.Id, meta.Name, meta.CreatedAt, meta.CurrentVersion);
            return Results.Json(dto, statusCode: 201);
        });

        app.MapGet("/api/projects", (ProjectStore store) => Results.Json(store.List()));

        app.MapGet("/api/projects/{id}", (string id, ProjectStore store) =>
        {
            var meta = store.RequireMeta(id);
            var edl = store.ReadEdl(id);
            return Results.Json(new ProjectDetail(meta, edl));
        });

        app.MapDelete("/api/projects/{id}", (string id, ProjectStore store) =>
        {
            if (!store.Delete(id)) throw ApiException.ProjectNotFound(id);
            return Results.NoContent();
        });
    }
}