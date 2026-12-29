using CsVideoEditing.Edl;
using CsVideoEditing.Events;
using CsVideoEditing.Highlights;
using CsVideoEditing.Projects;
using CsVideoEditing.Sidecar;

namespace CsVideoEditing.Api;

/// <summary>M2 非录制部分接口：demo 解析 / 鼓点检测 / 高光自动选段（均调用 Python 边车）。</summary>
public static class DemoEndpoints
{
    public static void MapDemoEndpoints(this WebApplication app)
    {
        // POST /api/demos/parse
        app.MapPost("/api/demos/parse", async (DemoParseRequest? req, ProjectStore store, SidecarRuntime sidecar, SseHub hub, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req?.Path)) throw new ApiException("DEMO_NOT_FOUND", 400, "path 不能为空");
            var parsed = await sidecar.ParseDemoAsync(req.Path!, ct);

            Source? source = null;
            if (!string.IsNullOrWhiteSpace(req.ProjectId))
            {
                var id = req.ProjectId!;
                store.RequireMeta(id);
                var edl = store.ReadEdl(id);
                source = edl.Sources.FirstOrDefault(s =>
                    s.Type == "demo" && string.Equals(s.Path, req.Path, StringComparison.OrdinalIgnoreCase));
                if (source is null)
                {
                    source = new Source(Ids.New("s"), "demo", req.Path!)
                    {
                        Tickrate = parsed.Tickrate,
                        Map = parsed.Map,
                        Players = parsed.Players.Select(p => new Player(p.Steamid, p.Name)).ToList()
                    };
                    var meta = store.SaveEdl(id, edl with { Sources = [.. edl.Sources, source] });
                    hub.Publish("edl.saved", new { projectId = id, version = meta.CurrentVersion });
                }
            }

            return Results.Json(new
            {
                sourceId = source?.Id,
                tickrate = parsed.Tickrate,
                map = parsed.Map,
                durationTicks = parsed.DurationTicks,
                players = parsed.Players,
                rounds = parsed.Rounds,
                kills = parsed.Kills
            });
        });

        // POST /api/audio/beats
        app.MapPost("/api/audio/beats", async (BeatsRequest? req, ProjectStore store, SidecarRuntime sidecar, SseHub hub, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req?.ProjectId)) throw ApiException.BadRequest("projectId 不能为空");
            var id = req.ProjectId!;
            store.RequireMeta(id);
            var edl = store.ReadEdl(id);

            string fullPath;
            if (!string.IsNullOrWhiteSpace(req.Path))
            {
                var p = req.Path!;
                fullPath = Path.IsPathRooted(p)
                    ? p
                    : Path.Combine(store.ProjectDir(id), p.Replace('/', Path.DirectorySeparatorChar));
            }
            else if (!string.IsNullOrWhiteSpace(edl.Audio.MusicPath))
            {
                fullPath = Path.Combine(store.ProjectDir(id), edl.Audio.MusicPath.Replace('/', Path.DirectorySeparatorChar));
            }
            else
            {
                throw ApiException.BadRequest("未指定 path 且工程尚无音乐（audio.musicPath 为空）");
            }
            if (!File.Exists(fullPath)) throw new ApiException("AUDIO_DECODE_FAILED", 400, $"音频文件不存在: {fullPath}");

            var result = await sidecar.DetectBeatsAsync(fullPath, ct);
            var updated = edl with { Audio = edl.Audio with { Beats = result.Beats } };
            var meta = store.SaveEdl(id, updated);
            hub.Publish("edl.saved", new { projectId = id, version = meta.CurrentVersion });

            return Results.Json(new { bpm = result.Bpm, beats = result.Beats, onsets = result.Onsets, version = meta.CurrentVersion });
        });

        // POST /api/highlights/auto
        app.MapPost("/api/highlights/auto", async (HighlightAutoRequest? req, ProjectStore store, SidecarRuntime sidecar, SseHub hub, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req?.ProjectId) || string.IsNullOrWhiteSpace(req.SourceId))
                throw ApiException.BadRequest("projectId 和 sourceId 不能为空");
            var id = req.ProjectId!;
            store.RequireMeta(id);
            var edl = store.ReadEdl(id);
            var source = edl.Sources.FirstOrDefault(s => s.Id == req.SourceId)
                ?? throw ApiException.BadRequest($"source 不存在: {req.SourceId}");
            if (source.Type != "demo") throw ApiException.BadRequest("高光规则引擎仅支持 demo 源");

            var parsed = await sidecar.ParseDemoAsync(source.Path, ct);
            var tickrate = parsed.Tickrate > 0 ? parsed.Tickrate : source.Tickrate ?? 64;
            var opt = new HighlightOptions
            {
                TopN = req.TopN ?? 8,
                WindowBeforeMs = req.WindowBeforeMs ?? 2000,
                WindowAfterMs = req.WindowAfterMs ?? 1500,
                SlowRecordFps = req.SlowRecordFps ?? 300,
                PlayerSteamid = string.IsNullOrWhiteSpace(req.PlayerSteamid) ? null : req.PlayerSteamid,
                Weights = req.Weights ?? new HighlightWeights()
            };
            var candidates = HighlightRules.Build(parsed, opt);
            // 入选候选按时间先后排序，追加到现有 clips 之后
            var ordered = candidates.OrderBy(c => c.TickStart).ToList();
            var existing = edl.Clips ?? [];
            var newClips = new List<Clip>();
            var order = existing.Count;
            foreach (var c in ordered)
                newClips.Add(HighlightRules.ToClip(c, source.Id, order++, tickrate, opt));

            var meta = store.SaveEdl(id, edl with { Clips = [.. existing, .. newClips] });
            hub.Publish("edl.saved", new { projectId = id, version = meta.CurrentVersion });

            return Results.Json(new
            {
                version = meta.CurrentVersion,
                createdClipIds = newClips.Select(c => c.Id).ToList(),
                clips = newClips,
                candidates = ordered.Select((c, i) => new
                {
                    clipId = newClips[i].Id,
                    c.PlayerSteamid,
                    c.PlayerName,
                    c.RoundNum,
                    c.Score,
                    c.Reasons,
                    c.TickStart,
                    c.TickEnd,
                    killCount = c.Kills.Count
                })
            });
        });
    }
}

public record DemoParseRequest(string? Path, string? ProjectId);

public record BeatsRequest(string? ProjectId, string? Path);

public record HighlightAutoRequest(
    string? ProjectId, string? SourceId, string? PlayerSteamid, int? TopN,
    int? WindowBeforeMs, int? WindowAfterMs, int? SlowRecordFps, HighlightWeights? Weights);