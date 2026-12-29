using System.Text.Json;
using CsVideoEditing.Api;
using CsVideoEditing.Edl;

namespace CsVideoEditing.Projects;

public record ProjectMeta(string Id, string Name, string CreatedAt, string UpdatedAt, int CurrentVersion);

public record ProjectSummary(string Id, string Name, string UpdatedAt, int ClipCount);

public record VersionInfo(int Version, string SavedAt);

/// <summary>项目文件存储（00-执行须知 §4）：data/projects/{id}/project.json + edl/vNNNN.json。</summary>
public class ProjectStore
{
    public const int MaxVersionsKept = 50;

    private readonly AppPaths _paths;
    private readonly ILogger<ProjectStore> _logger;
    private readonly object _lock = new();

    public ProjectStore(AppPaths paths, ILogger<ProjectStore> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    private string Dir(string id) => _paths.ProjectDir(id);
    private static string MetaPath(string dir) => Path.Combine(dir, "project.json");
    private static string EdlDir(string dir) => Path.Combine(dir, "edl");
    private static string EdlPath(string dir, int version) => Path.Combine(EdlDir(dir), $"v{version:D4}.json");

    public string ProjectDir(string id) => Dir(id);

    public ProjectMeta Create(string name, OutputSettings output)
    {
        if (string.IsNullOrWhiteSpace(name)) throw ApiException.BadRequest("项目名不能为空");
        if (output is null) throw ApiException.BadRequest("output 不能为空");

        lock (_lock)
        {
            var id = Ids.New("p");
            var dir = Dir(id);
            Directory.CreateDirectory(dir);
            Directory.CreateDirectory(EdlDir(dir));
            foreach (var sub in new[] { "media", "proxy", "output", "audio" })
                Directory.CreateDirectory(Path.Combine(dir, sub));

            var now = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz");
            var meta = new ProjectMeta(id, name.Trim(), now, now, 1);
            var edl = new EdlDoc(1, output, new EdlMeta(meta.Name, now, now));
            WriteEdl(dir, 1, edl);
            WriteMeta(dir, meta);
            _logger.LogInformation("创建项目 {Id} {Name}", id, meta.Name);
            return meta;
        }
    }

    public ProjectMeta? GetMeta(string id)
    {
        lock (_lock)
        {
            var dir = Dir(id);
            var path = MetaPath(dir);
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<ProjectMeta>(File.ReadAllText(path), EdlJson.Options);
        }
    }

    public ProjectMeta RequireMeta(string id) => GetMeta(id) ?? throw ApiException.ProjectNotFound(id);

    public List<ProjectSummary> List()
    {
        lock (_lock)
        {
            return ListUnlocked();
        }
    }

    private List<ProjectSummary> ListUnlocked()
    {
        if (!Directory.Exists(_paths.ProjectsRoot)) return [];
        var result = new List<ProjectSummary>();
        foreach (var dir in Directory.GetDirectories(_paths.ProjectsRoot))
        {
            var path = MetaPath(dir);
            if (!File.Exists(path)) continue;
            try
            {
                var meta = JsonSerializer.Deserialize<ProjectMeta>(File.ReadAllText(path), EdlJson.Options);
                if (meta is null) continue;
                var clipCount = 0;
                var edlPath = EdlPath(dir, meta.CurrentVersion);
                if (File.Exists(edlPath))
                {
                    var edl = EdlJson.Deserialize<EdlDoc>(File.ReadAllText(edlPath));
                    clipCount = edl.Clips?.Count ?? 0;
                }
                result.Add(new ProjectSummary(meta.Id, meta.Name, meta.UpdatedAt, clipCount));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "跳过损坏的项目目录 {Dir}", dir);
            }
        }
        return result.OrderByDescending(s => s.UpdatedAt, StringComparer.Ordinal).ToList();
    }

    public EdlDoc ReadEdl(string id, int? version = null)
    {
        lock (_lock)
        {
            var meta = RequireMeta(id);
            var v = version ?? meta.CurrentVersion;
            var path = EdlPath(Dir(id), v);
            if (!File.Exists(path)) throw ApiException.BadRequest($"EDL 版本不存在: v{v}");
            return EdlJson.Deserialize<EdlDoc>(File.ReadAllText(path));
        }
    }

    /// <summary>校验并保存新版本（version 自增，保留最近 50 个版本）。</summary>
    public ProjectMeta SaveEdl(string id, EdlDoc edl, bool checkMusicFile = true)
    {
        lock (_lock)
        {
            var meta = RequireMeta(id);
            var dir = Dir(id);
            var newVersion = meta.CurrentVersion + 1;

            var toSave = EdlJson.Clone(edl);
            toSave = toSave with { Version = newVersion };

            var errors = EdlValidator.Validate(toSave, dir, checkMusicFile);
            if (errors.Count > 0) throw ApiException.Validation(errors);

            var now = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz");
            toSave = toSave with { Meta = toSave.Meta with { UpdatedAt = now } };
            WriteEdl(dir, newVersion, toSave);

            var newMeta = meta with { CurrentVersion = newVersion, UpdatedAt = now };
            WriteMeta(dir, newMeta);

            PruneVersions(dir, newVersion);
            _logger.LogInformation("保存 EDL {Id} v{Version}", id, newVersion);
            return newMeta;
        }
    }

    public List<VersionInfo> ListVersions(string id)
    {
        lock (_lock)
        {
            RequireMeta(id);
            var dir = EdlDir(Dir(id));
            var list = new List<VersionInfo>();
            if (!Directory.Exists(dir)) return list;
            foreach (var f in Directory.GetFiles(dir, "v*.json"))
            {
                var name = Path.GetFileNameWithoutExtension(f); // v0004
                if (name.Length < 2 || !int.TryParse(name[1..], out var v)) continue;
                list.Add(new VersionInfo(v, File.GetLastWriteTime(f).ToString("yyyy-MM-ddTHH:mm:ss.fffzzz")));
            }
            return list.OrderByDescending(x => x.Version).ToList();
        }
    }

    public ProjectMeta RestoreVersion(string id, int version)
    {
        var old = ReadEdl(id, version);
        return SaveEdl(id, old);
    }

    public bool Delete(string id)
    {
        lock (_lock)
        {
            var dir = Dir(id);
            if (!Directory.Exists(dir)) return false;
            Directory.CreateDirectory(_paths.TrashRoot);
            var stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff");
            var target = Path.Combine(_paths.TrashRoot, $"{id}-{stamp}");
            Directory.Move(dir, target);
            _logger.LogInformation("项目 {Id} 移入回收站 {Target}", id, target);
            return true;
        }
    }

    private static void WriteMeta(string dir, ProjectMeta meta) =>
        File.WriteAllText(MetaPath(dir), JsonSerializer.Serialize(meta, EdlJson.Options));

    private static void WriteEdl(string dir, int version, EdlDoc edl) =>
        File.WriteAllText(EdlPath(dir, version), EdlJson.Serialize(edl));

    private void PruneVersions(string dir, int currentVersion)
    {
        var edlDir = EdlDir(dir);
        var files = Directory.GetFiles(edlDir, "v*.json")
            .Select(f => (Path: f, Version: int.TryParse(Path.GetFileNameWithoutExtension(f)[1..], out var v) ? v : -1))
            .Where(x => x.Version >= 0)
            .OrderByDescending(x => x.Version)
            .ToList();
        if (files.Count <= MaxVersionsKept) return;
        foreach (var f in files.Skip(MaxVersionsKept))
        {
            if (f.Version == currentVersion) continue;
            try
            {
                File.Delete(f.Path);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "清理旧 EDL 版本失败 {File}", f.Path);
            }
        }
    }
}