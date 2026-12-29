namespace CsVideoEditing.Media;

/// <summary>FFmpeg 参数模板（04-FFmpeg模板 §1 §2 §3.5 的唯一出处）。</summary>
public static class FfmpegArgs
{
    /// <summary>探测顺序即降级顺序（04 §3.5）。</summary>
    public static readonly string[] EncoderOrder = ["h264_nvenc", "h264_qsv", "h264_amf", "libx264"];

    public static string[] EncoderArgs(string encoder) => encoder switch
    {
        "h264_nvenc" => ["-c:v", "h264_nvenc", "-preset", "p5", "-rc", "vbr", "-cq", "19", "-b:v", "0"],
        "h264_qsv" => ["-c:v", "h264_qsv", "-preset", "medium", "-global_quality", "19"],
        "h264_amf" => ["-c:v", "h264_amf", "-quality", "balanced", "-qp_i", "18", "-qp_p", "20"],
        "libx264" => ["-c:v", "libx264", "-preset", "medium", "-crf", "18"],
        _ => throw new ArgumentOutOfRangeException(nameof(encoder), encoder, "未知编码器")
    };

    /// <summary>ffprobe（04 §1）。</summary>
    public static List<string> Probe(string path) =>
        ["-v", "quiet", "-print_format", "json", "-show_format", "-show_streams", path];

    /// <summary>列出编码器：ffmpeg -hide_banner -encoders。</summary>
    public static List<string> ListEncoders() => ["-hide_banner", "-encoders"];

    /// <summary>试编 1 帧（04 §3.5）。</summary>
    public static List<string> TrialEncoder(string encoder) =>
    [
        "-v", "error", "-f", "lavfi", "-i", "color=black:size=320x240:rate=60:duration=0.1",
        .. EncoderArgs(encoder), "-f", "null", "-"
    ];

    /// <summary>代理生成（04 §2）：-g 1 全 I 帧禁止改动。</summary>
    public static List<string> Proxy(string src, int outputFps, string outPath) =>
    [
        "-y", "-i", src, "-an",
        "-vf", $"scale=1280:-2,fps={outputFps}",
        "-c:v", "libx264", "-g", "1", "-crf", "20", "-preset", "veryfast",
        outPath
    ];
}