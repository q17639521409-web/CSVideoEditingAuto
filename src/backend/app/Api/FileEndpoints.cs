using System.Diagnostics;
using System.Windows.Forms;

namespace CsVideoEditing.Api;

public static class FileEndpoints
{
    public static void MapFileEndpoints(this WebApplication app)
    {
        // 2.9 POST /api/files/pick
        app.MapPost("/api/files/pick", (PickRequest? req) =>
        {
            var kind = req?.Kind ?? "";
            if (kind is not ("video" or "audio")) throw ApiException.BadRequest("kind 必须为 video 或 audio");
            var path = PickOnStaThread(kind);
            if (path is null) return Results.Text("{\"path\":null}", "application/json; charset=utf-8");
            return Results.Json(new { path });
        });

        // 2.17(附加) POST /api/files/reveal —— 在资源管理器中定位 dataRoot 内文件
        app.MapPost("/api/files/reveal", (RevealRequest? req, AppPaths paths) =>
        {
            if (string.IsNullOrWhiteSpace(req?.Path)) throw ApiException.BadRequest("path 不能为空");
            var root = Path.GetFullPath(paths.DataRoot);
            var full = Path.GetFullPath(req.Path);
            var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            if (!full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
                throw ApiException.BadRequest("只允许定位数据目录内的文件");
            if (!File.Exists(full)) throw ApiException.FileNotFound(full);

            var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            psi.ArgumentList.Add("/select,");
            psi.ArgumentList.Add(full);
            Process.Start(psi);
            return Results.Json(new { ok = true });
        });
    }

    private static string? PickOnStaThread(string kind)
    {
        string? result = null;
        var thread = new Thread(() =>
        {
            using var dlg = new OpenFileDialog
            {
                Title = kind == "audio" ? "选择音乐文件" : "选择视频文件",
                Filter = kind == "audio" ? "音频文件|*.mp3;*.wav;*.m4a;*.flac" : "视频文件|*.mp4;*.mov;*.mkv",
                CheckFileExists = true,
                Multiselect = false
            };
            if (dlg.ShowDialog() == DialogResult.OK) result = dlg.FileName;
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join();
        return result;
    }

    public record PickRequest(string? Kind);
    public record RevealRequest(string? Path);
}