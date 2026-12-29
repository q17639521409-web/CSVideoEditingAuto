using CsVideoEditing;

namespace CsVideoEditing.Api;

public static class HealthEndpoints
{
    public const string AppVersion = "0.1.0";

    public static void MapHealthEndpoints(this WebApplication app)
    {
        app.MapGet("/api/health", (AppPaths paths) =>
        {
            var ffmpegFound = false;
            string? ffmpegPath = null;
            string[] encoders = [];
            return Results.Json(new
            {
                status = "ok",
                version = AppVersion,
                ffmpeg = new { found = ffmpegFound, path = ffmpegPath, encoders },
                dataRoot = paths.DataRoot
            });
        });
    }
}