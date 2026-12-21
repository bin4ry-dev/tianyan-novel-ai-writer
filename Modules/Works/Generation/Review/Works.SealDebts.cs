using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkSealDebts
{
    private readonly WorkDomainRow _domain;

    private readonly WorkStorage _storage;

    private readonly WorkSeal _seal;

    private readonly WorkSchemas _schemas;

    private readonly Func<IAgentDomainSource> _domains;

    private readonly ILogger _logger;

    public WorkSealDebts(
        WorkDomainRow domain,
        WorkStorage storage,
        WorkSeal seal,
        WorkSchemas schemas,
        Func<IAgentDomainSource> domains,
        ILogger logger)
    {
        _domain = domain;
        _storage = storage;
        _seal = seal;
        _schemas = schemas;
        _domains = domains;
        _logger = logger;
    }

    public async ValueTask<IReadOnlyList<AgentPreparation>> PrepareAsync(
        AgentPreparation prepared,
        CancellationToken token)
    {
        AgentDomainCall call = prepared.Call;

        if (call.Revises
            || WorkInjection.Named(call.Arguments, WorkArguments.Notice) is { Length: > 0 }
            || WorkSealing.Patching(call.Arguments)
            || WorkSealing.Sealing(call.Arguments))
        {
            return [];
        }

        WorkSealReport report = await Task.Run(() => _seal.Before(call.WorkId, _domain.Key), token);

        if (report.IsEmpty)
        {
            return [];
        }

        List<AgentPreparation> debts = [];

        foreach (WorkSealCall sealed_ in WorkSealing.Calls(report))
        {
            if (_domains().Find(sealed_.DomainKey) is not { } owner)
            {
                continue;
            }

            IReadOnlyList<WorkIndexEntry> editable = Editable(call.WorkId, sealed_);

            if (editable.Count == 0)
            {
                _logger.LogInformation("域 {DomainKey} 没有可改的已有条目，这一次封口跳过它", sealed_.DomainKey);

                continue;
            }

            AgentPreparation owing = await owner.PrepareAsync(
                new AgentDomainCall(call.WorkId, sealed_.DomainKey)
                {
                    Arguments = Listed(sealed_.Arguments, editable),
                    Batch = Math.Max(1, sealed_.Batch),
                    Revises = true,
                    Schema = _schemas.Sealed(
                        sealed_.DomainKey,
                        sealed_.Kind,
                        sealed_.Fields,
                        [.. editable.Select(entry => entry.Id)])
                },
                token);

            if (WorkInjection.Named(owing.Call.Arguments, WorkArguments.Notice) is { Length: > 0 } refused)
            {
                _logger.LogWarning(
                    "封口的前置调用被域 {DomainKey} 的闸门拦下：{Notice}",
                    sealed_.DomainKey,
                    refused);

                continue;
            }

            debts.Add(owing with { Debts = [] });
        }

        return debts;
    }

    private IReadOnlyList<WorkIndexEntry> Editable(string workId, WorkSealCall sealed_)
    {
        IReadOnlyList<WorkIndexEntry> entries = _storage.Entries(workId, sealed_.DomainKey);

        if (sealed_.Kind != WorkSealKind.Filling)
        {
            return entries;
        }

        HashSet<string> touched = new(sealed_.Touched, StringComparer.Ordinal);

        return [.. entries.Where(entry => touched.Contains(entry.Id))];
    }

    private static JsonElement Listed(JsonElement arguments, IReadOnlyList<WorkIndexEntry> editable)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();

            if (arguments.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in arguments.EnumerateObject())
                {
                    property.WriteTo(writer);
                }
            }

            writer.WriteStartArray(WorkArguments.Editable);

            foreach (WorkIndexEntry entry in editable)
            {
                writer.WriteStartObject();
                writer.WriteString(WorkArguments.Entry, entry.Id);
                writer.WriteString(WorkArguments.Title, entry.Title);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return WorkInjectionJson.Parse(buffer);
    }
}
