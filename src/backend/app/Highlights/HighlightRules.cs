using CsVideoEditing.Edl;
using CsVideoEditing.Sidecar;

namespace CsVideoEditing.Highlights;

/// <summary>高光规则权重（L0 §5.6 v1，可配）。</summary>
public record HighlightWeights
{
    public double Kill5 { get; init; } = 100;
    public double Kill4 { get; init; } = 70;
    public double Kill3 { get; init; } = 45;
    public double Ace { get; init; } = 120;
    public double Clutch { get; init; } = 60;
    public double HeadshotPer { get; init; } = 5;
    public double Noscope { get; init; } = 15;
    public double ThroughSmoke { get; init; } = 15;
    public double Knife { get; init; } = 25;
}

/// <summary>选段参数（默认值来自 L0 §5.6 与 §5.5）。</summary>
public record HighlightOptions
{
    /// <summary>默认取 top 8。</summary>
    public int TopN { get; init; } = 8;
    /// <summary>窗口 = 首杀前 2s ~ 末杀后 1.5s。</summary>
    public int WindowBeforeMs { get; init; } = 2000;
    public int WindowAfterMs { get; init; } = 1500;
    /// <summary>击杀慢放窗口默认 前 0.3s ~ 后 0.8s（L0 §5.5）。</summary>
    public int SlowBeforeMs { get; init; } = 300;
    public int SlowAfterMs { get; init; } = 800;
    /// <summary>同一玩家同一回合内相邻击杀间隔超过该值则拆成两条候选链。</summary>
    public int MultikillGapMs { get; init; } = 5000;
    /// <summary>慢放录制帧率：60/120/240/300，rate = 60 / recordFps（默认 300 → rate 0.2）。</summary>
    public int SlowRecordFps { get; init; } = 300;
    public string? PlayerSteamid { get; init; }
    public HighlightWeights Weights { get; init; } = new();
}

public record HighlightCandidate
{
    public string PlayerSteamid { get; init; } = "";
    public string PlayerName { get; init; } = "";
    public int RoundNum { get; init; }
    public double Score { get; init; }
    public List<string> Reasons { get; init; } = [];
    public List<SidecarKill> Kills { get; init; } = [];
    public long TickStart { get; init; }
    public long TickEnd { get; init; }
}

/// <summary>
/// 高光规则引擎（L0 §5.6）：输入边车解析事件，输出候选片段（含窗口与评分），
/// 再由 <see cref="ToClip"/> 转成带默认慢放段的 demo Clip。
/// </summary>
public static class HighlightRules
{
    public static List<HighlightCandidate> Build(DemoParseResult demo, HighlightOptions? options = null)
    {
        var opt = options ?? new HighlightOptions();
        var w = opt.Weights;
        var tickrate = demo.Tickrate > 0 ? demo.Tickrate : 64;
        var gapTicks = (long)Math.Round(opt.MultikillGapMs / 1000.0 * tickrate);
        var beforeTicks = (long)Math.Round(opt.WindowBeforeMs / 1000.0 * tickrate);
        var afterTicks = (long)Math.Round(opt.WindowAfterMs / 1000.0 * tickrate);

        var rounds = demo.Rounds ?? [];
        var roundByNum = new Dictionary<int, SidecarRound>();
        foreach (var r in rounds) roundByNum[r.Num] = r;
        var teamByPlayer = new Dictionary<string, string>(StringComparer.Ordinal);
        var nameByPlayer = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in demo.Players ?? [])
        {
            teamByPlayer[p.Steamid] = p.Team ?? "";
            nameByPlayer[p.Steamid] = p.Name ?? "";
        }

        int RoundOf(long tick)
        {
            foreach (var r in rounds)
                if (tick >= r.StartTick && tick <= r.EndTick) return r.Num;
            return 0;
        }

        var allKills = (demo.Kills ?? [])
            .Where(k => !string.IsNullOrWhiteSpace(k.AttackerSteamid))
            .OrderBy(k => k.Tick)
            .ToList();

        // 统计口径用「全部击杀」（与仅看某玩家无关）
        var roundKillsByPlayer = new Dictionary<(int Round, string Player), int>();
        var roundLastKillByPlayer = new Dictionary<(int Round, string Player), long>();
        var roundTeamKills = new Dictionary<(int Round, string Team), int>();
        foreach (var k in allKills)
        {
            var rn = RoundOf(k.Tick);
            var key = (rn, k.AttackerSteamid);
            roundKillsByPlayer[key] = roundKillsByPlayer.GetValueOrDefault(key) + 1;
            roundLastKillByPlayer[key] = Math.Max(roundLastKillByPlayer.GetValueOrDefault(key), k.Tick);
            var team = teamByPlayer.GetValueOrDefault(k.AttackerSteamid, "");
            if (team.Length > 0)
                roundTeamKills[(rn, team)] = roundTeamKills.GetValueOrDefault((rn, team)) + 1;
        }

        var scoped = opt.PlayerSteamid is { Length: > 0 } only
            ? allKills.Where(k => k.AttackerSteamid == only).ToList()
            : allKills;

        var candidates = new List<HighlightCandidate>();
        foreach (var group in scoped.GroupBy(k => (Round: RoundOf(k.Tick), k.AttackerSteamid)))
        {
            var ordered = group.OrderBy(k => k.Tick).ToList();
            var chains = new List<List<SidecarKill>>();
            foreach (var k in ordered)
            {
                if (chains.Count == 0 || k.Tick - chains[^1][^1].Tick > gapTicks)
                    chains.Add([k]);
                else
                    chains[^1].Add(k);
            }

            foreach (var chain in chains)
            {
                var rn = group.Key.Round;
                var sid = group.Key.AttackerSteamid;
                var n = chain.Count;
                double score = n >= 5 ? w.Kill5 : n == 4 ? w.Kill4 : n == 3 ? w.Kill3 : 0;
                var reasons = new List<string>();
                if (n >= 5) reasons.Add("5K");
                else if (n == 4) reasons.Add("4K");
                else if (n == 3) reasons.Add("3K");

                var headshots = 0;
                var noscopes = 0;
                var smokes = 0;
                var knives = 0;
                foreach (var k in chain)
                {
                    if (k.Headshot) headshots++;
                    if (k.Noscope) noscopes++;
                    if (k.ThroughSmoke) smokes++;
                    if (IsKnife(k.Weapon)) knives++;
                }
                if (headshots > 0) { score += headshots * w.HeadshotPer; reasons.Add($"爆头x{headshots}"); }
                if (noscopes > 0) { score += noscopes * w.Noscope; reasons.Add("盲狙"); }
                if (smokes > 0) { score += smokes * w.ThroughSmoke; reasons.Add("穿烟"); }
                if (knives > 0) { score += knives * w.Knife; reasons.Add("刀杀"); }

                // ACE：同一回合该玩家总击杀 ≥ 5（5v5 即清场）
                if (roundKillsByPlayer.GetValueOrDefault((rn, sid)) >= 5)
                {
                    score += w.Ace;
                    reasons.Add("ACE");
                }

                // 残局 clutch（近似）：回合获胜方、该玩家有击杀、且该回合其所在队伍其他队友 0 击杀，
                // 并且本链包含他在该回合的最后一杀。无存活/经济数据，属近似判定，待真实 demo 校正。
                if (roundByNum.TryGetValue(rn, out var round)
                    && teamByPlayer.TryGetValue(sid, out var team) && team.Length > 0
                    && round.Winner == team
                    && roundKillsByPlayer.GetValueOrDefault((rn, sid)) >= 1
                    && roundTeamKills.GetValueOrDefault((rn, team)) == roundKillsByPlayer[(rn, sid)]
                    && roundLastKillByPlayer.GetValueOrDefault((rn, sid)) == chain[^1].Tick)
                {
                    score += w.Clutch;
                    reasons.Add("CLUTCH(近似)");
                }

                var first = chain[0].Tick;
                var last = chain[^1].Tick;
                var tickStart = Math.Max(0, first - beforeTicks);
                var tickEnd = Math.Max(tickStart + 1, last + afterTicks);
                candidates.Add(new HighlightCandidate
                {
                    PlayerSteamid = sid,
                    PlayerName = nameByPlayer.GetValueOrDefault(sid, ""),
                    RoundNum = rn,
                    Score = score,
                    Reasons = reasons,
                    Kills = chain,
                    TickStart = tickStart,
                    TickEnd = tickEnd
                });
            }
        }

        var topN = opt.TopN > 0 ? opt.TopN : 8;
        return candidates
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.TickStart)
            .ThenBy(c => c.PlayerSteamid, StringComparer.Ordinal)
            .Take(topN)
            .ToList();
    }

    /// <summary>候选 → EDL demo Clip（默认慢放段按击杀窗口合并，覆盖整个裁剪区间且满足 V4/V5/V6/V7）。</summary>
    public static Clip ToClip(HighlightCandidate c, string sourceId, int order, int tickrate, HighlightOptions? options = null)
    {
        var opt = options ?? new HighlightOptions();
        var fps = EdlConstants.RecordFpsAllowed.Contains(opt.SlowRecordFps) ? opt.SlowRecordFps : 300;
        var slowRate = 60.0 / fps;
        var slowBeforeTicks = (long)Math.Round(opt.SlowBeforeMs / 1000.0 * tickrate);
        var slowAfterTicks = (long)Math.Round(opt.SlowAfterMs / 1000.0 * tickrate);

        var windows = c.Kills
            .Select(k => (Start: Math.Max(c.TickStart, k.Tick - slowBeforeTicks), End: Math.Min(c.TickEnd, k.Tick + slowAfterTicks)))
            .Where(x => x.End > x.Start)
            .OrderBy(x => x.Start)
            .ToList();
        var merged = new List<(long Start, long End)>();
        foreach (var win in windows)
        {
            if (merged.Count > 0 && win.Start <= merged[^1].End)
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, win.End));
            else
                merged.Add(win);
        }

        var segments = new List<SpeedSegment>();
        var cursor = c.TickStart;
        foreach (var (start, end) in merged)
        {
            if (start > cursor)
                segments.Add(new SpeedSegment(1.0) { TickRange = [cursor, start], RecordFps = 60 });
            segments.Add(new SpeedSegment(slowRate) { TickRange = [start, end], RecordFps = fps });
            cursor = end;
        }
        if (cursor < c.TickEnd || segments.Count == 0)
            segments.Add(new SpeedSegment(1.0) { TickRange = [cursor, Math.Max(cursor + 1, c.TickEnd)], RecordFps = 60 });

        var kills = c.Kills.Select(k => new KillEvent(Ids.New("k"))
        {
            Tick = k.Tick,
            AttackerSteamid = k.AttackerSteamid,
            VictimSteamid = k.VictimSteamid,
            Weapon = k.Weapon,
            Headshot = k.Headshot,
            Noscope = k.Noscope,
            ThroughSmoke = k.ThroughSmoke
        }).ToList();

        return new Clip(Ids.New("c"), sourceId, order)
        {
            TickStart = c.TickStart,
            TickEnd = c.TickEnd,
            Pov = new Pov(c.PlayerSteamid, "in-eye"),
            SpeedSegments = segments,
            KillEvents = kills,
            Media = new ClipMedia("needs_record")
        };
    }

    private static bool IsKnife(string? weapon)
    {
        if (string.IsNullOrWhiteSpace(weapon)) return false;
        var wl = weapon.ToLowerInvariant();
        return wl.Contains("knife") || wl.Contains("bayonet");
    }
}