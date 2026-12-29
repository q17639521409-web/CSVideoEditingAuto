using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using CsVideoEditing.Api;

namespace CsVideoEditing.Sidecar;

public record SidecarPlayer(string Steamid, string Name, string Team);
public record SidecarRound(int Num, long StartTick, long EndTick, string Winner, string Reason);

public record SidecarKill(
    long Tick, string AttackerSteamid, string VictimSteamid, string Weapon,
    bool Headshot, bool Noscope, bool ThroughSmoke,
    double? AttackerX, double? AttackerY, double? AttackerZ);

public record DemoParseResult(
    int Tickrate, string Map, long DurationTicks,
    List<SidecarPlayer> Players, List<SidecarRound> Rounds, List<SidecarKill> Kills);

public record BeatsResult(double Bpm, List<double> Beats, List<double> Onsets);

/// <summary>
/// Python 边车进程管理 + HTTP 客户端（07-M2边车契约）：
/// 懒启动（随机空闲端口，仅 127.0.0.1）→ /health 最长 10s 探活 → 请求转发 → 退出时按记录 PID 回收。
/// </summary>
public sealed class SidecarRuntime : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly AppOptions _options;
    private readonly AppPaths _paths;
    private readonly ILogger<SidecarRuntime> _logger;
    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Process? _process;
    private string? _baseUrl;

    public SidecarRuntime(AppOptions options, AppPaths paths, ILogger<SidecarRuntime> logger)
    {
        _options = options;
        _paths = paths;
        _logger = logger;
    }

    private bool IsRunning() => _process is { HasExited: false } && _baseUrl is not null;

    public async Task<DemoParseResult> ParseDemoAsync(string path, CancellationToken ct = default)
    {
        var el = await PostAsync("/parse/demo", new { path }, TimeSpan.FromSeconds(180), ct).ConfigureAwait(false);
        try
        {
            return el.Deserialize<DemoParseResult>(JsonOpts) ?? throw new JsonException("空响应");
        }
        catch (JsonException ex)
        {
            throw new ApiException("DEMO_PARSE_FAILED", 400, $"边车 /parse/demo 响应无法解析: {ex.Message}");
        }
    }

    public async Task<BeatsResult> DetectBeatsAsync(string path, CancellationToken ct = default)
    {
        var el = await PostAsync("/beats", new { path }, TimeSpan.FromSeconds(120), ct).ConfigureAwait(false);
        try
        {
            return el.Deserialize<BeatsResult>(JsonOpts) ?? throw new JsonException("空响应");
        }
        catch (JsonException ex)
        {
            throw new ApiException("AUDIO_DECODE_FAILED", 400, $"边车 /beats 响应无法解析: {ex.Message}");
        }
    }

    private async Task<JsonElement> PostAsync(string api, object body, TimeSpan timeout, CancellationToken ct)
    {
        var baseUrl = await EnsureStartedAsync(ct).ConfigureAwait(false);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        HttpResponseMessage resp;
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(body, JsonOpts), Encoding.UTF8, "application/json");
            resp = await _http.PostAsync(baseUrl + api, content, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ApiException("SIDECAR_TIMEOUT", 500, $"边车请求超时（{timeout.TotalSeconds:0}s）: {api}");
        }
        catch (HttpRequestException ex)
        {
            throw new ApiException("SIDECAR_MISSING", 500, $"边车不可用: {ex.Message}");
        }

        using (resp)
        {
            string text;
            try
            {
                text = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new ApiException("SIDECAR_TIMEOUT", 500, $"读取边车响应超时: {api}");
            }
            if (!resp.IsSuccessStatusCode) throw FromSidecarError((int)resp.StatusCode, text, api);
            try
            {
                using var doc = JsonDocument.Parse(text);
                return doc.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                throw new ApiException("SIDECAR_ERROR", 500, $"边车返回非 JSON 响应: {ex.Message}");
            }
        }
    }

    private ApiException FromSidecarError(int status, string body, string api)
    {
        string code = "SIDECAR_ERROR";
        string message = $"边车请求失败 HTTP {status}";
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                if (err.TryGetProperty("code", out var c) && c.GetString() is { Length: > 0 } cs) code = cs;
                if (err.TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } ms) message = ms;
            }
        }
        catch (JsonException)
        {
            message = $"边车请求失败 HTTP {status}: {body}";
        }
        _logger.LogWarning("边车错误 {Api} HTTP {Status} {Code}: {Message}", api, status, code, message);
        var httpStatus = status == 400 ? 400 : 500;
        return new ApiException(code, httpStatus, message);
    }

    private async Task<string> EnsureStartedAsync(CancellationToken ct)
    {
        if (IsRunning()) return _baseUrl!;
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (IsRunning()) return _baseUrl!;
            StopCore();

            var dir = LocateSidecarDir()
                ?? throw new ApiException("SIDECAR_MISSING", 500, "找不到 Python 边车目录（src/sidecar，可在 appsettings 配置 SidecarDir）");
            var python = LocatePython(dir)
                ?? throw new ApiException("SIDECAR_MISSING", 500, $"找不到边车 Python 解释器（期望 {Path.Combine(dir, ".venv", "Scripts", "python.exe")}，可在 appsettings 配置 SidecarPython）");

            var port = FreePort();
            var psi = new ProcessStartInfo
            {
                FileName = python,
                WorkingDirectory = dir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-m");
            psi.ArgumentList.Add("sidecar");
            psi.ArgumentList.Add("--port");
            psi.ArgumentList.Add(port.ToString());
            psi.ArgumentList.Add("--parent-pid");
            psi.ArgumentList.Add(Environment.ProcessId.ToString());
            psi.Environment["PYTHONUTF8"] = "1";

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            proc.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not null) _logger.LogDebug("[sidecar] {Line}", e.Data);
            };
            proc.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null) _logger.LogInformation("[sidecar] {Line}", e.Data);
            };
            try
            {
                proc.Start();
            }
            catch (Exception ex)
            {
                proc.Dispose();
                _logger.LogError(ex, "启动边车进程失败 python={Python}", python);
                throw new ApiException("SIDECAR_MISSING", 500, $"无法启动边车进程: {ex.Message}");
            }
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            var baseUrl = $"http://127.0.0.1:{port}";
            var deadline = DateTime.UtcNow.AddSeconds(10);
            var healthy = false;
            while (DateTime.UtcNow < deadline)
            {
                if (proc.HasExited) break;
                try
                {
                    using var pingCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    pingCts.CancelAfter(1000);
                    using var r = await _http.GetAsync(baseUrl + "/health", pingCts.Token).ConfigureAwait(false);
                    if (r.IsSuccessStatusCode)
                    {
                        var health = await r.Content.ReadAsStringAsync(pingCts.Token).ConfigureAwait(false);
                        _logger.LogInformation("边车就绪 {Url} {Health}", baseUrl, health);
                        healthy = true;
                        break;
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    // 单次探活超时，继续重试直到 10s 截止
                }
                catch (HttpRequestException)
                {
                    // 端口尚未监听，继续重试
                }
                await Task.Delay(200, ct).ConfigureAwait(false);
            }

            if (!healthy)
            {
                KillProc(proc);
                proc.Dispose();
                throw new ApiException("SIDECAR_MISSING", 500, $"边车 10 秒内未通过 /health 探活（python={python}，dir={dir}）");
            }

            _process = proc;
            _baseUrl = baseUrl;
            return baseUrl;
        }
        finally
        {
            _lock.Release();
        }
    }

    private string? LocateSidecarDir()
    {
        if (!string.IsNullOrWhiteSpace(_options.SidecarDir))
        {
            var configured = Path.IsPathRooted(_options.SidecarDir)
                ? _options.SidecarDir
                : Path.GetFullPath(Path.Combine(_paths.ContentRoot, _options.SidecarDir));
            if (File.Exists(Path.Combine(configured, "sidecar", "__main__.py"))) return configured;
            _logger.LogWarning("配置的 SidecarDir 无效: {Dir}", configured);
        }
        var d = _paths.ContentRoot;
        for (var i = 0; i < 6 && !string.IsNullOrEmpty(d); i++)
        {
            foreach (var candidate in new[] { Path.Combine(d, "sidecar"), Path.Combine(d, "src", "sidecar") })
            {
                if (File.Exists(Path.Combine(candidate, "sidecar", "__main__.py"))) return candidate;
            }
            d = Path.GetDirectoryName(d);
        }
        return null;
    }

    private string? LocatePython(string sidecarDir)
    {
        if (!string.IsNullOrWhiteSpace(_options.SidecarPython))
        {
            var configured = Path.IsPathRooted(_options.SidecarPython)
                ? _options.SidecarPython
                : Path.GetFullPath(Path.Combine(_paths.ContentRoot, _options.SidecarPython));
            if (File.Exists(configured)) return configured;
            _logger.LogWarning("配置的 SidecarPython 不存在: {Path}", configured);
        }
        var venvPy = Path.Combine(sidecarDir, ".venv", "Scripts", "python.exe");
        return File.Exists(venvPy) ? venvPy : null;
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private void KillProc(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                // venv 的 python.exe 是启动器，真正跑 uvicorn 的是它派生的子进程 → 整棵树一起回收
                proc.Kill(entireProcessTree: true);
                proc.WaitForExit(3000);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "停止边车进程失败");
        }
    }

    private void StopCore()
    {
        var proc = _process;
        _process = null;
        _baseUrl = null;
        if (proc is null) return;
        KillProc(proc);
        proc.Dispose();
    }

    /// <summary>后端退出时调用：只结束自己拉起的边车 PID。</summary>
    public void Shutdown()
    {
        try
        {
            _lock.Wait();
            try
            {
                StopCore();
            }
            finally
            {
                _lock.Release();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "边车关闭异常");
        }
    }

    public void Dispose()
    {
        Shutdown();
        _http.Dispose();
        _lock.Dispose();
    }
}