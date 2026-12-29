namespace CsVideoEditing;

/// <summary>运行期路径解析：数据根、项目目录、ffmpeg 探测位置。</summary>
public class AppPaths
{
    public string ContentRoot { get; }
    public string DataRoot { get; }
    public string ProjectsRoot => Path.Combine(DataRoot, "projects");
    public string TrashRoot => Path.Combine(DataRoot, ".trash");
    public string? ConfiguredFfmpeg { get; }
    public string? ConfiguredFfprobe { get; }

    public AppPaths(string contentRoot, string dataRoot, string? ffmpeg, string? ffprobe)
    {
        ContentRoot = contentRoot;
        DataRoot = dataRoot;
        ConfiguredFfmpeg = string.IsNullOrWhiteSpace(ffmpeg) ? null : ffmpeg;
        ConfiguredFfprobe = string.IsNullOrWhiteSpace(ffprobe) ? null : ffprobe;
    }

    public static AppPaths Resolve(string contentRoot, AppOptions options)
    {
        var dataRoot = options.DataRoot;
        if (!Path.IsPathRooted(dataRoot))
            dataRoot = Path.GetFullPath(Path.Combine(contentRoot, dataRoot));
        Directory.CreateDirectory(dataRoot);
        Directory.CreateDirectory(Path.Combine(dataRoot, "projects"));
        Directory.CreateDirectory(Path.Combine(dataRoot, ".trash"));
        return new AppPaths(contentRoot, dataRoot, options.FfmpegPath, options.FfprobePath);
    }

    /// <summary>项目目录：{DataRoot}/projects/{projectId}</summary>
    public string ProjectDir(string projectId) => Path.Combine(ProjectsRoot, projectId);
}