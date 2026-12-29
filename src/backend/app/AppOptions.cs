namespace CsVideoEditing;

/// <summary>appsettings.json 映射对象（00-执行须知 §4）。</summary>
public class AppOptions
{
    public int Port { get; set; } = 19310;
    public string DataRoot { get; set; } = "../../../data";
    public string FfmpegPath { get; set; } = "";
    public string FfprobePath { get; set; } = "";

    /// <summary>Python 边车目录（空则自动查找 src/sidecar）。</summary>
    public string SidecarDir { get; set; } = "";

    /// <summary>边车 Python 解释器（空则用 {SidecarDir}/.venv/Scripts/python.exe）。</summary>
    public string SidecarPython { get; set; } = "";
}