using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public sealed class WorkInjection
{
    public const int AnalysisPerChapter = 3000;

    public const int AnalysisBudget = 40000;

    private readonly WorkStorage _storage;

    private readonly WorkEntries _entries;

    private readonly WorkSchemas _schemas;

    private readonly WorkSource _source;

    private readonly WorkErasures _erasures;

    private readonly WorkReferences _references;

    private readonly IWorkEmbeddings _embeddings;

    private readonly WorkSeam _seam;

    private readonly WorkGate _gate;

    private readonly WorkInjectionPlan _plan;

    private readonly WorkInjectionTask _task;

    private readonly WorkComposer _composer;

    private readonly WorkScaleStore _scale;

    private readonly ILogger<WorkInjection> _logger;

    public WorkInjection(
        WorkStorage storage,
        WorkEntries entries,
        WorkSchemas schemas,
        WorkSource source,
        WorkErasures erasures,
        WorkEntityVectors entityVectors,
        IWorkEmbeddings embeddings,
        WorkGate gate,
        WorkInjectionPlan plan,
        WorkInjectionTask task,
        WorkComposer composer,
        WorkScaleStore scale,
        ILogger<WorkInjection> logger)
    {
        _storage = storage;
        _references = new WorkReferences(storage, entityVectors, entries);
        _seam = new WorkSeam(storage, entries);
        _entries = entries;
        _schemas = schemas;
        _source = source;
        _erasures = erasures;
        _embeddings = embeddings;
        _gate = gate;
        _plan = plan;
        _task = task;
        _composer = composer;
        _scale = scale;
        _logger = logger;
    }

    public async ValueTask<AgentPreparation> PrepareAsync(
        WorkDomainRow domain,
        AgentDomainCall call,
        CancellationToken token)
    {
        return await Task.Run(async () => await PrepareCoreAsync(domain, call, token), token);
    }

    private async ValueTask<AgentPreparation> PrepareCoreAsync(
        WorkDomainRow domain,
        AgentDomainCall call,
        CancellationToken token)
    {
        Dictionary<string, JsonElement> extra = new(StringComparer.Ordinal);

        if (Unmet(domain.Key, call.WorkId) is { Length: > 0 } missing)
        {
            return Stopped(call, missing);
        }

        if (domain.Key == WorkDomains.OutlineKey || WorkFrame.Structural(domain.Key) || WorkDomains.WritesProse(domain.Key))
        {
            extra[WorkArguments.FrameStamp] = WorkPlaceholders.Word(_plan.Stamp(call.WorkId));

            if (!WorkFrame.Valid(_plan.Outline(call.WorkId)))
            {
                return Stopped(call, _schemas.Notices.ScaleRequired ?? string.Empty);
            }
        }

        if ((domain.Key is WorkDomains.VolumeKey or WorkDomains.ChapterKey or WorkDomains.BlueprintKey || WorkDomains.WritesProse(domain.Key))
            && !_scale.PlotAllocationMatches(call.WorkId))
        {
            return Stopped(call, WorksPlanText.NoticePlotBudgetConflict);
        }

        bool named = Asked(call.Arguments);

        if (Withheld(domain, call, named) is { Length: > 0 } withheld)
        {
            return Stopped(call, withheld);
        }

        int batch = named ? 1 : Wanted(call);

        if (domain.Key == WorkDomains.PlotKey && !named && !call.Revises && _scale.Planned(call.WorkId))
        {
            WorkScaleRecord? record = _scale.Read(call.WorkId);

            if (!WorkScaleStore.CurrentPlots(record) || !WorkScaleStore.FitsPlots(record!, _scale.PlotEvents(call.WorkId), false))
            {
                return Stopped(call, WorksPlanText.NoticePlotBudgetConflict);
            }

            batch = _plan.Plot(call, extra, batch);

            if (batch == 0)
            {
                return Stopped(call with { Batch = 0 }, WorksPlanText.StatusPlotsFull);
            }
        }

        if (domain.Key == WorkDomains.OutlineKey
            && _scale.Read(call.WorkId) is { Plots.Count: > 0 } plotScale
            && !WorkScaleStore.FitsPlots(plotScale, _scale.PlotEvents(call.WorkId), true))
        {
            return Stopped(call, WorksPlanText.NoticePlotBudgetConflict);
        }

        float[] queryVector = Ranks(domain)
            ? await Encoded(call, token)
            : [];

        JsonElement? references = Referenced(domain, call, queryVector);

        if (references is { } roster && ReferencesInBody(domain.Key))
        {
            extra[WorkArguments.Upstream] = roster;
        }

        if (Recalls(domain.Key))
        {
            await ErasedAsync(call, extra, token);
        }

        Standalone(domain, call, extra);

        switch (domain.Key)
        {
            case WorkDomains.AnalysisKey:
                Analysed(call, extra);

                break;

            case WorkDomains.OutlineKey:
                await _plan.OutlineAsync(call, extra, token);

                if (!named && _storage.Entries(call.WorkId, WorkDomains.OutlineKey) is [WorkIndexEntry standing, ..])
                {
                    extra[WorkArguments.Entry] = WorkPlaceholders.Word(standing.Id);
                }

                break;

            case WorkDomains.VolumeKey:
                batch = await _plan.VolumeAsync(call, extra, batch, named, token);

                break;

            case WorkDomains.ChapterKey:
                batch = await _plan.ChapterAsync(call, extra, batch, named, token);

                break;

            case WorkDomains.BlueprintKey:
                batch = await _plan.BlueprintAsync(call, extra, batch, named, token);

                break;
        }

        if (!named && batch <= 0 && WorkSchemas.Allotted(domain.Key))
        {
            return Stopped(call with { Batch = 0 }, Full(domain.Key, call));
        }

        if (_seam.For(call.WorkId, domain.Key, call.ScopeId) is { Length: > 0 } seam)
        {
            extra[WorkArguments.Seam] = WorkPlaceholders.Word(seam);
        }

        extra[WorkArguments.Batch] = WorkInjectionJson.Number(batch);

        AgentDomainCall prepared = call with
        {
            Arguments = WorkInjectionJson.Merge(call.Arguments, extra),
            Batch = batch
        };

        if (domain.Key == WorkDomains.PolishKey)
        {
            return _task.Polishing(prepared);
        }

        if (domain.Key == WorkDomains.AnalysisKey)
        {
            return _task.Analysing(prepared);
        }

        if (domain.Key == WorkDomains.ManuscriptKey)
        {
            return await ManuscriptAsync(prepared, references, queryVector, token);
        }

        return new AgentPreparation(prepared) { Injection = Injected(references) };
    }

    private void Standalone(
        WorkDomainRow domain,
        AgentDomainCall call,
        Dictionary<string, JsonElement> extra)
    {
        if (_schemas.Labels.Standalone is not { Length: > 0 } label)
        {
            return;
        }

        foreach (WorkFieldRow row in WorkFields.Optional(domain.Key))
        {
            if (row.Kind != WorkFieldKind.Reference
                || row.ReferenceDomainKey is not { Length: > 0 } target
                || Named(call.Arguments, row.Key) is not null
                || _storage.Entries(call.WorkId, target).Count > 0)
            {
                continue;
            }

            extra[WorkArguments.Standalone] = WorkPlaceholders.Word(label);

            _logger.LogInformation(
                "域 {DomainKey} 的 {FieldKey} 没有上游条目可挂，这一次按独立条目生成",
                domain.Key,
                row.Key);

            return;
        }
    }

    private void Analysed(AgentDomainCall call, Dictionary<string, JsonElement> extra)
    {
        extra[WorkArguments.SourceScope] = WorkPlaceholders.Word(
            _source.Has(call.WorkId) || call.Attachments.Any(attachment => !string.IsNullOrWhiteSpace(attachment.Text))
                ? _schemas.Labels.AnalysisScopeSample ?? string.Empty
                : _schemas.Labels.AnalysisScopeNone ?? string.Empty);

        if (_source.Read(call.WorkId) is not { } catalog)
        {
            return;
        }

        if (Named(call.Arguments, WorkAnalysisFields.AuthorField) is null
            && catalog.Author is { Length: > 0 } author)
        {
            extra[WorkAnalysisFields.AuthorField] = WorkPlaceholders.Word(author);
        }

        if (Named(call.Arguments, WorkAnalysisFields.GenreField) is null
            && catalog.Genre is { Length: > 0 } genre)
        {
            extra[WorkAnalysisFields.GenreField] = WorkPlaceholders.Word(genre);
        }
    }

    public string Unmet(string domainKey, string workId)
    {
        if (Lacking(domainKey, workId) is not { Count: > 0 } lacking)
        {
            return string.Empty;
        }

        _logger.LogWarning(
            "域 {DomainKey} 的硬前置还缺 {Missing}，这一次不调模型",
            domainKey,
            string.Join("、", lacking));

        return WorkGate.Say(
            _schemas.Notices.UpstreamMissing,
            _schemas.Describe(domainKey),
            string.Join("、", lacking.Select(_schemas.Describe)));
    }

    public WorkAllocationPlan Allocation(string workId)
    {
        return _plan.Outline(workId);
    }

    public WorkVacancy Vacancy(string workId, string domainKey)
    {
        return _plan.Vacancy(workId, domainKey);
    }

    private string Withheld(WorkDomainRow domain, AgentDomainCall call, bool named)
    {
        if (Unmet(domain.Key, call.WorkId) is { Length: > 0 } unmet)
        {
            return unmet;
        }

        if (Sealing(call.Arguments))
        {
            return string.Empty;
        }

        if (!named
            && WorkSchemas.Batched(domain.Key)
            && !Numbered(call.Arguments)
            && !Asked(call.Arguments, WorkArguments.Proceed)
            && !_scale.Planned(call.WorkId))
        {
            _logger.LogWarning("域 {DomainKey} 这一次没说要产几条，这一次不调模型", domain.Key);

            return WorkGate.Say(_schemas.Notices.CountMissing, _schemas.Describe(domain.Key));
        }

        if (!named
            && WorkSchemas.Allocating(domain.Key)
            && !Sized(call.Arguments)
            && !Asked(call.Arguments, WorkArguments.Proceed)
            && _scale.Chapters(call.WorkId) <= 0)
        {
            _logger.LogWarning("域 {DomainKey} 这一次没说全书多少章，这一次不调模型", domain.Key);

            return WorkGate.Say(_schemas.Notices.SizeMissing, _schemas.Describe(domain.Key));
        }

        return domain.Key == WorkDomains.AnalysisKey ? Unsourced(call) : string.Empty;
    }

    private IReadOnlyList<string> Lacking(string domainKey, string workId)
    {
        List<string> lacking = [];

        foreach (string required in WorkAgentDomains.Demands(domainKey))
        {
            if (_storage.Entries(workId, required).Count == 0)
            {
                lacking.Add(required);
            }
        }

        return lacking;
    }

    private string Unsourced(AgentDomainCall call)
    {
        if (call.Attachments.Any(attachment => !string.IsNullOrWhiteSpace(attachment.Text)))
        {
            return string.Empty;
        }

        WorkSourceCatalog? catalog = _source.Read(call.WorkId);
        List<string> lacking = [];

        foreach (WorkFieldRow row in WorkFields.Backfilled(WorkDomains.AnalysisKey))
        {
            if (Named(call.Arguments, row.Key) is not null || Carried(catalog, row.Key) is not null)
            {
                continue;
            }

            lacking.Add(row.Key);
        }

        if (lacking.Count == 0)
        {
            return string.Empty;
        }

        _logger.LogWarning(
            "拆书域缺 {Missing}，书源里也补不出来，这一次不调模型",
            string.Join("、", lacking));

        return WorkGate.Say(_schemas.Notices.SourceMissing, string.Join("、", lacking));
    }

    private static string? Carried(WorkSourceCatalog? catalog, string fieldKey)
    {
        if (catalog is null)
        {
            return null;
        }

        string value = fieldKey == WorkAnalysisFields.AuthorField ? catalog.Author : catalog.Genre;

        return value.Length > 0 ? value : null;
    }

    private string Full(string domainKey, AgentDomainCall call)
    {
        if (domainKey == WorkDomains.VolumeKey)
        {
            int total = _plan.Outline(call.WorkId).TotalVolumes;
            int built = _storage.Entries(call.WorkId, WorkDomains.VolumeKey).Count;

            return WorkGate.Say(_schemas.Notices.VolumesFull, total, built, Math.Max(0, total - built));
        }

        string volume = _storage
            .Entries(call.WorkId, WorkDomains.VolumeKey)
            .FirstOrDefault(entry => entry.Id == call.ScopeId)
            ?.Title
            ?? call.ScopeId
            ?? string.Empty;

        return WorkGate.Say(_schemas.Notices.ScopeFull, _schemas.Describe(domainKey), volume);
    }

    private static AgentPreparation Stopped(AgentDomainCall call, string notice)
    {
        Dictionary<string, JsonElement> stopped = new(StringComparer.Ordinal)
        {
            [WorkArguments.Notice] = WorkPlaceholders.Word(notice)
        };

        return new AgentPreparation(call with { Arguments = WorkInjectionJson.Merge(call.Arguments, stopped) });
    }

    private static bool Sealing(JsonElement arguments)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && (arguments.TryGetProperty(WorkArguments.Blanks, out _)
                || arguments.TryGetProperty(WorkArguments.Lagging, out _)
                || arguments.TryGetProperty(WorkArguments.Uncovered, out _));
    }

    private static bool Numbered(JsonElement arguments)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(WorkArguments.Count, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int counted)
            && counted > 0;
    }

    private static bool Sized(JsonElement arguments)
    {
        return Whole(arguments, WorkArguments.TotalChapters)
            || Whole(arguments, WorkArguments.TotalVolumes);
    }

    private static bool Whole(JsonElement arguments, string name)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int number)
            && number > 0;
    }

    public static string? SourceScope(JsonElement arguments)
    {
        return Named(arguments, WorkArguments.SourceScope);
    }

    public static string? Chapter(AgentDomainCall call)
    {
        string? chapterId = Named(call.Arguments, WorkArguments.Scope)
            ?? Named(call.Arguments, WorkArguments.Entry)
            ?? call.ScopeId;

        return chapterId is { Length: > 0 } && WorkIdentity.IsValid(chapterId, WorkDomains.ChapterKey)
            ? chapterId
            : null;
    }

    public static string? Named(JsonElement holder, string name)
    {
        if (holder.ValueKind != JsonValueKind.Object
            || !holder.TryGetProperty(name, out JsonElement value)
            || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string? text = value.GetString();

        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private async ValueTask<AgentPreparation> ManuscriptAsync(
        AgentDomainCall call,
        JsonElement? references,
        float[] queryVector,
        CancellationToken token)
    {
        if (Chapter(call) is not { } chapterId)
        {
            return new AgentPreparation(call) { Injection = Injected(references) };
        }

        return await Task.Run(
            async () =>
            {
                if (_composer.Chaptered(call.WorkId, chapterId) is not { } chapter)
                {
                    return new AgentPreparation(call) { Injection = Injected(references) };
                }

                WorkAssembly assembly = _composer.Assemble(call.WorkId, chapter);

                if (_gate.Ahead(
                    call.WorkId,
                    chapter,
                    assembly.Slice,
                    Asked(call.Arguments, WorkArguments.Proceed)) is { Length: > 0 } notice)
                {
                    return new AgentPreparation(call with { Arguments = Warned(call.Arguments, notice) });
                }

                JsonElement windowed = Windowed(call, chapterId, assembly.Blueprints, queryVector);

                WorkBudgetResult fitted = await _composer.FitAsync(
                    call.WorkId,
                    chapter,
                    assembly,
                    Estimated(call.Arguments, windowed),
                    token);

                if (fitted.Blocked)
                {
                    _logger.LogWarning(
                        "章节 {ChapterId} 的底座层就已经超预算，这一次不调模型：{Tokens} token",
                        chapterId,
                        fitted.Tokens);

                    return new AgentPreparation(
                        call with
                        {
                            Arguments = Warned(
                                call.Arguments,
                                WorkGate.Say(_schemas.Notices.BudgetExceeded, chapterId))
                        });
                }

                return new AgentPreparation(call) { Injection = Rostered(fitted.Injection, windowed) };
            },
            token);
    }

    private static JsonElement Estimated(JsonElement arguments, JsonElement windowed)
    {
        return WorkInjectionJson.Merge(
            arguments,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkArguments.Upstream] = windowed
            });
    }

    private static JsonElement Warned(JsonElement arguments, string notice)
    {
        return WorkInjectionJson.Merge(
            arguments,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkArguments.Notice] = WorkPlaceholders.Word(notice)
            });
    }

    private JsonElement Windowed(
        AgentDomainCall call,
        string chapterId,
        IReadOnlyList<WorkPackageRow> blueprints,
        float[] queryVector)
    {
        return WorkReferences.Json(_references.Upto(
            call.WorkId,
            WorkDomains.ManuscriptKey,
            chapterId,
            blueprints,
            Named(call.Arguments, WorkArguments.Query) ?? string.Empty,
            queryVector));
    }

    private static AgentInjection Rostered(AgentInjection injection, JsonElement? references)
    {
        if (references is null)
        {
            return injection;
        }

        string roster = Injected(references).Baseline;

        return injection with
        {
            Baseline = string.Join(
                Environment.NewLine,
                new[] { injection.Baseline, roster }.Where(part => part.Length > 0))
        };
    }

    public string Owed(string workId, WorkIndexEntry chapter)
    {
        return _gate.Owed(workId, chapter);
    }

    private static bool Asked(JsonElement arguments)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(WorkArguments.Entry, out JsonElement value)
            && value.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(value.GetString());
    }

    private static int Wanted(AgentDomainCall call)
    {
        int ceiling = Math.Max(1, call.Batch);

        if (call.Arguments.ValueKind == JsonValueKind.Object
            && call.Arguments.TryGetProperty(WorkArguments.Count, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int counted))
        {
            return Math.Clamp(counted, 1, ceiling);
        }

        return ceiling;
    }

    private static bool Asked(JsonElement arguments, string name)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.True;
    }

    public static IReadOnlyList<WorkSlot> Slots(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty(WorkArguments.Slots, out JsonElement rows)
            || rows.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<WorkSlot> slots = [];

        foreach (JsonElement row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            slots.Add(new WorkSlot(
                WorkInjectionJson.Read(row, WorkArguments.Index),
                WorkInjectionJson.Read(row, "chapterNumber"),
                WorkInjectionJson.Word(row, "chapterId"),
                WorkInjectionJson.Word(row, "chapterTitle"))
            {
                Stage = WorkInjectionJson.Word(row, "stage"),
                EventType = WorkInjectionJson.Word(row, "eventType"),
                PlotId = WorkInjectionJson.Word(row, "plotId"),
                VolumeNumber = WorkInjectionJson.Read(row, "volumeNumber")
            });
        }

        return slots;
    }

    public static JsonElement? Structure(JsonElement arguments)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(WorkArguments.Structure, out JsonElement value)
            && value.ValueKind == JsonValueKind.Object
                ? value
                : null;
    }

    public static JsonElement Describe(WorkAllocationPlan plan)
    {
        return WorkInjectionPlan.Describe(plan);
    }

    private JsonElement? Referenced(
        WorkDomainRow domain,
        AgentDomainCall call,
        float[] queryVector)
    {
        if (WorkAgentDomains.Requires(domain.Key).Count == 0)
        {
            return null;
        }

        string query = Named(call.Arguments, WorkArguments.Query) ?? string.Empty;

        List<WorkReferenceGroup> groups = [.. _references.Upstream(call.WorkId, domain.Key, query, queryVector)];

        if (domain.HasIndex
            && _references.Siblings(
                call.WorkId,
                domain.Key,
                query,
                queryVector,
                Named(call.Arguments, WorkArguments.Entry)) is { Items.Count: > 0 } siblings)
        {
            groups.Add(siblings);
        }

        return WorkReferences.Json(groups);
    }

    private static bool ReferencesInBody(string domainKey)
    {
        return domainKey == WorkDomains.PolishKey;
    }

    private static AgentInjection Injected(JsonElement? references)
    {
        return references is { } roster
            ? new AgentInjection(
                AgentComposer.Section("references", JsonText.Readable(roster)),
                string.Empty,
                string.Empty,
                string.Empty)
            : AgentInjection.None;
    }

    private static bool Ranks(WorkDomainRow domain)
    {
        return WorkAgentDomains.Requires(domain.Key).Any(WorkEntityProjection.Covers)
            || (domain.HasIndex && WorkEntityProjection.Covers(domain.Key));
    }

    private async ValueTask<float[]> Encoded(AgentDomainCall call, CancellationToken token)
    {
        string query = Named(call.Arguments, WorkArguments.Query) ?? string.Empty;

        if (!_embeddings.Stamp.IsKnown || query.Length == 0)
        {
            return [];
        }

        IReadOnlyList<float[]> encoded = await _embeddings.EncodeAsync(
            [query],
            WorkEmbeddingKind.Query,
            token);

        return encoded.Count == 0 ? [] : encoded[0];
    }

    public static bool Recalls(string domainKey)
    {
        return WorkFields.ReferencedDomains(domainKey).Count > 0;
    }

    private async ValueTask ErasedAsync(
        AgentDomainCall call,
        Dictionary<string, JsonElement> extra,
        CancellationToken token)
    {
        IReadOnlyList<WorkErasureRow> erased = await Task.Run(
            () => Gone(call.WorkId, _erasures.Recent(call.WorkId)),
            token);

        if (erased.Count == 0)
        {
            return;
        }

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (WorkErasureRow row in erased)
            {
                writer.WriteStartObject();
                writer.WriteString("id", row.EntryId);
                writer.WriteString("title", row.Title);
                writer.WriteString("domainKey", row.DomainKey);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        extra[WorkArguments.Erased] = WorkInjectionJson.Parse(buffer);
    }

    private IReadOnlyList<WorkErasureRow> Gone(string workId, IReadOnlyList<WorkErasureRow> erased)
    {
        Dictionary<string, HashSet<string>> live = new(StringComparer.Ordinal);
        List<WorkErasureRow> gone = [];

        foreach (WorkErasureRow row in erased)
        {
            if (WorkDomains.Find(row.DomainKey) is not { HasIndex: true })
            {
                gone.Add(row);

                continue;
            }

            if (!live.TryGetValue(row.DomainKey, out HashSet<string>? ids))
            {
                ids = new HashSet<string>(
                    _storage.Entries(workId, row.DomainKey).Select(entry => entry.Id),
                    StringComparer.Ordinal);
                live[row.DomainKey] = ids;
            }

            if (!ids.Contains(row.EntryId))
            {
                gone.Add(row);
            }
        }

        return gone;
    }
}
