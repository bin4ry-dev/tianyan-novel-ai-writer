using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TY.Framework.Common.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<GenerationCause>))]
public enum GenerationCause
{
    Unknown,
    ToolCallLimit,
    RepeatedToolCall,
    NoProgress,
    Cancelled,
    FirstResponseTimeout,
    ModelIdleTimeout,
    RequestTimeout,
    NoReply,
    OutputLimit,
    ContentFiltered,
    ModelUnavailable,
    AuthorizationDenied,
    ToolFailed,
    InvalidArguments,
    Prerequisite,
    ValidationFailed,
    NoResult,
    PlanNotStarted,
    EntryUnavailable,
    SearchUnavailable,
    StorageFailure,
    NetworkFailure,
    ProviderFailure,
    ToolRoundLimit
}

public sealed record GenerationDiagnostic(GenerationCause Cause)
{
    public string Tool { get; init; } = string.Empty;

    public int Count { get; init; }

    public int Limit { get; init; }

    public string Detail { get; init; } = string.Empty;
}

public interface IGenerationDiagnosticSource
{
    GenerationDiagnostic Diagnostic { get; }
}

public static class GenerationDiagnostics
{
    public static GenerationDiagnostic FromException(Exception failure)
    {
        foreach (Exception current in Walk(failure))
        {
            if (current is IGenerationDiagnosticSource source && source.Diagnostic is { Cause: not GenerationCause.Unknown } diagnostic)
            {
                return diagnostic;
            }
        }

        foreach (Exception current in Walk(failure))
        {
            if (current is HttpRequestException http)
            {
                return new GenerationDiagnostic(http.StatusCode is null
                    ? GenerationCause.NetworkFailure
                    : GenerationCause.ProviderFailure)
                {
                    Count = (int?)http.StatusCode ?? 0
                };
            }

            if (current is HttpIOException or System.Net.Sockets.SocketException)
            {
                return new(GenerationCause.NetworkFailure);
            }

            if (current is TimeoutException)
            {
                return new(GenerationCause.RequestTimeout);
            }

            if (current is UnauthorizedAccessException or IOException)
            {
                return new(GenerationCause.StorageFailure);
            }
        }

        return new(GenerationCause.Unknown);
    }

    private static IEnumerable<Exception> Walk(Exception failure)
    {
        yield return failure;

        if (failure is AggregateException aggregate)
        {
            foreach (Exception inner in aggregate.InnerExceptions)
            {
                foreach (Exception nested in Walk(inner))
                {
                    yield return nested;
                }
            }
        }
        else if (failure.InnerException is { } inner)
        {
            foreach (Exception nested in Walk(inner))
            {
                yield return nested;
            }
        }
    }

    public static GenerationDiagnostic? Finished(string reason)
    {
        return reason switch
        {
            "length" or "max_tokens" => new(GenerationCause.OutputLimit),
            "content_filter" or "safety" => new(GenerationCause.ContentFiltered),
            _ => null
        };
    }

    public static string Pack(GenerationDiagnostic diagnostic)
    {
        return JsonSerializer.Serialize(diagnostic, GenerationDiagnosticJson.Default.GenerationDiagnostic);
    }

    public static GenerationDiagnostic Unpack(string packed)
    {
        if (string.IsNullOrWhiteSpace(packed))
        {
            return new(GenerationCause.Unknown);
        }

        try
        {
            GenerationDiagnostic? diagnostic = JsonSerializer.Deserialize(packed, GenerationDiagnosticJson.Default.GenerationDiagnostic);
            return diagnostic is null || !Enum.IsDefined(diagnostic.Cause)
                ? new(GenerationCause.Unknown)
                : diagnostic with { Tool = diagnostic.Tool ?? string.Empty, Detail = diagnostic.Detail ?? string.Empty };
        }
        catch (JsonException)
        {
            return new(GenerationCause.Unknown);
        }
    }
}

[JsonSerializable(typeof(GenerationDiagnostic))]
internal sealed partial class GenerationDiagnosticJson : JsonSerializerContext
{
}
