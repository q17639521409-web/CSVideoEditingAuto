using CsVideoEditing.Projects;

namespace CsVideoEditing.Api;

public static class MediaEndpoints
{
    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp4"] = "video/mp4",
        [".m4v"] = "video/mp4",
        [".mov"] = "video/quicktime",
        [".mkv"] = "video/x-matroska",
        [".webm"] = "video/webm",
        [".mp3"] = "audio/mpeg",
        [".wav"] = "audio/wav",
        [".m4a"] = "audio/mp4",
        [".flac"] = "audio/flac",
        [".aac"] = "audio/aac",
        [".ogg"] = "audio/ogg",
        [".json"] = "application/json; charset=utf-8"
    };

    public static void MapMediaEndpoints(this WebApplication app)
    {
        // 2.15 GET /api/media/{projectId}/{**relativePath}
        app.MapGet("/api/media/{projectId}/{**relativePath}", (string projectId, string? relativePath, AppPaths paths, ProjectStore store) =>
        {
            store.RequireMeta(projectId);
            if (string.IsNullOrWhiteSpace(relativePath)) throw ApiException.BadRequest("缺少文件路径");

            var rel = relativePath.Replace('\\', '/');
            if (rel.StartsWith('/') || rel.Contains(':') || rel.Split('/').Any(seg => seg == ".." || seg == "." || seg.Length == 0))
                throw ApiException.BadRequest("非法路径（禁止绝对路径与 .. 穿越）");

            var projectDir = Path.GetFullPath(paths.ProjectDir(projectId));
            var full = Path.GetFullPath(Path.Combine(projectDir, rel.Replace('/', Path.DirectorySeparatorChar)));
            var rootWithSep = projectDir.EndsWith(Path.DirectorySeparatorChar) ? projectDir : projectDir + Path.DirectorySeparatorChar;
            if (!full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
                throw ApiException.BadRequest("路径越界");
            if (!File.Exists(full)) throw new ApiException("FILE_NOT_FOUND", 404, $"文件不存在: {relativePath}");

            var contentType = ContentTypes.TryGetValue(Path.GetExtension(full), out var ct) ? ct : "application/octet-stream";
            return Results.File(full, contentType, enableRangeProcessing: true);
        });
    }
}