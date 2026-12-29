using CsVideoEditing.Edl;
using CsVideoEditing.Highlights;
using CsVideoEditing.Sidecar;

namespace CsVideoEditing.Tests;

/// <summary>高光规则引擎纯逻辑测试（L0 §5.6）。</summary>
public class HighlightsTests
{
    private static DemoParseResult SampleDemo()
    {
        var players = new List<SidecarPlayer>
        {
            new("765A", "donk", "T"),
            new("765G", "teammate", "T"),
            new("765B", "b", "CT"),
            new("765C", "c", "CT"),
            new("765D", "d", "CT"),
            new("765E", "e", "CT"),
            new("765F", "f", "CT"),
            new("765H", "h", "CT"),
        };
        var rounds = new List<SidecarRound>
        {
            new(1, 1000, 3000, "T", "t_win_elimination"),
            new(2, 3200, 4000, "CT", "ct_win_elimination"),
            new(3, 4200, 6000, "T", "t_win_elimination"),
        };
        var kills = new List<SidecarKill>
        {
            // 回合 1：g 先杀一个（让 A 的队伍总击杀 != A 个人击杀 → 不触发近似 clutch）
            K(1100, "765G", "765H", "ak47"),
            K(1200, "765A", "765B", "ak47", headshot: true),
            K(1250, "765A", "765C", "ak47", headshot: true),
            K(1300, "765A", "765D", "ak47", headshot: true),
            K(1350, "765A", "765E", "awp", noscope: true),
            K(1400, "765A", "765F", "knife_t", smoke: true),
            // 回合 2：b 单人收尾（CT 队友无击杀，且本链含 b 最后一杀）→ 近似 clutch
            K(3400, "765B", "765A", "m4a1"),
            K(3500, "765B", "765G", "m4a1"),
            // 回合 3：队友也有击杀（不触发近似 clutch）；同一玩家同回合两杀间隔 400 ticks = 6.25s > 5s → 拆成两条链
            K(4250, "765G", "765D", "ak47"),
            K(4300, "765A", "765B", "ak47"),
            K(4700, "765A", "765C", "ak47"),
            // 无 attacker（世界击杀/自杀）应被忽略
            K(4400, "", "765D", "world"),
        };
        return new DemoParseResult(64, "de_mirage", 6000, players, rounds, kills);
    }

    private static SidecarKill K(long tick, string attacker, string victim, string weapon,
        bool headshot = false, bool noscope = false, bool smoke = false)
        => new(tick, attacker, victim, weapon, headshot, noscope, smoke, null, null, null);

    [Fact]
    public void Five_kill_ace_with_bonus_scores_correctly()
    {
        var candidates = HighlightRules.Build(SampleDemo());
        var ace = candidates.Single(c => c.PlayerSteamid == "765A" && c.RoundNum == 1 && c.Kills.Count == 5);
        // 5K 100 + ACE 120 + 爆头 3*5 + 盲狙 15 + 穿烟 15 + 刀杀 25 = 290
        Assert.Equal(290, ace.Score, 3);
        Assert.Equal("donk", ace.PlayerName);
        Assert.Contains("5K", ace.Reasons);
        Assert.Contains("ACE", ace.Reasons);
        Assert.Contains("爆头x3", ace.Reasons);
        Assert.Contains("盲狙", ace.Reasons);
        Assert.Contains("穿烟", ace.Reasons);
        Assert.Contains("刀杀", ace.Reasons);
        Assert.DoesNotContain(ace.Reasons, r => r.StartsWith("CLUTCH"));
        // 窗口：首杀 1200 前 2s(128 ticks)=1072 ~ 末杀 1400 后 1.5s(96 ticks)=1496
        Assert.Equal(1072, ace.TickStart);
        Assert.Equal(1496, ace.TickEnd);
    }

    [Fact]
    public void Clutch_approximation_flags_solo_carry_round_win()
    {
        var candidates = HighlightRules.Build(SampleDemo());
        var clutch = candidates.Single(c => c.PlayerSteamid == "765B" && c.RoundNum == 2);
        Assert.Equal(60, clutch.Score, 3);
        Assert.Contains(clutch.Reasons, r => r.StartsWith("CLUTCH"));
        Assert.Equal(2, clutch.Kills.Count);
    }

    [Fact]
    public void Multikill_gap_splits_chains()
    {
        var candidates = HighlightRules.Build(SampleDemo());
        var aRound3 = candidates.Where(c => c.PlayerSteamid == "765A" && c.RoundNum == 3).ToList();
        Assert.Equal(2, aRound3.Count);
        Assert.All(aRound3, c => Assert.Single(c.Kills));
        Assert.All(aRound3, c => Assert.Equal(0, c.Score, 3));
    }

    [Fact]
    public void TopN_and_player_filter_work()
    {
        var top1 = HighlightRules.Build(SampleDemo(), new HighlightOptions { TopN = 1 });
        Assert.Single(top1);
        Assert.Equal("765A", top1[0].PlayerSteamid);
        Assert.Equal(290, top1[0].Score, 3);

        var onlyB = HighlightRules.Build(SampleDemo(), new HighlightOptions { PlayerSteamid = "765B" });
        Assert.NotEmpty(onlyB);
        Assert.All(onlyB, c => Assert.Equal("765B", c.PlayerSteamid));
    }

    [Fact]
    public void ToClip_produces_valid_demo_clip_with_default_slow_motion_segments()
    {
        var demo = SampleDemo();
        var candidate = HighlightRules.Build(demo).Single(c => c.PlayerSteamid == "765A" && c.RoundNum == 1);
        var clip = HighlightRules.ToClip(candidate, "s-demo0001", 0, 64);

        Assert.Equal(1072, clip.TickStart);
        Assert.Equal(1496, clip.TickEnd);
        Assert.Null(clip.MsStart);
        Assert.Null(clip.MsEnd);
        Assert.Equal("in-eye", clip.Pov!.Mode);
        Assert.Equal("765A", clip.Pov.PlayerSteamid);
        Assert.Equal("needs_record", clip.Media.Status);
        Assert.Equal(5, clip.KillEvents.Count);

        // 5 个击杀窗口 前 0.3s(19 ticks) ~ 后 0.8s(51 ticks) 首尾重叠 → 合并为 1 段慢放
        // [1181,1451] rate 0.2 recordFps 300；前 [1072,1181]、后 [1451,1496] 正常速
        Assert.Equal(3, clip.SpeedSegments.Count);
        Assert.Equal([1072L, 1181L], clip.SpeedSegments[0].TickRange!);
        Assert.Equal(1.0, clip.SpeedSegments[0].Rate, 6);
        Assert.Equal(60, clip.SpeedSegments[0].RecordFps);
        Assert.Equal([1181L, 1451L], clip.SpeedSegments[1].TickRange!);
        Assert.Equal(0.2, clip.SpeedSegments[1].Rate, 6);
        Assert.Equal(300, clip.SpeedSegments[1].RecordFps);
        Assert.Equal([1451L, 1496L], clip.SpeedSegments[2].TickRange!);
        Assert.Equal(1.0, clip.SpeedSegments[2].Rate, 6);

        // 把 clip 塞进完整 EDL 应能通过 V1~V12 校验
        var edl = new EdlDoc(1, new OutputSettings(1920, 1080, 60), new EdlMeta("hl", "t", "t"))
        {
            Sources = [new Source("s-demo0001", "demo", "D:/x.dem") { Tickrate = 64, Map = "de_mirage" }],
            Clips = [clip]
        };
        var errors = EdlValidator.Validate(edl, null, checkMusicFile: false);
        Assert.True(errors.Count == 0, string.Join("; ", errors.Select(e => $"{e.Rule}:{e.Path}:{e.Reason}")));
    }
}