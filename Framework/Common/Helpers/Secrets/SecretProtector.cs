using System;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;

namespace TY.Framework.Common.Helpers.Secrets;

public interface ISecretProtector
{
    bool TryProtect(string plain, out string cipher);

    bool TryUnprotect(string cipher, out string plain);
}

public sealed class SecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("TY.Framework.Common.Helpers.Secrets");

    private readonly ILogger<SecretProtector> _logger;

    public SecretProtector(ILogger<SecretProtector> logger)
    {
        _logger = logger;
    }

    public bool TryProtect(string plain, out string cipher)
    {
        cipher = string.Empty;

        if (plain.Length == 0)
        {
            return true;
        }

        try
        {
            byte[] bytes = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(plain),
                Entropy,
                DataProtectionScope.CurrentUser);

            cipher = Convert.ToBase64String(bytes);

            return true;
        }
        catch (Exception failure) when (failure is CryptographicException or PlatformNotSupportedException)
        {
            _logger.LogWarning(failure, "加密保存失败，这一项不会落盘");

            return false;
        }
    }

    public bool TryUnprotect(string cipher, out string plain)
    {
        plain = string.Empty;

        if (cipher.Length == 0)
        {
            return true;
        }

        try
        {
            byte[] bytes = ProtectedData.Unprotect(
                Convert.FromBase64String(cipher),
                Entropy,
                DataProtectionScope.CurrentUser);

            plain = Encoding.UTF8.GetString(bytes);

            return true;
        }
        catch (Exception failure)
            when (failure is CryptographicException or FormatException or PlatformNotSupportedException)
        {
            _logger.LogWarning(failure, "解密失败，可能是换了机器或换了 Windows 账户");

            return false;
        }
    }
}
