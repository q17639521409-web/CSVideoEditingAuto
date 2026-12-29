using CsVideoEditing;
using CsVideoEditing.Api;
using CsVideoEditing.Edl;
using CsVideoEditing.Projects;
using Microsoft.Extensions.Logging.Abstractions;

namespace CsVideoEditing.Tests;

public class ProjectStoreTests : IDisposable
{
    private readonly string _dataRoot;
    private readonly AppPaths _paths;
    private readonly ProjectStore _store;

    public ProjectStoreTests()
    {
        _dataRoot = TestUtils.NewTempDir("store");
        _paths = new AppPaths(_dataRoot, _dataRoot, null, null);
        _store = new ProjectStore(_paths, NullLogger<ProjectStore>.Instance);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, true); } catch { /* 清理失败不影响测试结论 */ }
    }

    [Fact]
    public void Create_writes_project_json_and_empty_edl_v1()
    {
        var meta = _store.Create("我的集锦", new OutputSettings(1920, 1080, 60));
        Assert.StartsWith("p-", meta.Id);
        Assert.Equal(8 + 2, meta.Id.Length);
        Assert.Equal(1, meta.CurrentVersion);

        var dir = _paths.ProjectDir(meta.Id);
        Assert.True(File.Exists(Path.Combine(dir, "project.json")));
        Assert.True(File.Exists(Path.Combine(dir, "edl", "v0001.json")));
        foreach (var sub in new[] { "media", "proxy", "output", "audio" })
            Assert.True(Directory.Exists(Path.Combine(dir, sub)));

        var edl = _store.ReadEdl(meta.Id);
        Assert.Empty(edl.Sources);
        Assert.Empty(edl.Clips);
        Assert.Equal(1, edl.Version);
        Assert.Equal("我的集锦", edl.Meta.Name);
        Assert.Equal(1920, edl.Output.Width);
    }

    [Fact]
    public void List_contains_created_project_with_clip_count()
    {
        var meta = _store.Create("工程A", new OutputSettings(1920, 1080, 60));
        var list = _store.List();
        Assert.Single(list);
        Assert.Equal(meta.Id, list[0].Id);
        Assert.Equal("工程A", list[0].Name);
        Assert.Equal(0, list[0].ClipCount);
    }

    [Fact]
    public void Create_rejects_empty_name()
    {
        var ex = Assert.Throws<ApiException>(() => _store.Create("  ", new OutputSettings(1920, 1080, 60)));
        Assert.Equal("BAD_REQUEST", ex.Code);
        Assert.Equal(400, ex.HttpStatus);
    }

    [Fact]
    public void GetMeta_missing_returns_null_and_require_throws_404()
    {
        Assert.Null(_store.GetMeta("p-notexist"));
        var ex = Assert.Throws<ApiException>(() => _store.RequireMeta("p-notexist"));
        Assert.Equal("PROJECT_NOT_FOUND", ex.Code);
        Assert.Equal(404, ex.HttpStatus);
    }

    [Fact]
    public void Delete_moves_dir_into_trash_and_hides_from_list()
    {
        var meta = _store.Create("待删", new OutputSettings(1280, 720, 60));
        Assert.True(_store.Delete(meta.Id));
        Assert.False(Directory.Exists(_paths.ProjectDir(meta.Id)));
        Assert.Empty(_store.List());
        Assert.NotEmpty(Directory.GetDirectories(_paths.TrashRoot));
        Assert.StartsWith(meta.Id, Path.GetFileName(Directory.GetDirectories(_paths.TrashRoot)[0]));

        Assert.False(_store.Delete(meta.Id));
    }
}