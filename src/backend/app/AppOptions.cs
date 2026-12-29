namespace CsVideoEditing;

/// <summary>appsettings.json 映射对象（00-执行须知 §4）。</summary>
public class AppOptions
{
    public int Port { get; set; } = 19310;
    public string DataRoot { get; set; } = "../../../data";
    public string FfmpegPath { get; set; } = "";
    public string FfprobePath { get; set; } = "";
}