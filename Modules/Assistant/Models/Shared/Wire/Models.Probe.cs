using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Assistant.Models;

public enum ProbeOutcome
{
    Reachable,
    Mismatch,
    Unauthorized,
    NotFound,
    Throttled,
    Refused,
    Blocked,
    Unreachable,
    Empty,
    WebPage,
    InvalidAddress,
    InvalidRequest
}

public sealed record ProbeResult(ProbeOutcome Outcome, int StatusCode, int Count)
{
    public string Detail { get; init; } = string.Empty;

    public bool Succeeded => Outcome == ProbeOutcome.Reachable;
}

public sealed record ProbeTarget(string BaseUrl, string ProtocolKey, string ApiKey)
{
    public string ChatPath { get; init; } = string.Empty;

    public IReadOnlyList<ProtocolHeader> Headers { get; init; } = [];
}

internal sealed record CatalogRead(ProbeResult Verdict, IReadOnlyList<DiscoveredModel> Models);

public sealed class ModelProbe
{
    private readonly IHttpAccess _http;

    private readonly ILogger<ModelProbe> _logger;

    public ModelProbe(IHttpAccess http, ILogger<ModelProbe> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<ProbeResult> ProbeAsync(ProbeTarget target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        string protocolKey = target.ProtocolKey ?? string.Empty;
        string apiKey = target.ApiKey ?? string.Empty;
        bool auto = protocolKey.Length == 0 || protocolKey == ModelProtocols.Auto;

        target = target with
        {
            ApiKey = apiKey,
            Headers = target.Headers ?? []
        };

        ModelProtocol? protocol = auto ? ModelProtocols.AutoChoice : ModelProtocols.Find(protocolKey);

        if (protocol is null || string.IsNullOrWhiteSpace(target.BaseUrl))
        {
            return new ProbeResult(ProbeOutcome.NotFound, 0, 0);
        }

        string baseUrl = auto ? ModelProtocols.BaseFor(ModelProtocols.OpenAI, target.BaseUrl) : target.BaseUrl;

        if (!ModelProtocols.IsHttpAddress(baseUrl)
            || !ModelProtocols.IsHttpAddress(protocol.ListUrl(baseUrl)))
        {
            return InvalidAddress(protocolKey, token);
        }

        if (!ValidRequest(target, protocol))
        {
            return InvalidRequest(protocolKey, token);
        }

        using HttpClient client = _http.Create();

        try
        {
            using HttpRequestMessage request = protocol.ListRequest(
                baseUrl,
                target.ApiKey,
                target.Headers);

            using HttpResponseMessage response = await client.SendAsync(request, token);

            int status = (int)response.StatusCode;

            if (!response.IsSuccessStatusCode)
            {
                return await Rejected(response, target, status, token);
            }

            string body = await response.Content.ReadAsStringAsync(token);

            return ReadCatalog(_logger, Scope(protocolKey, request), status, body, target.ApiKey).Verdict;
        }
        catch (Exception failure) when (failure is UriFormatException)
        {
            return InvalidAddress(protocolKey, token);
        }
        catch (Exception failure) when (failure is FormatException or ArgumentException or InvalidOperationException)
        {
            return InvalidRequest(protocolKey, token);
        }
        catch (Exception failure) when (failure is IOException or HttpRequestException or TaskCanceledException)
        {
            return Broken(failure, protocolKey, token);
        }
    }

    public async Task<ProbeResult> ProbeChatAsync(ProbeTarget target, string modelId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        string protocolSetting = target.ProtocolKey ?? string.Empty;
        string apiKey = target.ApiKey ?? string.Empty;
        string selectedModel = modelId ?? string.Empty;
        bool auto = protocolSetting.Length == 0 || protocolSetting == ModelProtocols.Auto;

        target = target with
        {
            ApiKey = apiKey,
            ChatPath = target.ChatPath ?? string.Empty,
            Headers = target.Headers ?? []
        };

        string protocolKey = auto
            ? ModelProtocols.Infer(selectedModel.Trim()) ?? ModelProtocols.OpenAI
            : protocolSetting;

        ModelProtocol? protocol = ModelProtocols.Find(protocolKey);

        if (protocol is null || string.IsNullOrWhiteSpace(target.BaseUrl) || selectedModel.Trim().Length == 0)
        {
            return new ProbeResult(ProbeOutcome.NotFound, 0, 0);
        }

        string baseUrl = auto ? ModelProtocols.BaseFor(protocolKey, target.BaseUrl) : target.BaseUrl;
        string requestAddress = protocol.ChatUrl(baseUrl, target.ChatPath, selectedModel.Trim());

        if (!ModelProtocols.IsHttpAddress(baseUrl) || !ModelProtocols.IsHttpAddress(requestAddress))
        {
            return InvalidAddress(protocolKey, token);
        }

        if (!ValidRequest(target, protocol))
        {
            return InvalidRequest(protocolKey, token);
        }

        using HttpClient client = _http.Create();

        try
        {
            using HttpRequestMessage request = protocol.ChatRequest(
                baseUrl,
                target.ChatPath,
                target.ApiKey,
                selectedModel.Trim(),
                target.Headers);

            using HttpResponseMessage response = await client.SendAsync(request, token);

            int status = (int)response.StatusCode;

            if (!response.IsSuccessStatusCode)
            {
                return await Rejected(response, target, status, token);
            }

            string body = await response.Content.ReadAsStringAsync(token);

            if (ModelProtocols.IsMarkup(body))
            {
                _logger.LogWarning("对话接口回的是网页不是接口，地址多半少了版本段：{Scope} {Status}", Scope(protocolKey, request), status);

                return new ProbeResult(ProbeOutcome.WebPage, status, 0);
            }

            return new ProbeResult(ProbeOutcome.Reachable, status, 0);
        }
        catch (Exception failure) when (failure is UriFormatException)
        {
            return InvalidAddress(protocolKey, token);
        }
        catch (Exception failure) when (failure is FormatException or ArgumentException or InvalidOperationException)
        {
            return InvalidRequest(protocolKey, token);
        }
        catch (Exception failure) when (failure is IOException or HttpRequestException or TaskCanceledException)
        {
            return Broken(failure, protocolKey, token);
        }
    }

    private static bool ValidRequest(ProbeTarget target, ModelProtocol protocol)
    {
        return EndpointHeaders.IsValidValue(target.ApiKey)
            && EndpointHeaders.IsValid(protocol.Headers)
            && EndpointHeaders.IsValid(target.Headers);
    }

    private ProbeResult InvalidAddress(string protocolKey, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        _logger.LogWarning("端点地址无效，必须是 HTTP 或 HTTPS 绝对地址：{Protocol}", protocolKey);

        return new ProbeResult(ProbeOutcome.InvalidAddress, 0, 0);
    }

    private ProbeResult InvalidRequest(string protocolKey, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        _logger.LogWarning("端点请求项格式无效：{Protocol}", protocolKey);

        return new ProbeResult(ProbeOutcome.InvalidRequest, 0, 0);
    }

    private async Task<ProbeResult> Rejected(
        HttpResponseMessage response,
        ProbeTarget target,
        int status,
        CancellationToken token)
    {
        string detail = await Detail(response, target.ApiKey, token);

        if (ModelFaults.LooksLikePage(detail))
        {
            _logger.LogWarning("端点前面的网关拦截了探测：{Protocol} {Status}", target.ProtocolKey, status);

            return new ProbeResult(ProbeOutcome.Blocked, status, 0);
        }

        ProbeOutcome outcome = status switch
        {
            401 or 403 => ProbeOutcome.Unauthorized,
            404 => ProbeOutcome.NotFound,
            429 => ProbeOutcome.Throttled,
            _ => ProbeOutcome.Refused
        };

        _logger.LogWarning("端点探测被拒：{Protocol} {Status}", target.ProtocolKey, status);

        return new ProbeResult(outcome, status, 0)
        {
            Detail = detail
        };
    }

    private ProbeResult Broken(Exception failure, string protocolKey, CancellationToken token)
    {
        if (token.IsCancellationRequested)
        {
            throw new OperationCanceledException(token);
        }

        _logger.LogWarning("端点探测失败：{Protocol} {FailureType}", protocolKey, failure.GetType().Name);

        return new ProbeResult(ProbeOutcome.Unreachable, 0, 0);
    }

    private static async Task<string> Detail(
        HttpResponseMessage response,
        string apiKey,
        CancellationToken token)
    {
        string body;

        try
        {
            body = await response.Content.ReadAsStringAsync(token);
        }
        catch (Exception failure) when (failure is IOException or HttpRequestException or TaskCanceledException)
        {
            if (token.IsCancellationRequested)
            {
                throw new OperationCanceledException(token);
            }

            return string.Empty;
        }

        return Condense(body, apiKey);
    }

    internal static CatalogRead ReadCatalog(ILogger logger, string scope, int status, string body, string apiKey)
    {
        ModelListReply reply;

        try
        {
            reply = ModelProtocols.ReadList(body);
        }
        catch (Exception failure) when (failure is JsonException or NotSupportedException)
        {
            string text = Condense(body, apiKey);

            logger.LogWarning("模型目录不是 JSON，也不是网页：{Scope} {Status} {Body}", scope, status, text);

            return new CatalogRead(new ProbeResult(ProbeOutcome.Mismatch, status, 0) { Detail = text }, []);
        }

        if (reply.Shape == ModelListShape.Listed)
        {
            return new CatalogRead(new ProbeResult(ProbeOutcome.Reachable, status, reply.Models.Count), reply.Models);
        }

        if (reply.Shape == ModelListShape.Page)
        {
            logger.LogWarning("模型目录接口回的是网页不是接口，地址多半少了版本段：{Scope} {Status}", scope, status);

            return new CatalogRead(new ProbeResult(ProbeOutcome.WebPage, status, 0), []);
        }

        if (reply.Shape == ModelListShape.Empty)
        {
            logger.LogWarning("端点与密钥都通了，但这把密钥名下一个模型也没有：{Scope} {Status} {Body}", scope, status, Condense(body, apiKey));

            return new CatalogRead(new ProbeResult(ProbeOutcome.Empty, status, 0), []);
        }

        if (reply.Shape == ModelListShape.Refused)
        {
            string reason = Condense(reply.Message.Length > 0 ? reply.Message : body, apiKey);

            logger.LogWarning("端点回了 2xx，但正文说失败：{Scope} {Status} {Reason}", scope, status, reason);

            return new CatalogRead(new ProbeResult(ProbeOutcome.Refused, status, 0) { Detail = reason }, []);
        }

        string snippet = Condense(body, apiKey);

        logger.LogWarning("端点回了 JSON，但不是这套协议的模型目录：{Scope} {Status} {Body}", scope, status, snippet);

        return new CatalogRead(new ProbeResult(ProbeOutcome.Mismatch, status, 0) { Detail = snippet }, []);
    }

    internal static string Scope(string key, HttpRequestMessage request)
    {
        Uri? address = request.RequestUri;

        string path = address is { IsAbsoluteUri: true }
            ? address.GetLeftPart(UriPartial.Path)
            : address?.OriginalString ?? string.Empty;

        return key + " " + path;
    }

    private static string Condense(string body, string apiKey)
    {
        return ModelFaults.Condense(body, apiKey);
    }
}
