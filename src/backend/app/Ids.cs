using System.Security.Cryptography;

namespace CsVideoEditing;

public static class Ids
{
    /// <summary>前缀 + 8 位小写十六进制随机（00-执行须知 §5）。前缀：s/c/k/j/p。</summary>
    public static string New(string prefix) =>
        $"{prefix}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}";
}