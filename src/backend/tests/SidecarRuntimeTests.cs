using CsVideoEditing.Api;
using CsVideoEditing.Sidecar;
using Microsoft.Extensions.Logging.Abstractions;

namespace CsVideoEditing.Tests;

/// <summary>边车进程管理与真实 Python 边车集成测试（需要 src/sidecar/.venv 已装依赖）。</summary>
public class SidecarRuntimeTests
{
    private static SidecarRuntime CreateRuntime()
    {
        var root = TestUtils.RepoRoot();
        var paths = new AppPaths(Path.Combine(root, "src", "backend", "app"), Path.Combine(root, "data"), null, null);
        return new SidecarRuntime(new AppOptions(), paths, NullLogger<SidecarRuntime>.Instance);
    }

    [Fact]
    public async Task Beats_detects_tempo_and_maps_errors()
    {
        var root = TestUtils.RepoRoot();
        var audio = Path.Combine(root, "data", "e2e-assets", "click-120bpm.mp3");
        if (!File.Exists(audio)) return; // 测试素材由 scripts/e2e-m1.ps1 生成，缺失则跳过

        using var runtime = CreateRuntime();
        var beats = await runtime.DetectBeatsAsync(audio);
        Assert.InRange(beats.Bpm, 100, 140);
        Assert.True(beats.Beats.Count >= 10, $"beats={beats.Beats.Count}");
        Assert.NotEmpty(beats.Onsets);

        // 相邻节拍间隔 ≈ 500ms（120 BPM）
        var gaps = beats.Beats.Zip(beats.Beats.Skip(1), (a, b) => b - a).ToList();
        Assert.InRange(gaps.Average(), 450, 550);

        var ex = await Assert.ThrowsAsync<ApiException>(() => runtime.DetectBeatsAsync(Path.Combine(root, "data", "e2e-assets", "no-such-audio.mp3")));
        Assert.Equal("AUDIO_DECODE_FAILED", ex.Code);
        Assert.Equal(400, ex.HttpStatus);
    }

    [Fact]
    public async Task Demo_parse_missing_file_maps_to_DEMO_NOT_FOUND()
    {
        using var runtime = CreateRuntime();
        var ex = await Assert.ThrowsAsync<ApiException>(() => runtime.ParseDemoAsync(Path.Combine(TestUtils.RepoRoot(), "data", "e2e-assets", "no-such.dem")));
        Assert.Equal("DEMO_NOT_FOUND", ex.Code);
        Assert.Equal(400, ex.HttpStatus);
    }
}