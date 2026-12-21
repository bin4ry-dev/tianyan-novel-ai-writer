using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public sealed record WorkWantedCharacter(string PlotId, string Name, string Standing, string Note);

public sealed record WorkWantedResult(int Built, int Linked)
{
    public static WorkWantedResult None { get; } = new(0, 0);

    public IReadOnlyList<string> Declared { get; init; } = [];

    public bool IsEmpty => Built == 0 && Linked == 0;
}

public sealed class WorkWanted
{
    private readonly WorkStorage _storage;

    private readonly WorkStructure _structure;

    private readonly WorkEntries _entries;

    private readonly ILogger _logger;

    public WorkWanted(
        WorkStorage storage,
        WorkStructure structure,
        WorkEntries entries,
        ILogger logger)
    {
        _storage = storage;
        _structure = structure;
        _entries = entries;
        _logger = logger;
    }

    public IReadOnlyList<WorkWantedCharacter> Asked(string workId)
    {
        List<WorkWantedCharacter> asked = [];

        foreach (WorkIndexEntry plot in _storage.Entries(workId, WorkDomains.PlotKey))
        {
            IReadOnlyDictionary<string, JsonElement> fields = _entries.Read(
                workId,
                WorkDomains.PlotKey,
                plot.Id);

            if (!fields.TryGetValue(WorkPlotFields.Wanted, out JsonElement rows)
                || rows.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (JsonElement row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object
                    || Said(row, WorkPlotFields.WantedName) is not { Length: > 0 } name)
                {
                    continue;
                }

                asked.Add(new WorkWantedCharacter(
                    plot.Id,
                    name,
                    Said(row, WorkPlotFields.WantedStanding),
                    Said(row, WorkPlotFields.WantedNote)));
            }
        }

        return asked;
    }

    public async ValueTask<WorkWantedResult> BuildAsync(string workId, CancellationToken token)
    {
        IReadOnlyList<WorkWantedCharacter> asked = await Task.Run(() => Asked(workId), token);

        if (asked.Count == 0)
        {
            return WorkWantedResult.None;
        }

        Dictionary<string, string> known = Named(workId);
        Dictionary<string, List<string>> joined = new(StringComparer.Ordinal);
        List<string> declared = [];
        int built = 0;

        foreach (WorkWantedCharacter wanted in asked)
        {
            token.ThrowIfCancellationRequested();

            if (!known.TryGetValue(wanted.Name, out string? entryId))
            {
                if (await Task.Run(
                    () => _structure.Declare(workId, WorkDomains.CharacterKey, wanted.Name),
                    token) is not { } created)
                {
                    _logger.LogWarning("待建角色没能建出条目：{Name}", wanted.Name);

                    continue;
                }

                entryId = created.Id;
                known[wanted.Name] = entryId;
                declared.Add(entryId);
                built++;

                await _entries.WriteAsync(
                    workId,
                    WorkDomains.CharacterKey,
                    entryId,
                    Opening(wanted),
                    token: token);
            }

            if (!joined.TryGetValue(wanted.PlotId, out List<string>? pointed))
            {
                pointed = [];
                joined[wanted.PlotId] = pointed;
            }

            if (!pointed.Contains(entryId, StringComparer.Ordinal))
            {
                pointed.Add(entryId);
            }
        }

        int linked = await LinkAsync(workId, joined, token);

        _logger.LogInformation("待建角色处理完：新建 {Built} 个条目，连回 {Linked} 条剧情", built, linked);

        return new WorkWantedResult(built, linked) { Declared = declared };
    }

    private async ValueTask<int> LinkAsync(
        string workId,
        Dictionary<string, List<string>> joined,
        CancellationToken token)
    {
        int linked = 0;

        foreach ((string plotId, List<string> pointed) in joined)
        {
            token.ThrowIfCancellationRequested();

            IReadOnlyDictionary<string, JsonElement> fields = _entries.Read(
                workId,
                WorkDomains.PlotKey,
                plotId);

            List<string> cast =
            [
                .. fields.TryGetValue(WorkPlotCast, out JsonElement held)
                    ? WorkMerge.Words(held)
                    : []
            ];

            foreach (string entryId in pointed.Where(id => !cast.Contains(id, StringComparer.Ordinal)))
            {
                cast.Add(entryId);
            }

            if (await _entries.WriteAsync(
                workId,
                WorkDomains.PlotKey,
                plotId,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkPlotCast] = JsonValues.Of(cast),
                    [WorkPlotFields.Wanted] = Cleared()
                },
                token: token) is not null)
            {
                linked++;
            }
        }

        return linked;
    }

    private Dictionary<string, string> Named(string workId)
    {
        Dictionary<string, string> named = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry entry in _storage.Entries(workId, WorkDomains.CharacterKey))
        {
            if (entry.Title is { Length: > 0 } title && !named.ContainsKey(title))
            {
                named[title] = entry.Id;
            }
        }

        return named;
    }

    private static Dictionary<string, JsonElement> Opening(WorkWantedCharacter wanted)
    {
        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);

        if (wanted.Standing.Length > 0)
        {
            fields[StandingField] = JsonValues.Of(wanted.Standing);
        }

        if (wanted.Note.Length > 0)
        {
            fields[NoteField] = JsonValues.Of(wanted.Note);
        }

        return fields;
    }

    private static JsonElement Cleared()
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();
            writer.WriteEndArray();
        }

        return JsonValues.Parse(buffer);
    }

    private static string Said(JsonElement row, string key)
    {
        return row.TryGetProperty(key, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? string.Empty
            : string.Empty;
    }

    private const string WorkPlotCast = "Characters";

    private const string StandingField = "Identity";

    private const string NoteField = "Origin";
}
