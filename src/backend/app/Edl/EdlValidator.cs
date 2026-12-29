namespace CsVideoEditing.Edl;

public record ValidationError(string Path, string Rule, string Reason);

/// <summary>EDL 校验器 V1~V12（01-EDL规范 §3）。错误一次性收集全部返回。</summary>
public static class EdlValidator
{
    private const double Eps = 1e-6;

    public static List<ValidationError> Validate(EdlDoc? edl, string? projectDir = null, bool checkMusicFile = true)
    {
        var errors = new List<ValidationError>();
        if (edl is null)
        {
            errors.Add(new ValidationError("", "V0", "EDL 不能为空"));
            return errors;
        }

        var sources = edl.Sources ?? [];
        var clips = edl.Clips ?? [];
        var transitions = edl.Transitions ?? [];
        var audio = edl.Audio ?? new AudioSettings();
        var output = edl.Output;

        var sourceById = new Dictionary<string, Source>();
        var sourceIdx = new Dictionary<string, int>();

        // ---------- V1 id 唯一 ----------
        var seenSourceIds = new HashSet<string>();
        for (var i = 0; i < sources.Count; i++)
        {
            var s = sources[i];
            if (string.IsNullOrWhiteSpace(s.Id) || !seenSourceIds.Add(s.Id))
                errors.Add(new ValidationError($"sources[{i}].id", "V1", "source id 为空或重复"));
            if (!string.IsNullOrWhiteSpace(s.Id))
            {
                sourceById[s.Id] = s;
                sourceIdx[s.Id] = i;
            }
        }

        var seenClipIds = new HashSet<string>();
        for (var i = 0; i < clips.Count; i++)
        {
            var c = clips[i];
            if (string.IsNullOrWhiteSpace(c.Id) || !seenClipIds.Add(c.Id))
                errors.Add(new ValidationError($"clips[{i}].id", "V1", "clip id 为空或重复"));
        }

        var seenKillIds = new HashSet<string>();
        for (var i = 0; i < clips.Count; i++)
        {
            for (var j = 0; j < clips[i].KillEvents.Count; j++)
            {
                var k = clips[i].KillEvents[j];
                if (string.IsNullOrWhiteSpace(k.Id) || !seenKillIds.Add(k.Id))
                    errors.Add(new ValidationError($"clips[{i}].killEvents[{j}].id", "V1", "killEvent id 为空或重复"));
            }
        }

        // ---------- V2 sourceId 存在 + order 连续 ----------
        var seenOrders = new HashSet<int>();
        for (var i = 0; i < clips.Count; i++)
        {
            var c = clips[i];
            if (string.IsNullOrWhiteSpace(c.SourceId) || !sourceById.ContainsKey(c.SourceId))
                errors.Add(new ValidationError($"clips[{i}].sourceId", "V2", $"sourceId 不存在: {c.SourceId}"));
            if (c.Order < 0 || c.Order >= clips.Count || !seenOrders.Add(c.Order))
                errors.Add(new ValidationError($"clips[{i}].order", "V2", "order 必须从 0 起连续且不重复"));
        }

        // ---------- 逐片段 V3 V4 V5 V6 V7 ----------
        for (var i = 0; i < clips.Count; i++)
        {
            var c = clips[i];
            if (!sourceById.TryGetValue(c.SourceId, out var src)) continue;
            var isDemo = src.Type == "demo";
            var tickrate = src.Tickrate ?? 64.0;

            // V3 裁剪区间
            if (isDemo)
            {
                if (c.TickStart is null || c.TickEnd is null)
                    errors.Add(new ValidationError($"clips[{i}].tickStart", "V3", "demo 片段必须提供 tickStart/tickEnd"));
                else if (c.TickStart < 0 || c.TickStart >= c.TickEnd)
                    errors.Add(new ValidationError($"clips[{i}].tickEnd", "V3", "必须满足 0 <= tickStart < tickEnd"));
                if (c.MsStart is not null || c.MsEnd is not null)
                    errors.Add(new ValidationError($"clips[{i}].msStart", "V3", "demo 片段的 msStart/msEnd 必须为 null"));
            }
            else
            {
                if (c.MsStart is null || c.MsEnd is null)
                    errors.Add(new ValidationError($"clips[{i}].msStart", "V3", "mp4 片段必须提供 msStart/msEnd"));
                else
                {
                    if (c.MsStart < 0 || c.MsStart >= c.MsEnd)
                        errors.Add(new ValidationError($"clips[{i}].msEnd", "V3", "必须满足 0 <= msStart < msEnd"));
                    if (src.DurationMs is { } dur && c.MsEnd > dur + Eps)
                        errors.Add(new ValidationError($"clips[{i}].msEnd", "V3", $"msEnd 超过源时长 {dur}"));
                }
                if (c.TickStart is not null || c.TickEnd is not null)
                    errors.Add(new ValidationError($"clips[{i}].tickStart", "V3", "mp4 片段的 tickStart/tickEnd 必须为 null"));
            }

            // V4 rate / recordFps
            for (var j = 0; j < c.SpeedSegments.Count; j++)
            {
                var seg = c.SpeedSegments[j];
                var p = $"clips[{i}].speedSegments[{j}]";
                if (seg.Rate < 0.1 - Eps || seg.Rate > 4.0 + Eps)
                    errors.Add(new ValidationError($"{p}.rate", "V4", "rate 必须在 [0.1,4.0]"));
                if (isDemo)
                {
                    if (seg.Rate > 1.0 + Eps)
                        errors.Add(new ValidationError($"{p}.rate", "V4", "demo 片段 rate 必须 <= 1"));
                    if (seg.RecordFps is not { } rf || !EdlConstants.RecordFpsAllowed.Contains(rf))
                        errors.Add(new ValidationError($"{p}.recordFps", "V4", "demo 片段 recordFps 必须为 60/120/240/300"));
                    else if (Math.Abs(seg.Rate - 60.0 / rf) >= 1e-6)
                        errors.Add(new ValidationError($"{p}.rate", "V4", $"demo 片段 rate 必须等于 60/recordFps = {60.0 / rf}"));
                }
                else if (seg.RecordFps is not null)
                {
                    errors.Add(new ValidationError($"{p}.recordFps", "V4", "mp4 片段 recordFps 必须为 null"));
                }
            }

            // V5 速度段连续覆盖
            if (c.SpeedSegments.Count == 0)
            {
                errors.Add(new ValidationError($"clips[{i}].speedSegments", "V5", "speedSegments 不能为空"));
            }
            else
            {
                double? expectStart = null;
                double clipStart = 0, clipEnd = 0;
                if (isDemo && c.TickStart is not null && c.TickEnd is not null)
                {
                    clipStart = TimelineMath.TickToMs(c.TickStart.Value, tickrate);
                    clipEnd = TimelineMath.TickToMs(c.TickEnd.Value, tickrate);
                }
                else if (!isDemo && c.MsStart is not null && c.MsEnd is not null)
                {
                    clipStart = c.MsStart.Value;
                    clipEnd = c.MsEnd.Value;
                }

                for (var j = 0; j < c.SpeedSegments.Count; j++)
                {
                    var seg = c.SpeedSegments[j];
                    var p = $"clips[{i}].speedSegments[{j}]";
                    if (isDemo)
                    {
                        if (seg.MsRange is not null)
                            errors.Add(new ValidationError($"{p}.msRange", "V5", "demo 片段速度段只能用 tickRange"));
                        if (seg.TickRange is not { Length: 2 } trc || trc[0] >= trc[1])
                        {
                            errors.Add(new ValidationError($"{p}.tickRange", "V5", "tickRange 必须为 [start,end] 且 start<end"));
                            continue;
                        }
                        var sMs = TimelineMath.TickToMs(trc[0], tickrate);
                        var eMs = TimelineMath.TickToMs(trc[1], tickrate);
                        CheckContiguous(j, sMs, eMs);
                        expectStart = eMs;
                    }
                    else
                    {
                        if (seg.TickRange is not null)
                            errors.Add(new ValidationError($"{p}.tickRange", "V5", "mp4 片段速度段只能用 msRange"));
                        if (seg.MsRange is not { Length: 2 } mrc || mrc[0] >= mrc[1])
                        {
                            errors.Add(new ValidationError($"{p}.msRange", "V5", "msRange 必须为 [start,end] 且 start<end"));
                            continue;
                        }
                        CheckContiguous(j, mrc[0], mrc[1]);
                        expectStart = mrc[1];
                    }

                    void CheckContiguous(int segIdx, double s, double e)
                    {
                        if (segIdx == 0)
                        {
                            if (Math.Abs(s - clipStart) > Eps)
                                errors.Add(new ValidationError($"clips[{i}].speedSegments[0].{(isDemo ? "tickRange" : "msRange")}", "V5", $"首段起点必须等于裁剪起点 {clipStart}"));
                        }
                        else if (expectStart is { } prevEnd && Math.Abs(s - prevEnd) > Eps)
                        {
                            errors.Add(new ValidationError($"clips[{i}].speedSegments[{segIdx}].{(isDemo ? "tickRange" : "msRange")}", "V5", $"速度段必须首尾相接（期望起点 {prevEnd}，实际 {s}）"));
                        }
                        if (segIdx == c.SpeedSegments.Count - 1 && Math.Abs(e - clipEnd) > 0.01)
                            errors.Add(new ValidationError($"clips[{i}].speedSegments[{segIdx}].{(isDemo ? "tickRange" : "msRange")}", "V5", $"末段终点必须等于裁剪终点 {clipEnd}"));
                    }
                }
            }

            // V6 击杀事件
            for (var j = 0; j < c.KillEvents.Count; j++)
            {
                var k = c.KillEvents[j];
                var p = $"clips[{i}].killEvents[{j}]";
                if (isDemo)
                {
                    if (k.Ms is not null || k.Tick is null)
                        errors.Add(new ValidationError($"{p}.tick", "V6", "demo 片段击杀事件必须用 tick（ms 必须为 null）"));
                    else if (c.TickStart is { } ts && c.TickEnd is { } te && (k.Tick < ts || k.Tick > te))
                        errors.Add(new ValidationError($"{p}.tick", "V6", "击杀 tick 必须落在裁剪区间内"));
                }
                else
                {
                    if (k.Tick is not null || k.Ms is null)
                        errors.Add(new ValidationError($"{p}.ms", "V6", "mp4 片段击杀事件必须用 ms（tick 必须为 null）"));
                    else if (c.MsStart is { } ms && c.MsEnd is { } me && (k.Ms < ms - Eps || k.Ms > me + Eps))
                        errors.Add(new ValidationError($"{p}.ms", "V6", "击杀 ms 必须落在裁剪区间内"));
                }
            }

            // V7 pov
            if (isDemo)
            {
                if (c.Pov is null || string.IsNullOrWhiteSpace(c.Pov.PlayerSteamid) || !EdlConstants.PovModes.Contains(c.Pov.Mode))
                    errors.Add(new ValidationError($"clips[{i}].pov", "V7", "demo 片段必须提供 pov.playerSteamid 与合法 pov.mode"));
            }
            else if (c.Pov is not null)
            {
                errors.Add(new ValidationError($"clips[{i}].pov", "V7", "mp4 片段 pov 必须为 null"));
            }
        }

        // ---------- V8 V9 转场 ----------
        var ordered = clips.OrderBy(c => c.Order).ToList();
        var orderedIdx = new Dictionary<string, int>();
        for (var i = 0; i < ordered.Count; i++) orderedIdx[ordered[i].Id] = i;

        var seenPairs = new HashSet<string>();
        for (var k = 0; k < transitions.Count; k++)
        {
            var t = transitions[k];
            var p = $"transitions[{k}]";
            if (t.BetweenClipIds is not { Length: 2 })
            {
                errors.Add(new ValidationError($"{p}.betweenClipIds", "V8", "betweenClipIds 必须为两个 clip id"));
                continue;
            }
            var a = t.BetweenClipIds[0];
            var b = t.BetweenClipIds[1];
            if (!orderedIdx.TryGetValue(a, out var ia) || !orderedIdx.TryGetValue(b, out var ib))
            {
                errors.Add(new ValidationError($"{p}.betweenClipIds", "V8", "betweenClipIds 引用了不存在的 clip"));
                continue;
            }
            if (ib != ia + 1)
                errors.Add(new ValidationError($"{p}.betweenClipIds", "V8", "转场只能连接 order 相邻的两片段（前,后）"));
            if (!seenPairs.Add($"{a}|{b}"))
                errors.Add(new ValidationError($"{p}.betweenClipIds", "V8", "同一对片段最多 1 个转场"));
            if (!EdlConstants.TransitionTypes.Contains(t.Type))
                errors.Add(new ValidationError($"{p}.type", "V8", $"非法转场类型: {t.Type}"));

            // V9 时长
            if (ib == ia + 1)
            {
                var durA = TimelineMath.ClipOutDur(ordered[ia], TimelineMath.TickrateOf(edl, ordered[ia]));
                var durB = TimelineMath.ClipOutDur(ordered[ib], TimelineMath.TickrateOf(edl, ordered[ib]));
                var limit = Math.Min(durA, durB) / 2.0;
                if (t.DurationMs <= 0 || t.DurationMs > limit + Eps)
                    errors.Add(new ValidationError($"{p}.durationMs", "V9", $"转场时长必须在 (0, {limit}] 内"));
            }
        }

        // ---------- V10 音频 ----------
        if (audio.GameVolume < 0 || audio.GameVolume > 1 + Eps)
            errors.Add(new ValidationError("audio.gameVolume", "V10", "gameVolume 必须在 [0,1]"));
        if (audio.MusicVolume < 0 || audio.MusicVolume > 1 + Eps)
            errors.Add(new ValidationError("audio.musicVolume", "V10", "musicVolume 必须在 [0,1]"));
        if (audio.MusicOffsetMs < 0)
            errors.Add(new ValidationError("audio.musicOffsetMs", "V10", "musicOffsetMs 必须 >= 0"));
        if (audio.MusicPath is not null && checkMusicFile && projectDir is not null)
        {
            var full = Path.Combine(projectDir, audio.MusicPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
                errors.Add(new ValidationError("audio.musicPath", "V10", $"音乐文件不存在: {audio.MusicPath}"));
        }

        // ---------- V11 输出 ----------
        if (output is null)
        {
            errors.Add(new ValidationError("output", "V11", "output 不能为空"));
        }
        else
        {
            if (output.Width < 640 || output.Width > 3840 || output.Width % 2 != 0)
                errors.Add(new ValidationError("output.width", "V11", "width 必须在 [640,3840] 且为偶数"));
            if (output.Height < 640 || output.Height > 3840 || output.Height % 2 != 0)
                errors.Add(new ValidationError("output.height", "V11", "height 必须在 [640,3840] 且为偶数"));
            if (output.Fps != 30 && output.Fps != 60)
                errors.Add(new ValidationError("output.fps", "V11", "fps 必须为 30 或 60"));
        }

        // ---------- V12 M1 限制 ----------
        for (var i = 0; i < sources.Count; i++)
        {
            if (sources[i].Type != "mp4")
                errors.Add(new ValidationError($"sources[{i}].type", "V12", "M1 仅支持 mp4 源"));
        }
        if (edl.Overlays is { Count: > 0 })
            errors.Add(new ValidationError("overlays", "V12", "M1 阶段 overlays 必须为空"));
        if (audio.Beats is { Count: > 0 })
            errors.Add(new ValidationError("audio.beats", "V12", "M1 阶段 audio.beats 必须为空"));

        return errors;
    }
}