using CsVideoEditing;
using CsVideoEditing.Edl;
using CsVideoEditing.Jobs;
using CsVideoEditing.Media;
using CsVideoEditing.Projects;
using Microsoft.Extensions.Logging.Abstractions;

namespace CsVideoEditing.Tests;

public class RenderJobTests
{
    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        for (var i = 0; i < 10; i++)
        {
            if (Directory.Exists(Path.Combine(dir, "docs", "spec"))) return dir;
            dir = Path.GetDirectoryName(dir)!;
        }
        throw new InvalidOperationException("找不到仓库根目录");
    }

    [Fact]
    public async Task Render_Pipeline_ProducesMp4WithCorrectDurationAndAudio()
    {
        var root = RepoRoot();
        var dataDir = TestUtils.NewTempDir("render");
        var paths = new AppPaths(root, dataDir, null, null);
        var runner = new FfmpegRunner(NullLogger<FfmpegRunner>.Instance);
        var ff = new FfmpegRuntime(paths, runner, NullLogger<FfmpegRuntime>.Instance);
        await ff.EnsureInitializedAsync();
        if (ff.FfmpegPath is null) return; // 无 ffmpeg 跳过

        // 生成测试素材：a.mp4/b.mp4 各 2s 640x360 60fps 含音频；bgm.mp3 5s
        var assets = Path.Combine(dataDir, "assets");
        Directory.CreateDirectory(assets);
        async Task<string?> Gen(string name, params string[] args)
        {
            var p = Path.Combine(assets, name);
            var r = await runner.RunAsync(ff.FfmpegPath!, [.. args, "-y", p], null, CancellationToken.None);
            return r.ExitCode == 0 && File.Exists(p) ? p : null;
        }
        var a = await Gen("a.mp4", "-f", "lavfi", "-i", "testsrc=size=640x360:rate=60:duration=2",
            "-f", "lavfi", "-i", "sine=frequency=440:duration=2", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", "-shortest");
        var b = await Gen("b.mp4", "-f", "lavfi", "-i", "smptebars=size=640x360:rate=60:duration=2",
            "-f", "lavfi", "-i", "sine=frequency=660:duration=2", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", "-shortest");
        var bgm = await Gen("bgm.mp3", "-f", "lavfi", "-i", "sine=frequency=220:duration=5");
        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.NotNull(bgm);

        var store = new ProjectStore(paths, NullLogger<ProjectStore>.Instance);
        var meta = store.Create("测试工程", new OutputSettings(1280, 720, 60));
        var projectDir = paths.ProjectDir(meta.Id);
        Directory.CreateDirectory(Path.Combine(projectDir, "audio"));
        File.Copy(bgm!, Path.Combine(projectDir, "audio", "bgm.mp3"));

        var edl = store.ReadEdl(meta.Id);
        edl = edl with
        {
            Sources =
            [
                new Source("s-a", "mp4", a!) { DurationMs = 2000, Width = 640, Height = 360, Fps = 60 },
                new Source("s-b", "mp4", b!) { DurationMs = 2000, Width = 640, Height = 360, Fps = 60 }
            ],
            Clips =
            [
                new Clip("c-a", "s-a", 0)
                {
                    MsStart = 0, MsEnd = 1500,
                    SpeedSegments = [new SpeedSegment(1.0) { MsRange = [0, 1000] }, new SpeedSegment(0.25) { MsRange = [1000, 1500] }],
                    Media = new ClipMedia("ready")
                },
                new Clip("c-b", "s-b", 1)
                {
                    MsStart = 0, MsEnd = 2000,
                    SpeedSegments = [new SpeedSegment(1.0) { MsRange = [0, 2000] }],
                    Media = new ClipMedia("ready")
                }
            ],
            Transitions = [new Transition("fade", 400) { BetweenClipIds = ["c-a", "c-b"] }],
            Audio = new AudioSettings { MusicPath = "audio/bgm.mp3", MusicOffsetMs = 0, GameVolume = 0.3, MusicVolume = 0.9, Ducking = true }
        };
        store.SaveEdl(meta.Id, edl);
        var saved = store.ReadEdl(meta.Id);
        Assert.Equal(4600, TimelineMath.Layout(saved).Total, 6);

        var renderJob = new RenderJob(paths, store, ff, runner, NullLogger<RenderJob>.Instance);
        var progress = new List<double>();
        var artifacts = new List<string>();
        var warnings = new List<string>();
        var ctx = new JobContext
        {
            JobId = "j-test",
            ProjectId = meta.Id,
            ReportProgress = p => progress.Add(p),
            AddArtifact = artifacts.Add,
            AddWarning = warnings.Add
        };
        await renderJob.CreateWork(meta.Id, "720p60")(ctx, CancellationToken.None);

        Assert.Single(artifacts);
        Assert.StartsWith("output/", artifacts[0]);
        var outFile = Path.Combine(projectDir, artifacts[0]);
        Assert.True(File.Exists(outFile));
        Assert.NotEmpty(progress);
        Assert.True(progress[^1] >= 0.99);

        var outProbe = await ff.ProbeAsync(outFile);
        Assert.Equal(1280, outProbe.Width);
        Assert.Equal(720, outProbe.Height);
        Assert.InRange(outProbe.Fps, 59.9, 60.1);
        Assert.True(outProbe.HasAudio);
        // 4.6s ± 1 帧（60fps → 16.7ms），放宽到 100ms 容忍音频垫帧
        Assert.InRange(outProbe.DurationMs, 4600 - 100, 4600 + 100);
    }

    [Fact]
    public async Task Render_Work_ThrowsBadRequest_WhenEmptyOrNotReady()
    {
        var root = RepoRoot();
        var dataDir = TestUtils.NewTempDir("render-pre");
        var paths = new AppPaths(root, dataDir, null, null);
        var runner = new FfmpegRunner(NullLogger<FfmpegRunner>.Instance);
        var ff = new FfmpegRuntime(paths, runner, NullLogger<FfmpegRuntime>.Instance);
        await ff.EnsureInitializedAsync();
        if (ff.FfmpegPath is null) return;

        var store = new ProjectStore(paths, NullLogger<ProjectStore>.Instance);
        var renderJob = new RenderJob(paths, store, ff, runner, NullLogger<RenderJob>.Instance);
        var ctx = new JobContext
        {
            JobId = "j-test", ProjectId = "p", ReportProgress = _ => { }, AddArtifact = _ => { }, AddWarning = _ => { }
        };

        var meta = store.Create("空工程", new OutputSettings(1920, 1080, 60));
        var ex1 = await Assert.ThrowsAsync<CsVideoEditing.Api.ApiException>(() => renderJob.CreateWork(meta.Id, "1080p60")(ctx, CancellationToken.None));
        Assert.Equal("BAD_REQUEST", ex1.Code);

        var edl = store.ReadEdl(meta.Id);
        edl = edl with
        {
            Sources = [new Source("s-x", "mp4", "D:/clips/x.mp4") { DurationMs = 5000 }],
            Clips =
            [
                new Clip("c-x", "s-x", 0)
                {
                    MsStart = 0, MsEnd = 1000,
                    SpeedSegments = [new SpeedSegment(1.0) { MsRange = [0, 1000] }],
                    Media = new ClipMedia("needs_record")
                }
            ]
        };
        store.SaveEdl(meta.Id, edl);
        var ex2 = await Assert.ThrowsAsync<CsVideoEditing.Api.ApiException>(() => renderJob.CreateWork(meta.Id, "720p60")(ctx, CancellationToken.None));
        Assert.Equal("BAD_REQUEST", ex2.Code);
        Assert.Contains("未就绪", ex2.Message);
    }
}