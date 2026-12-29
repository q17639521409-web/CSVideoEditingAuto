using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace CsVideoEditing.Media;

public record FfmpegResult(int ExitCode, string Stdout, string StderrTail);

/// <summary>FFmpeg/ffprobe 唯一执行入口：ArgumentList 传参、stdout/stderr 按行回调、按 PID 取消。</summary>
public class FfmpegRunner
{
    private readonly ILogger<FfmpegRunner> _logger;

    public FfmpegRunner(ILogger<FfmpegRunner> logger)
    {
        _logger = logger;
    }

    public static string FormatArgs(IEnumerable<string> args) =>
        string.Join(" ", args.Select(a => a.Contains(' ') || a.Contains('"') ? $"\"{a}\"" : a));

    public async Task<FfmpegResult> RunAsync(
        string exePath,
        IEnumerable<string> args,
        Action<string>? onStderrLine,
        CancellationToken ct,
        Action<string>? onStdoutLine = null)
    {
        var argList = args.ToList();
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var a in argList) psi.ArgumentList.Add(a);

        _logger.LogInformation("执行: {Exe} {Args}", Path.GetFileName(exePath), FormatArgs(argList));

        using var proc = new Process { StartInfo = psi };
        if (!proc.Start()) throw new InvalidOperationException($"无法启动进程: {exePath}");

        var stdoutTask = PumpAsync(proc.StandardOutput, onStdoutLine, null, _logger, CancellationToken.None);
        var stderrTask = PumpAsync(proc.StandardError, onStderrLine, new Queue<string>(64), _logger, CancellationToken.None);

        try
        {
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("取消子进程 PID={Pid}", proc.Id);
            try { proc.Kill(); } catch (Exception ex) { _logger.LogWarning(ex, "kill 失败"); }
            throw;
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderrTailLines = await stderrTask.ConfigureAwait(false);
        return new FfmpegResult(proc.ExitCode, stdout, stderrTailLines);
    }

    /// <summary>读取流并按 \r/\n 切分为行；返回全部输出拼接（stdout 用）或 tail（stderr 传 tailQueue）。</summary>
    private static async Task<string> PumpAsync(
        StreamReader reader,
        Action<string>? onLine,
        Queue<string>? tail,
        ILogger logger,
        CancellationToken ct)
    {
        var all = new StringBuilder();
        var sb = new StringBuilder();
        var buf = new char[1024];
        int n;
        while ((n = await reader.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(false)) > 0)
        {
            for (var i = 0; i < n; i++)
            {
                var ch = buf[i];
                if (ch == '\r' || ch == '\n')
                {
                    if (sb.Length == 0) continue;
                    var line = sb.ToString();
                    sb.Clear();
                    Emit(line);
                }
                else sb.Append(ch);
            }
        }
        if (sb.Length > 0) Emit(sb.ToString());
        return tail is null ? all.ToString() : string.Join("\n", tail);

        void Emit(string line)
        {
            if (tail is null) all.AppendLine(line);
            else
            {
                tail.Enqueue(line);
                while (tail.Count > 64) tail.Dequeue();
            }
            try { onLine?.Invoke(line); }
            catch (Exception ex) { logger.LogWarning(ex, "处理子进程输出行失败"); }
        }
    }

    /// <summary>把 stderr tail 队列内容拼成字符串（用于错误摘要）。</summary>
    public static string TailToString(IEnumerable<string> lines) => string.Join("\n", lines);
}

public static partial class FfmpegProgress
{
    [GeneratedRegex(@"time=(\d+):(\d+):(\d+(?:\.\d+)?)")]
    private static partial Regex TimeRegex();

    /// <summary>解析 stderr 行的 time=HH:MM:SS.ss 为秒；无法解析返回 null。</summary>
    public static double? ParseTimeSeconds(string line)
    {
        var m = TimeRegex().Match(line);
        if (!m.Success) return null;
        var h = double.Parse(m.Groups[1].Value);
        var min = double.Parse(m.Groups[2].Value);
        var s = double.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
        return h * 3600 + min * 60 + s;
    }
}