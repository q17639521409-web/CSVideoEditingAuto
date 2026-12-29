using CsVideoEditing.Media;

namespace CsVideoEditing.Api;

public static class HealthEndpoints
{
    public const string AppVersion = "0.1.0";

    public static void MapHealthEndpoints(this WebApplication app)
    {
        app.MapGet("/api/health", async (AppPaths paths, FfmpegRuntime ffmpeg, CancellationToken ct) =>
        {
            await ffmpeg.EnsureInitializedAsync(ct);
            return Results.Json(new
            {
                status = "ok",
                version = AppVersion,
                ffmpeg = new { found = ffmpeg.Found, path = ffmpeg.FfmpegPath, encoders = ffmpeg.Encoders },
                dataRoot = paths.DataRoot
            });
        });
    }
}