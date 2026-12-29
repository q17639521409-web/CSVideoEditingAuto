using System.Text;
using CsVideoEditing.Edl;
using CsVideoEditing.Events;
using CsVideoEditing.Projects;

namespace CsVideoEditing.Api;

public record RestoreRequest(int Version);
public record ValidationOk(bool Ok);
public record SaveEdlResponse(int Version, ValidationOk Validation);
public record RestoreResponse(int Version, int RestoredFrom);
public record ImportEdlResponse(int Version);

public static class EdlEndpoints
{
    public static void MapEdlEndpoints(this WebApplication app)
    {
        app.MapPut("/api/projects/{id}/edl", (string id, EdlDoc edl, ProjectStore store, SseHub hub) =>
        {
            var meta = store.SaveEdl(id, edl);
            hub.Publish("edl.saved", new { projectId = id, version = meta.CurrentVersion });
            return Results.Json(new SaveEdlResponse(meta.CurrentVersion, new ValidationOk(true)));
        });

        app.MapGet("/api/projects/{id}/edl/versions", (string id, ProjectStore store) =>
            Results.Json(store.ListVersions(id)));

        app.MapPost("/api/projects/{id}/edl/restore", (string id, RestoreRequest req, ProjectStore store, SseHub hub) =>
        {
            var meta = store.RestoreVersion(id, req.Version);
            hub.Publish("edl.saved", new { projectId = id, version = meta.CurrentVersion });
            return Results.Json(new RestoreResponse(meta.CurrentVersion, req.Version));
        });

        app.MapPost("/api/projects/{id}/export-edl", (string id, ProjectStore store) =>
        {
            var meta = store.RequireMeta(id);
            var edl = store.ReadEdl(id);
            var bytes = Encoding.UTF8.GetBytes(EdlJson.Serialize(edl));
            return Results.File(bytes, "application/json; charset=utf-8", $"{meta.Name}.json");
        });

        app.MapPost("/api/projects/{id}/import-edl", (string id, EdlDoc edl, ProjectStore store, SseHub hub) =>
        {
            var meta = store.SaveEdl(id, edl, checkMusicFile: false);
            hub.Publish("edl.saved", new { projectId = id, version = meta.CurrentVersion });
            return Results.Json(new ImportEdlResponse(meta.CurrentVersion));
        });
    }
}