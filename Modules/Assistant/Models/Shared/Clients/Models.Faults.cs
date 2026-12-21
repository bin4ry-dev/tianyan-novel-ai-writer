using System;
using System.ClientModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Assistant.Models;

public sealed class ModelEndpointException : HttpRequestException
{
    public ModelEndpointException(HttpStatusCode status, string detail, Exception cause)
        : base(Spell(status, detail), cause, status)
    {
        Code = status;
        Detail = detail;
    }

    public HttpStatusCode Code { get; }

    public DateTimeOffset? RetryAt { get; init; }

    public string Detail { get; }

    private static string Spell(HttpStatusCode status, string detail)
    {
        string head = "HTTP " + ((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture);

        return detail.Length == 0 ? head : head + " " + detail;
    }
}

public sealed class ModelCallException : Exception, IGenerationDiagnosticSource
{
    public ModelCallException(string message, Exception? cause)
        : base(message, cause)
    {
    }

    public bool Spent { get; init; }

    public GenerationDiagnostic Diagnostic => ModelFailover.IsToolFault(this)
        ? new(GenerationCause.ToolFailed)
        : InnerException is { } cause
            ? ModelFaults.Diagnose(cause)
            : new(GenerationCause.Unknown);
}

public static class ModelFaults
{
    public const int DetailLimit = 200;

    private const string Mask = "***";

    private static readonly char[] Tail = ['。', '；', '，', '.', ';', ','];

    public static GenerationDiagnostic Diagnose(Exception failure)
    {
        for (Exception? walked = failure; walked is not null; walked = walked.InnerException)
        {
            if (ModelFailover.IsToolFault(walked))
            {
                return new(GenerationCause.ToolFailed);
            }

            if (walked is IGenerationDiagnosticSource source)
            {
                return source.Diagnostic;
            }

            if (walked is ClientResultException { Status: > 0 } served)
            {
                return new(GenerationCause.ProviderFailure) { Count = served.Status };
            }

            if (walked is HttpRequestException)
            {
                return GenerationDiagnostics.FromException(walked);
            }

            if (walked is IOException or SocketException)
            {
                return new(GenerationCause.NetworkFailure);
            }
        }

        return GenerationDiagnostics.FromException(failure);
    }

    public static string Describe(Exception failure)
    {
        return Classify(failure).TrimEnd(Tail);
    }

    public static ModelCallException Localized(Exception failure)
    {
        return failure as ModelCallException ?? new ModelCallException(Describe(failure), failure);
    }

    public static ModelCallException Exhausted(ModelPurpose purpose, bool hasFallback, Exception? cause)
    {
        string named = ModelPurposes.Describe(purpose);
        string spoken = cause is null ? ModelsText.StatusFaultUnknown : Describe(cause);

        return new ModelCallException(
            hasFallback
                ? ModelsText.StatusBothFailedCause(named, spoken)
                : ModelsText.StatusPrimaryOnlyFailedCause(named, spoken),
            cause)
        {
            Spent = true
        };
    }

    public static bool Worth(Exception failure)
    {
        for (Exception? walked = failure; walked is not null; walked = walked.InnerException)
        {
            if (walked is ModelCallException { Spent: true }
                || ModelFailover.IsToolFault(walked)
                || ModelFailover.IsClientFault(walked))
            {
                return false;
            }
        }

        return ModelFailover.IsTransient(failure);
    }

    private static string Classify(Exception failure)
    {
        for (Exception? walked = failure; walked is not null; walked = walked.InnerException)
        {
            if (walked is ModelCallException or ModelStallException)
            {
                return walked.Message;
            }

            if (ModelFailover.IsToolFault(walked))
            {
                return ModelsText.StatusFaultTool;
            }

            if (Replied(walked) is { } answered)
            {
                return answered;
            }

            if (Transport(walked) is { } broken)
            {
                return broken;
            }
        }

        for (Exception? walked = failure; walked is not null; walked = walked.InnerException)
        {
            if (walked is TimeoutException or TaskCanceledException or OperationCanceledException)
            {
                return ModelsText.StatusFaultTimeout;
            }

            if (walked is IOException or SocketException)
            {
                return ModelsText.StatusFaultDropped;
            }
        }

        return ModelsText.StatusFaultUnknown;
    }

    private static string? Replied(Exception failure)
    {
        return failure switch
        {
            ModelEndpointException endpoint => Spoken((int)endpoint.Code, endpoint.Detail),
            ClientResultException { Status: > 0 } served => Spoken(served.Status, string.Empty),
            HttpRequestException { StatusCode: { } status } => Spoken((int)status, string.Empty),
            _ => null
        };
    }

    private static string Spoken(int status, string detail)
    {
        string head = status switch
        {
            401 or 403 => ModelsText.StatusFaultUnauthorized,
            404 => ModelsText.StatusFaultNotFound,
            408 => ModelsText.StatusFaultTimeout,
            429 => ModelsText.StatusFaultThrottled,
            >= 500 => ModelsText.StatusFaultServer(status),
            _ => ModelsText.StatusFaultRejected(status)
        };

        return detail.Length == 0 ? head : ModelsText.StatusWithDetail(head, detail);
    }

    private static string? Transport(Exception failure)
    {
        HttpRequestError? error = failure switch
        {
            HttpIOException broken => broken.HttpRequestError,
            HttpRequestException request => request.HttpRequestError,
            _ => null
        };

        return error switch
        {
            HttpRequestError.NameResolutionError => ModelsText.StatusFaultDns,
            HttpRequestError.ConnectionError => ModelsText.StatusFaultConnect,
            HttpRequestError.SecureConnectionError => ModelsText.StatusFaultTls,
            HttpRequestError.ProxyTunnelError => ModelsText.StatusFaultProxy,
            HttpRequestError.ResponseEnded or HttpRequestError.HttpProtocolError => ModelsText.StatusFaultDropped,
            _ => null
        };
    }

    public static string Quote(string body, string apiKey)
    {
        if (body.Trim().Length == 0 || LooksLikePage(body))
        {
            return string.Empty;
        }

        return Condense(Spelled(body) ?? body, apiKey);
    }

    private static string? Spelled(string body)
    {
        try
        {
            using JsonDocument parsed = JsonDocument.Parse(body);

            JsonElement root = parsed.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (root.TryGetProperty("error", out JsonElement failed))
            {
                if (failed.ValueKind == JsonValueKind.String)
                {
                    return failed.GetString();
                }

                if (failed.ValueKind == JsonValueKind.Array && failed.GetArrayLength() > 0)
                {
                    failed = failed[0];
                }

                if (failed.ValueKind == JsonValueKind.Object
                    && failed.TryGetProperty("message", out JsonElement nested)
                    && nested.ValueKind == JsonValueKind.String)
                {
                    return nested.GetString();
                }
            }

            return root.TryGetProperty("message", out JsonElement said) && said.ValueKind == JsonValueKind.String
                ? said.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool LooksLikePage(string body)
    {
        string head = body.TrimStart();

        return head.StartsWith('<')
            || head.StartsWith("<!", StringComparison.Ordinal)
            || head.Contains("<html", StringComparison.OrdinalIgnoreCase)
            || head.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase);
    }

    public static string Condense(string body, string apiKey)
    {
        string key = apiKey.Trim();

        if (key.Length > 0)
        {
            body = body.Replace(key, Mask, StringComparison.Ordinal);
        }

        string condensed = string.Join(' ', body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        return condensed.Length <= DetailLimit ? condensed : condensed[..DetailLimit];
    }
}
