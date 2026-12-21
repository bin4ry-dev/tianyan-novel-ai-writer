using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Models;

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(RerankBody))]
[JsonSerializable(typeof(RerankPayload))]
internal sealed partial class RerankJson : JsonSerializerContext
{
}

internal sealed record RerankBody
{
    [JsonPropertyName("model")]
    public string Model { get; init; } = string.Empty;

    [JsonPropertyName("query")]
    public string Query { get; init; } = string.Empty;

    [JsonPropertyName("documents")]
    public IReadOnlyList<string> Documents { get; init; } = [];

    [JsonPropertyName("top_n")]
    public int? TopCount { get; init; }
}

internal sealed record RerankEntry
{
    [JsonPropertyName("index")]
    public int Index { get; init; } = -1;

    [JsonPropertyName("relevance_score")]
    public double? Score { get; init; }
}

internal sealed record RerankPayload
{
    [JsonPropertyName("results")]
    public IReadOnlyList<RerankEntry>? Results { get; init; }
}

internal sealed class OpenAIRerankClient : IRerankClient
{
    private readonly ModelEndpoint _endpoint;

    private readonly HttpClient _client;

    private readonly ILogger _logger;

    public OpenAIRerankClient(ModelEndpoint endpoint, HttpClient client, ILogger logger)
    {
        _endpoint = endpoint;
        _client = client;
        _logger = logger;
    }

    public async Task<IReadOnlyList<RerankMatch>> RankAsync(
        RerankRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Documents.Count == 0)
        {
            return [];
        }

        ModelProtocol? protocol = ModelProtocols.Find(_endpoint.ProtocolKey);

        if (protocol is null || !protocol.SupportsRerank)
        {
            _logger.LogWarning("协议不出重排序：{Protocol}", _endpoint.ProtocolKey);

            return [];
        }

        string body = JsonSerializer.Serialize(
            new RerankBody
            {
                Model = _endpoint.ModelId,
                Query = request.Query,
                Documents = [.. request.Documents],
                TopCount = request.TopCount
            },
            RerankJson.Default.RerankBody);

        using HttpRequestMessage message = protocol.RerankRequest(
            _endpoint.BaseUrl,
            _endpoint.ApiKey,
            _endpoint.Headers,
            body);

        using HttpResponseMessage response = await _client.SendAsync(message, cancellationToken);

        response.EnsureSuccessStatusCode();

        RerankPayload? payload = await response.Content.ReadFromJsonAsync(
            RerankJson.Default.RerankPayload,
            cancellationToken);

        return Read(payload, request.Documents.Count);
    }

    private IReadOnlyList<RerankMatch> Read(RerankPayload? payload, int count)
    {
        if (payload?.Results is null)
        {
            _logger.LogWarning("重排序的回话里没有 results 数组：{Provider}", _endpoint.ProviderKey);

            return [];
        }

        List<RerankMatch> matches = [];
        HashSet<int> seen = [];
        int dropped = 0;

        foreach (RerankEntry entry in payload.Results)
        {
            if (entry.Score is null || entry.Index < 0 || entry.Index >= count || !seen.Add(entry.Index))
            {
                dropped++;

                continue;
            }

            matches.Add(new RerankMatch(entry.Index, entry.Score.Value));
        }

        if (dropped > 0)
        {
            _logger.LogWarning("重排序回话里有 {Count} 条越界或重复的名次，已跳过", dropped);
        }

        return [.. matches.OrderByDescending(match => match.Score)];
    }
}
