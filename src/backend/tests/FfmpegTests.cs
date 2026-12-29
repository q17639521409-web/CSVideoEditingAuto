using CsVideoEditing;
using CsVideoEditing.Media;
using Microsoft.Extensions.Logging.Abstractions;

namespace CsVideoEditing.Tests;

public class FfmpegArgsTests
{
    [Fact]
    public void Probe_Args_MatchTemplate()
    {
        var args = FfmpegArgs.Probe("D:/clips/a.mp4");
        Assert.Equal(["-v", "quiet", "-print_format", "json", "-show_format", "-show_streams", "D:/clips/a.mp4"], args);
    }

    [Fact]
    public void Proxy_Args_MatchTemplate_AndKeepGop1()
    {
        var args = FfmpegArgs.Proxy("in.mp4", 60, "out.mp4");
        Assert.Equal(
            ["-y", "-i", "in.mp4", "-an", "-vf", "scale=1280:-2,fps=60", "-c:v", "libx264", "-g", "1", "-crf", "20", "-preset", "veryfast", "out.mp4"],
            args);
    }

    [Theory]
    [InlineData("h264_nvenc", "-c:v", "h264_nvenc", "-preset", "p5", "-rc", "vbr", "-cq", "19", "-b:v", "0")]
    [InlineData("h264_qsv", "-c:v", "h264_qsv", "-preset", "medium", "-global_quality", "19")]
    [InlineData("h264_amf", "-c:v", "h264_amf", "-quality", "balanced", "-qp_i", "18", "-qp_p", "20")]
    [InlineData("libx264", "-c:v", "libx264", "-preset", "medium", "-crf", "18")]
    public void EncoderArgs_MatchTable(string encoder, params string[] expected)
    {
        Assert.Equal(expected, FfmpegArgs.EncoderArgs(encoder));
    }

    [Fact]
    public void TrialEncoder_UsesNullMuxer()
    {
        var args = FfmpegArgs.TrialEncoder("libx264");
        Assert.Contains("color=black:size=320x240:rate=60:duration=0.1", args);
        Assert.Equal(["-f", "null", "-"], args.TakeLast(3));
    }

    [Theory]
    [InlineData("frame= 10 fps=0.0 time=00:00:01.50 bitrate= 1.0kbits/s", 1.5)]
    [InlineData("time=01:02:03.25", 3723.25)]
    [InlineData("time=00:10:00", 600.0)]
    [InlineData("no time here", null)]
    public void Progress_ParseTimeSeconds(string line, double? expected)
    {
        var actual = FfmpegProgress.ParseTimeSeconds(line);
        if (expected is null) Assert.Null(actual);
        else Assert.Equal(expected.Value, actual!.Value, 3);
    }
}

/// <summary>真实 FFmpeg 集成测试：本机无 ffmpeg（third_party 缺失）时整类跳过。</summary>
public class FfmpegRuntimeRealTests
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

    private static (AppPaths Paths, FfmpegRunner Runner, FfmpegRuntime Runtime) CreateRuntime()
    {
        var root = RepoRoot();
        var tmp = TestUtils.NewTempDir("ff");
        var paths = new AppPaths(root, tmp, null, null);
        var runner = new FfmpegRunner(NullLogger<FfmpegRunner>.Instance);
        var runtime = new FfmpegRuntime(paths, runner, NullLogger<FfmpegRuntime>.Instance);
        return (paths, runner, runtime);
    }

    private static async Task<string?> GenerateSampleAsync(string ffmpegPath, string dir, int seconds = 3)
    {
        var runner = new FfmpegRunner(NullLogger<FfmpegRunner>.Instance);
        var outPath = Path.Combine(dir, "sample.mp4");
        var res = await runner.RunAsync(ffmpegPath,
            ["-y", "-f", "lavfi", "-i", $"testsrc=size=640x360:rate=60:duration={seconds}",
             "-f", "lavfi", "-i", $"sine=frequency=440:duration={seconds}",
             "-c:v", "libx264", "-preset", "veryfast", "-c:a", "aac", "-shortest", outPath], null, CancellationToken.None);
        return res.ExitCode == 0 && File.Exists(outPath) ? outPath : null;
    }

    [Fact]
    public async Task Runtime_Probe_And_Proxy_Work()
    {
        var (paths, runner, runtime) = CreateRuntime();
        await runtime.EnsureInitializedAsync();
        if (runtime.FfmpegPath is null || runtime.FfprobePath is null) return; // 无 ffmpeg 环境跳过

        Assert.Contains("libx264", runtime.Encoders);

        var sample = await GenerateSampleAsync(runtime.FfmpegPath, paths.DataRoot);
        Assert.NotNull(sample);

        var probe = await runtime.ProbeAsync(sample!);
        Assert.Equal(640, probe.Width);
        Assert.Equal(360, probe.Height);
        Assert.InRange(probe.DurationMs, 2500, 3500);
        Assert.InRange(probe.Fps, 59, 61);
        Assert.True(probe.HasAudio);

        var outPath = Path.Combine(paths.DataRoot, "proxy", "s-test.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        var progressSeen = new List<double>();
        var res = await runner.RunAsync(runtime.FfmpegPath, FfmpegArgs.Proxy(sample!, 60, outPath), line =>
        {
            var t = FfmpegProgress.ParseTimeSeconds(line);
            if (t is { } s) progressSeen.Add(s);
        }, CancellationToken.None);
        Assert.Equal(0, res.ExitCode);
        Assert.True(File.Exists(outPath));
        Assert.NotEmpty(progressSeen);

        var probeOut = await runtime.ProbeAsync(outPath);
        Assert.Equal(1280, probeOut.Width);
        Assert.Equal(720, probeOut.Height);
        Assert.False(probeOut.HasAudio);
    }

    [Fact]
    public async Task Probe_NonExistent_ThrowsFileNotFound()
    {
        var (paths, _, runtime) = CreateRuntime();
        var ex = await Assert.ThrowsAsync<CsVideoEditing.Api.ApiException>(() => runtime.ProbeAsync(Path.Combine(paths.DataRoot, "nope.mp4")));
        Assert.Equal("FILE_NOT_FOUND", ex.Code);
    }
}