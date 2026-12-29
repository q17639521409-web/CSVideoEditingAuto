using CsVideoEditing;
using CsVideoEditing.Api;
using CsVideoEditing.Edl;
using CsVideoEditing.Projects;
using Microsoft.Extensions.Logging.Abstractions;

namespace CsVideoEditing.Tests;

public class EdlVersionTests : IDisposable
{
    private readonly string _dataRoot;
    private readonly AppPaths _paths;
    private readonly ProjectStore _store;
    private readonly string _projectId;

    public EdlVersionTests()
    {
        _dataRoot = TestUtils.NewTempDir("edlver");
        _paths = new AppPaths(_dataRoot, _dataRoot, null, null);
        _store = new ProjectStore(_paths, NullLogger<ProjectStore>.Instance);
        _projectId = _store.Create("版本测试", new OutputSettings(1920, 1080, 60)).Id;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dataRoot, true); } catch { /* 清理失败不影响测试结论 */ }
    }

    private EdlDoc Fixture() => EdlJson.Deserialize<EdlDoc>(TestUtils.ReadFixture("edl-valid-1.json"));

    [Fact]
    public void Save_increments_version_and_ignores_incoming_version()
    {
        var edl = Fixture();
        var meta = _store.SaveEdl(_projectId, edl with { Version = 999 }, checkMusicFile: false);
        Assert.Equal(2, meta.CurrentVersion);

        var stored = _store.ReadEdl(_projectId);
        Assert.Equal(2, stored.Version);
        Assert.True(File.Exists(Path.Combine(_paths.ProjectDir(_projectId), "edl", "v0002.json")));
    }

    [Fact]
    public void Invalid_edl_throws_422_with_details()
    {
        var edl = Fixture();
        edl = edl with { Output = new OutputSettings(1920, 1080, 25) };
        var ex = Assert.Throws<ApiException>(() => _store.SaveEdl(_projectId, edl, checkMusicFile: false));
        Assert.Equal("EDL_VALIDATION", ex.Code);
        Assert.Equal(422, ex.HttpStatus);
        Assert.NotEmpty(ex.Details);
        Assert.Contains(ex.Details, d => d.Rule == "V11");
        // 版本未推进
        Assert.Equal(1, _store.RequireMeta(_projectId).CurrentVersion);
    }

    [Fact]
    public void Keeps_only_latest_50_versions()
    {
        var edl = Fixture();
        for (var i = 0; i < 60; i++) _store.SaveEdl(_projectId, edl, checkMusicFile: false);

        var versions = _store.ListVersions(_projectId);
        Assert.Equal(50, versions.Count);
        var files = Directory.GetFiles(Path.Combine(_paths.ProjectDir(_projectId), "edl"), "v*.json");
        Assert.Equal(50, files.Length);
        // 最新版 61 保留，v0001 与 v0002 被裁掉
        Assert.Equal(61, versions[0].Version);
        Assert.DoesNotContain(versions, v => v.Version <= 11);
    }

    [Fact]
    public void Restore_creates_new_version_with_old_content()
    {
        var edl = Fixture();
        _store.SaveEdl(_projectId, edl, checkMusicFile: false); // v2 = 有内容
        var empty = _store.ReadEdl(_projectId, 1);
        Assert.Empty(empty.Clips);

        var meta = _store.RestoreVersion(_projectId, 1);
        Assert.Equal(3, meta.CurrentVersion);
        var restored = _store.ReadEdl(_projectId);
        Assert.Equal(3, restored.Version);
        Assert.Empty(restored.Clips);
        // 历史不被覆盖
        Assert.Equal(2, _store.ReadEdl(_projectId, 2).Clips.Count);
        Assert.Equal(3, _store.ListVersions(_projectId).Count);
    }

    [Fact]
    public void Restore_missing_version_is_bad_request()
    {
        var ex = Assert.Throws<ApiException>(() => _store.RestoreVersion(_projectId, 99));
        Assert.Equal("BAD_REQUEST", ex.Code);
    }
}