using System.Security.Cryptography;
using System.Text;

namespace Hotfix;

/// <summary>
/// 账号口令哈希：每个账号独立的 16 字节随机盐，PBKDF2-HMAC-SHA512。
/// 存储格式 <c>pbkdf2-sha512$迭代次数$盐(Base64)$哈希(Base64)</c>，校验按存储里的参数重算并定长比较。
/// 不依赖 Fantasy，邀请工具 GameServer/Tools/InviteAccess 链接同一份源码。
/// </summary>
public static class PasswordHash
{
    private const string Scheme = "pbkdf2-sha512";
    private const int Iterations = 210_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 64;

    public static string Create(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Derive(password, salt, Iterations, HashBytes);
        return $"{Scheme}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    /// <summary>格式不符（含旧的无盐哈希）一律不通过。</summary>
    public static bool Verify(string password, string? stored)
    {
        var parts = stored?.Split('$');
        if (parts is not [Scheme, var iterationText, var saltText, var hashText] ||
            !int.TryParse(iterationText, out var iterations) || iterations <= 0)
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(saltText);
            var expected = Convert.FromBase64String(hashText);
            return expected.Length > 0 &&
                   CryptographicOperations.FixedTimeEquals(Derive(password, salt, iterations, expected.Length), expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Derive(string password, byte[] salt, int iterations, int length)
        => Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA512, length);
}
