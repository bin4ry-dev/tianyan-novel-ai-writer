using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Secrets;

namespace TY.Framework.Platform.Network;

public sealed class NetworkService
{
    private readonly NetworkOptionsStore _store;

    private readonly NetworkClient _client;

    private readonly ISecretProtector _protector;

    private readonly ILogger<NetworkService> _logger;

    public NetworkService(
        NetworkOptionsStore store,
        NetworkClient client,
        ISecretProtector protector,
        ILogger<NetworkService> logger)
    {
        _store = store;
        _client = client;
        _protector = protector;
        _logger = logger;
    }

    public NetworkOptions Stored => _store.Current;

    public string EffectiveProxy => NetworkProxies.Describe(_store.Current);

    public static bool KeepsPassword(NetworkOptions options)
    {
        return ProxyModes.NeedsAuthentication(options.ProxyMode)
            && options.ProxyAuthentication == ProxyAuthentication.UserName;
    }

    public bool TryReadPassword(out string password)
    {
        return _protector.TryUnprotect(_store.Current.ProxyPasswordCipher, out password);
    }

    public async Task<bool> SaveAsync(NetworkOptions options, string password)
    {
        bool encrypted = true;

        if (KeepsPassword(options))
        {
            encrypted = _protector.TryProtect(password, out string cipher);

            options.ProxyPasswordCipher = encrypted ? cipher : _store.Current.ProxyPasswordCipher;
        }
        else
        {
            options.ProxyPasswordCipher = string.Empty;
        }

        await _store.SaveAsync(options);

        _client.Invalidate();

        if (!encrypted)
        {
            _logger.LogWarning("代理密码没有保存，上一次保存的密码仍然有效");
        }

        return encrypted;
    }

    public Task ResetAsync()
    {
        return SaveAsync(new NetworkOptions(), string.Empty);
    }
}
