using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Secrets;

namespace TY.Modules.Assistant.Models;

public sealed record ModelFetchResult(bool Succeeded, int Added, int Retired, int Total)
{
    public static ModelFetchResult Failed { get; } = new(false, 0, 0, 0);

    public ProbeResult? Failure { get; init; }
}

public sealed class ModelDiscovery
{
    private readonly ModelsOptionsStore _options;

    private readonly ModelResolver _resolver;

    private readonly IHttpAccess _http;

    private readonly ISecretProtector _protector;

    private readonly TimeProvider _clock;

    private readonly ILogger<ModelDiscovery> _logger;

    public ModelDiscovery(
        ModelsOptionsStore options,
        ModelResolver resolver,
        IHttpAccess http,
        ISecretProtector protector,
        TimeProvider clock,
        ILogger<ModelDiscovery> logger)
    {
        _options = options;
        _resolver = resolver;
        _http = http;
        _protector = protector;
        _clock = clock;
        _logger = logger;
    }

    public async Task<ModelFetchResult> FetchAsync(string providerKey, CancellationToken token)
    {
        ModelsOptions current = _options.Current;

        ProviderRow? provider = current.Providers.FirstOrDefault(row => row.Key == providerKey);

        if (provider is null)
        {
            return ModelFetchResult.Failed;
        }

        (IReadOnlyList<DiscoveredModel>? discovered, ProbeResult? failure) = await TryListAsync(provider, token);

        if (discovered is null)
        {
            return ModelFetchResult.Failed with { Failure = failure };
        }

        ModelsOptions next = new()
        {
            Providers = [.. current.Providers],
            Models = [.. current.Models],
            Assignments = [.. current.Assignments]
        };

        HashSet<string> served = new(discovered.Select(model => model.Id), StringComparer.Ordinal);

        Dictionary<string, ModelRow> owned = new(StringComparer.Ordinal);

        for (int index = 0; index < next.Models.Count; index++)
        {
            if (next.Models[index].ProviderKey == providerKey)
            {
                owned.TryAdd(next.Models[index].Id, next.Models[index]);
            }
        }

        int added = 0;

        foreach (DiscoveredModel model in discovered)
        {
            if (owned.TryGetValue(model.Id, out ModelRow? existing))
            {
                existing.IsRetired = false;

                if (model.ProtocolKey.Length > 0)
                {
                    existing.ProtocolKey = model.ProtocolKey;
                }

                continue;
            }

            ModelRow row = new()
            {
                ProviderKey = providerKey,
                Id = model.Id,
                Kind = ModelKinds.Guess(model.Id),
                ProtocolKey = model.ProtocolKey
            };

            ModelRow described = _resolver.Describe(row);

            next.Models.Add(described);
            owned[model.Id] = described;
            added++;
        }

        int retired = 0;

        foreach (ModelRow row in owned.Values)
        {
            if (served.Contains(row.Id) || row.IsUserAdded)
            {
                continue;
            }

            row.IsRetired = true;
            retired++;
        }

        ProviderRow? stored = next.Providers.FirstOrDefault(row => row.Key == providerKey);

        if (stored is not null)
        {
            stored.FetchedAt = _clock.GetLocalNow().ToString("yyyy-MM-dd HH:mm");
        }

        await _options.SaveAsync(next);

        return new ModelFetchResult(true, added, retired, owned.Count);
    }

    private async Task<(IReadOnlyList<DiscoveredModel>? Models, ProbeResult? Failure)> TryListAsync(
        ProviderRow provider,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        bool auto = provider.ProtocolKey.Length == 0 || provider.ProtocolKey == ModelProtocols.Auto;

        ModelProtocol? protocol = auto ? ModelProtocols.AutoChoice : ModelProtocols.Find(provider.ProtocolKey);

        if (protocol is null)
        {
            return (null, null);
        }

        string configured = provider.BaseUrl.Length > 0
            ? provider.BaseUrl
            : ModelProviders.Find(provider.Key)?.BaseUrl ?? string.Empty;

        if (string.IsNullOrWhiteSpace(configured))
        {
            _logger.LogWarning("端点没有地址，拉不了清单：{Provider}", provider.Key);

            return (null, null);
        }

        string baseUrl = auto ? ModelProtocols.BaseFor(ModelProtocols.OpenAI, configured) : configured;

        if (!ModelProtocols.IsHttpAddress(baseUrl)
            || !ModelProtocols.IsHttpAddress(protocol.ListUrl(baseUrl)))
        {
            _logger.LogWarning("端点地址无效，必须是 HTTP 或 HTTPS 绝对地址：{Provider}", provider.Key);

            return (null, new ProbeResult(ProbeOutcome.InvalidAddress, 0, 0));
        }

        IReadOnlyList<ProtocolHeader> headers = provider.Headers ?? [];

        if (!EndpointHeaders.IsValid(protocol.Headers) || !EndpointHeaders.IsValid(headers))
        {
            _logger.LogWarning("端点请求项格式无效：{Provider}", provider.Key);

            return (null, new ProbeResult(ProbeOutcome.InvalidRequest, 0, 0));
        }

        if (!_protector.TryUnprotect(provider.KeyCipher, out string key))
        {
            return (null, null);
        }

        if (!EndpointHeaders.IsValidValue(key))
        {
            _logger.LogWarning("端点密钥格式无效：{Provider}", provider.Key);

            return (null, new ProbeResult(ProbeOutcome.InvalidRequest, 0, 0));
        }

        using HttpClient client = _http.Create();

        try
        {
            using HttpRequestMessage request = protocol.ListRequest(baseUrl, key, headers);
            using HttpResponseMessage response = await client.SendAsync(request, token);

            int status = (int)response.StatusCode;

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("拉取模型清单被拒：{Provider} {Status}", provider.Key, status);

                return (null, null);
            }

            string body = await response.Content.ReadAsStringAsync(token);

            CatalogRead read = ModelProbe.ReadCatalog(
                _logger,
                ModelProbe.Scope(provider.Key, request),
                status,
                body,
                key);

            if (!read.Verdict.Succeeded)
            {
                return (null, read.Verdict);
            }

            return (read.Models, null);
        }
        catch (Exception failure) when (failure is UriFormatException)
        {
            if (token.IsCancellationRequested)
            {
                throw new OperationCanceledException(token);
            }

            _logger.LogWarning("端点地址无效，必须是 HTTP 或 HTTPS 绝对地址：{Provider}", provider.Key);

            return (null, new ProbeResult(ProbeOutcome.InvalidAddress, 0, 0));
        }
        catch (Exception failure) when (failure is FormatException or ArgumentException or InvalidOperationException)
        {
            if (token.IsCancellationRequested)
            {
                throw new OperationCanceledException(token);
            }

            _logger.LogWarning("端点请求项格式无效：{Provider}", provider.Key);

            return (null, new ProbeResult(ProbeOutcome.InvalidRequest, 0, 0));
        }
        catch (Exception failure) when (failure is IOException or HttpRequestException or TaskCanceledException)
        {
            if (token.IsCancellationRequested)
            {
                throw new OperationCanceledException(token);
            }

            _logger.LogWarning("拉取模型清单失败：{Provider} {FailureType}", provider.Key, failure.GetType().Name);

            return (null, null);
        }
    }
}
