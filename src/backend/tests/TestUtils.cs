using System.Text.Json.Nodes;

namespace CsVideoEditing.Tests;

internal static class TestUtils
{
    public static string FixturePath(string name)
    {
        var dir = AppContext.BaseDirectory;
        for (var i = 0; i < 6; i++)
        {
            var candidate = Path.Combine(dir, "fixtures", name);
            if (File.Exists(candidate)) return candidate;
            dir = Path.GetDirectoryName(dir)!;
        }
        throw new FileNotFoundException($"找不到夹具 {name}");
    }

    public static string ReadFixture(string name) => File.ReadAllText(FixturePath(name));

    /// <summary>递归去掉值为 null 的属性，用于"语义等价"比较。</summary>
    public static JsonNode? StripNulls(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonObject obj:
                var result = new JsonObject();
                foreach (var kv in obj)
                {
                    if (kv.Value is null) continue;
                    result[kv.Key] = StripNulls(kv.Value);
                }
                return result;
            case JsonArray arr:
                var a = new JsonArray();
                foreach (var item in arr) a.Add(StripNulls(item));
                return a;
            default:
                return node.DeepClone();
        }
    }

    public static void AssertJsonSemanticallyEqual(string expected, string actual)
    {
        var e = StripNulls(JsonNode.Parse(expected));
        var a = StripNulls(JsonNode.Parse(actual));
        Assert.True(JsonNode.DeepEquals(e, a), $"JSON 语义不相等\nexpected={e?.ToJsonString()}\nactual={a?.ToJsonString()}");
    }

    /// <summary>仓库根（含 src/sidecar/sidecar/__main__.py 的目录）。</summary>
    public static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
        {
            if (File.Exists(Path.Combine(dir, "src", "sidecar", "sidecar", "__main__.py"))) return dir;
            dir = Path.GetDirectoryName(dir);
        }
        throw new DirectoryNotFoundException("找不到仓库根（src/sidecar/sidecar/__main__.py）");
    }

    /// <summary>创建临时目录，并在测试结束时（可选）清理。</summary>
    public static string NewTempDir(string prefix)
    {
        var dir = Path.Combine(Path.GetTempPath(), "csve-tests", $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }
}