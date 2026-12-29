using System.Text.Json;
using CsVideoEditing.Api;

namespace CsVideoEditing.Media;

public record MediaProbe(double DurationMs, int Width, int Height, double Fps, bool HasVideo, bool HasAudio);

/// <summary>FFmpeg 运行环境：定位可执行文件、探测可用编码器、ffprobe 媒体信息。</summary>
public class FfmpegRuntime
{
    private readonly AppPaths _paths;
    private readonly ILogger<FfmpegRuntime> _logger;
    private readonly FfmpegRunner _runner;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private bool _initialized;
    private readonly List<string> _encoders = [];

    public string? FfmpegPath { get; private set; }
    public string? FfprobePath { get; private set; }
    public IReadOnlyList<string> Encoders => _encoders;
    public bool Found => FfmpegPath is not null;

    public FfmpegRuntime(AppPaths paths, FfmpegRunner runner, ILogger<FfmpegRuntime> logger)
    {
        _paths = paths;
        _runner = runner;
        _logger = logger;
    }

    public async Task EnsureInitializedAsync(CancellationToken ct = default)
    {
        if (_initialized) return;
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_initialized) return;
            // 初始化是进程级共享状态，不受单个请求取消影响（否则一次超时的 /api/health 会把编码器缓存置空）
            await InitAsync(CancellationToken.None).ConfigureAwait(false);
            _initialized = true;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task InitAsync(CancellationToken ct)
    {
        FfmpegPath = Locate(_paths.ConfiguredFfmpeg, "ffmpeg.exe");
        FfprobePath = Locate(_paths.ConfiguredFfprobe, "ffprobe.exe");
        _encoders.Clear();
        if (FfmpegPath is null)
        {
            _logger.LogWarning("未找到 ffmpeg（配置/third_party/PATH 均无）");
            return;
        }

        var lines = new List<string>();
        await _runner.RunAsync(FfmpegPath, FfmpegArgs.ListEncoders(), null, ct, line =>
        {
            lock (lines) lines.Add(line);
        }).ConfigureAwait(false);

        foreach (var enc in FfmpegArgs.EncoderOrder)
        {
            bool listed;
            lock (lines) listed = lines.Any(l => l.Contains(enc, StringComparison.Ordinal));
            if (!listed) continue;
            try
            {
                using var trialCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var trial = await _runner.RunAsync(FfmpegPath, FfmpegArgs.TrialEncoder(enc), null, trialCts.Token).ConfigureAwait(false);
                if (trial.ExitCode == 0) _encoders.Add(enc);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "编码器试编异常 {Enc}", enc);
            }
        }
        _logger.LogInformation("ffmpeg={Ffmpeg} 可用编码器: {Encoders}", FfmpegPath, string.Join(",", _encoders));
    }

    private string? Locate(string? configured, string exeName)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (File.Exists(configured)) return configured;
            _logger.LogWarning("配置的 {Exe} 不存在: {Path}", exeName, configured);
        }

        // 从 contentRoot 逐级上溯找 third_party/ffmpeg/bin/
        var dir = _paths.ContentRoot;
        for (var i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
        {
            var candidate = Path.Combine(dir, "third_party", "ffmpeg", "bin", exeName);
            if (File.Exists(candidate)) return candidate;
            dir = Path.GetDirectoryName(dir);
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var entry in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(entry.Trim(), exeName);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
                // PATH 中含非法字符的条目，跳过
            }
        }
        return null;
    }

    /// <summary>ffprobe 探测媒体信息（04 §1）。</summary>
    public async Task<MediaProbe> ProbeAsync(string path, CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        if (!File.Exists(path)) throw ApiException.FileNotFound(path);
        if (FfprobePath is null) throw ApiException.FfmpegMissing("未找到 ffprobe");

        var probeLines = new List<string>();
        var res = await _runner.RunAsync(FfprobePath, FfmpegArgs.Probe(path), null, ct, line =>
        {
            lock (probeLines) probeLines.Add(line);
        }).ConfigureAwait(false);
        if (res.ExitCode != 0) throw ApiException.FfprobeFailed(res.StderrTail);

        string probeJson;
        lock (probeLines) probeJson = string.Join("\n", probeLines);

        try
        {
            using var doc = JsonDocument.Parse(ExtractJson(probeJson));
            var root = doc.RootElement;

            double durationMs = 0;
            if (root.TryGetProperty("format", out var fmt) && fmt.TryGetProperty("duration", out var dEl)
                && double.TryParse(dEl.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d))
                durationMs = d * 1000.0;

            int width = 0, height = 0;
            double fps = 0;
            var hasVideo = false;
            var hasAudio = false;

            if (root.TryGetProperty("streams", out var streams))
            {
                foreach (var st in streams.EnumerateArray())
                {
                    var type = st.TryGetProperty("codec_type", out var t) ? t.GetString() : null;
                    if (type == "audio") hasAudio = true;
                    if (type == "video" && !hasVideo)
                    {
                        var dispositionAttachedPic = false;
                        if (st.TryGetProperty("disposition", out var disp) && disp.TryGetProperty("attached_pic", out var ap))
                            dispositionAttachedPic = ap.GetInt32() == 1;
                        if (dispositionAttachedPic) continue; // 封面图不算视频流
                        hasVideo = true;
                        if (st.TryGetProperty("width", out var w)) width = w.GetInt32();
                        if (st.TryGetProperty("height", out var h)) height = h.GetInt32();
                        if (st.TryGetProperty("avg_frame_rate", out var fr)) fps = ParseFraction(fr.GetString());
                        if (fps <= 0 && st.TryGetProperty("r_frame_rate", out var rfr)) fps = ParseFraction(rfr.GetString());
                    }
                }
            }

            if (!hasVideo) throw ApiException.SourceUnsupported($"文件不含视频流: {Path.GetFileName(path)}");
            return new MediaProbe(durationMs, width, height, Math.Round(fps, 3), hasVideo, hasAudio);
        }
        catch (ApiException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "解析 ffprobe 输出失败 {Path}", path);
            throw ApiException.FfprobeFailed("无法解析 ffprobe 输出: " + ex.Message);
        }
    }

    /// <summary>ffprobe 输出可能夹在 stderr 尾部队列里（-v quiet 正常只有 JSON），截取首个 '{' 到末个 '}'。</summary>
    private static string ExtractJson(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) throw new JsonException("ffprobe 输出不含 JSON");
        return text[start..(end + 1)];
    }

    private static double ParseFraction(string? frac)
    {
        if (string.IsNullOrWhiteSpace(frac)) return 0;
        var parts = frac.Split('/');
        if (parts.Length == 2 &&
            double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var a) &&
            double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var b) && b != 0)
            return a / b;
        return double.TryParse(frac, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
    }
}