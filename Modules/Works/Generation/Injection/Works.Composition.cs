using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public enum WorkCompositionStand
{
    Ready,
    Asks,
    Blocked,
    Unavailable
}

public sealed record WorkCompositionSection(string Key, string Body, int Tokens)
{
    public bool Dropped { get; init; }

    public int Shadow { get; init; }
}

public sealed record WorkCompositionBudget(
    int ContextTokens,
    int OutputTokens,
    int InputTokens,
    int HistoryTokens,
    int EnvelopeTokens,
    int SafetyTokens,
    int BudgetTokens,
    int FittedTokens)
{
    public int HistoryChapters { get; init; }

    public bool IsKnown => InputTokens > 0;

    public bool IsWindowKnown => ContextTokens > 0 && OutputTokens > 0;
}

public sealed record WorkAssembly(
    string VolumeId,
    WorkPackageContent? Content,
    WorkPackageSlice? Slice,
    IReadOnlyList<WorkPackageRow> Blueprints,
    IReadOnlyDictionary<string, JsonElement> Fields);

public sealed record WorkComposition(
    string WorkId,
    string ChapterId,
    WorkCompositionStand Stand,
    WorkBudgetTier Tier)
{
    public static WorkComposition None { get; } = new(
        string.Empty,
        string.Empty,
        WorkCompositionStand.Unavailable,
        WorkBudgetTier.Blocked);

    public string VolumeId { get; init; } = string.Empty;

    public string ChapterTitle { get; init; } = string.Empty;

    public string Notice { get; init; } = string.Empty;

    public string Debt { get; init; } = string.Empty;

    public IReadOnlyList<WorkCompositionSection> Sections { get; init; } = [];

    public WorkCompositionBudget Budget { get; init; } =
        new(0, 0, 0, 0, 0, 0, 0, 0);

    public AgentInjection Injection { get; init; } = AgentInjection.None;

    public string SystemPrompt { get; init; } = string.Empty;

    public int SystemTokens { get; init; }
}

public sealed class WorkComposer
{
    private readonly WorkStorage _storage;

    private readonly WorkEntries _entries;

    private readonly WorkLedgerStore _ledger;

    private readonly WorkPackages _packages;

    private readonly WorkBudget _budget;

    private readonly WorkBudgetEnvelope _envelope;

    private readonly WorkSchemas _schemas;

    private readonly WorkManuscript _manuscript;

    private readonly WorkRecall _recall;

    private readonly WorkRetrieval _retrieval;

    private readonly IWorkEmbeddings _embeddings;

    private readonly WorkGate _gate;

    private readonly WorkInjectionPlan _plan;

    private readonly IAgentBudgets _budgets;

    private readonly IPromptCatalog _prompts;

    private readonly WorkReferences _references;

    public WorkComposer(
        WorkStorage storage,
        WorkEntries entries,
        WorkLedgerStore ledger,
        WorkPackages packages,
        WorkBudget budget,
        WorkBudgetEnvelope envelope,
        WorkSchemas schemas,
        WorkManuscript manuscript,
        WorkRecall recall,
        WorkRetrieval retrieval,
        WorkEntityVectors entityVectors,
        IWorkEmbeddings embeddings,
        WorkGate gate,
        WorkInjectionPlan plan,
        IAgentBudgets budgets,
        IPromptCatalog prompts)
    {
        _references = new WorkReferences(storage, entityVectors, entries);
        _storage = storage;
        _entries = entries;
        _ledger = ledger;
        _packages = packages;
        _budget = budget;
        _envelope = envelope;
        _schemas = schemas;
        _manuscript = manuscript;
        _recall = recall;
        _retrieval = retrieval;
        _embeddings = embeddings;
        _gate = gate;
        _plan = plan;
        _budgets = budgets;
        _prompts = prompts;
    }

    public AgentBudget Budget => _budgets.Domains;

    public WorkIndexEntry? Chaptered(string workId, string chapterId)
    {
        foreach (WorkIndexEntry entry in _storage.Entries(workId, WorkDomains.ChapterKey))
        {
            if (string.Equals(entry.Id, chapterId, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return null;
    }

    public WorkAssembly Assemble(string workId, WorkIndexEntry chapter)
    {
        string volumeId = chapter.ParentId ?? string.Empty;
        WorkPackageContent? content = volumeId.Length == 0 ? null : _packages.Content(workId, volumeId);

        return new WorkAssembly(
            volumeId,
            content,
            Sliced(content, chapter.Id),
            _packages.Blueprints(workId)?.Rows ?? [],
            _entries.Read(workId, WorkDomains.ChapterKey, chapter.Id));
    }

    public async Task<WorkBudgetResult> FitAsync(
        string workId,
        WorkIndexEntry chapter,
        WorkAssembly assembly,
        JsonElement estimated,
        CancellationToken token)
    {
        return _budget.Fit(
            await SourceAsync(workId, chapter, assembly, token),
            WorkBudgetPlan.For(
                _budgets.Domains,
                _recall.History(chapter.Words),
                _envelope.Tokens(WorkDomains.ManuscriptKey, estimated)));
    }

    private async Task<WorkBudgetSource> SourceAsync(
        string workId,
        WorkIndexEntry chapter,
        WorkAssembly assembly,
        CancellationToken token)
    {
        WorkPackageSlice? slice = assembly.Slice;
        IReadOnlyList<string> cast = slice?.Characters
            ?? WorkInjectionJson.Words(assembly.Fields, "Characters");

        WorkRecallResult reaped = await _retrieval.ReapAsync(
            workId,
            new WorkRecallQuery
            {
                Chapter = chapter.Id,
                Characters = cast,
                Foreshadowings = Pending(workId),
                Plan = Told(chapter, slice)
            },
            token);

        WorkRecallSource recalled = new()
        {
            Chapter = chapter.Id,
            Volume = assembly.VolumeId,
            Plan = _plan.Outline(workId),
            Words = chapter.Words,
            Recall = reaped.Recall,
            FirstSight = reaped.Sightings
        };

        return new WorkBudgetSource
        {
            Chapter = chapter.Id,
            Title = chapter.Title,
            Words = chapter.Words,
            Cast = cast,
            Roster = slice?.Roster ?? [],
            Plan = slice?.Plan?.Fields ?? new Dictionary<string, string>(StringComparer.Ordinal),
            Blueprints =
            [
                .. assembly.Blueprints.Where(row =>
                    slice?.Blueprints.Contains(row.Id, StringComparer.Ordinal) == true)
            ],
            Volume = assembly.Content?.Design,
            Warnings = _gate.Warned(workId, assembly.VolumeId, chapter),
            Ledger = _ledger.Read(workId),
            Trail = _ledger.Trail(workId),
            Names = _ledger.Naming(workId),
            Design = _packages.Design(workId),
            Slice = slice,
            Prose = _gate.Declaring(workId, chapter) ? _manuscript.Read(workId, chapter.Id) : string.Empty,
            Recall = _recall.Capture(workId, recalled),
            Elements = assembly.Content?.Elements
                ?? new Dictionary<string, List<WorkPackageRow>>(StringComparer.Ordinal),
            DescriptiveOnDemand = _embeddings.Stamp.IsKnown
        };
    }

    private static WorkPackageSlice? Sliced(WorkPackageContent? content, string chapterId)
    {
        foreach (WorkPackageSlice slice in content?.Slices ?? [])
        {
            if (string.Equals(slice.Chapter, chapterId, StringComparison.Ordinal))
            {
                return slice;
            }
        }

        return null;
    }

    private IReadOnlyList<string> Pending(string workId)
    {
        return
        [
            .. WorkLedgerFold
                .Of(
                    WorkLedger.Find(WorkLedger.ForeshadowingsKey)!,
                    _ledger.State(workId, WorkLedger.ForeshadowingsKey).History)
                .Where(entity => WorkLedgerStore.Text(entity.Entry, WorkLedger.ActionField) == WorkLedger.Setup)
                .Select(entity => entity.Entity)
        ];
    }

    private static string Told(WorkIndexEntry chapter, WorkPackageSlice? slice)
    {
        List<string> parts = [chapter.Title];

        if (slice?.Plan?.Fields is { Count: > 0 } planned)
        {
            parts.AddRange(planned.Values.Where(value => value.Length > 0));
        }

        return WorkMemory.Cut(
            string.Join(" ", parts.Where(part => part.Length > 0)),
            WorkLedgerThresholds.RecallQueryChars);
    }

    public string SystemPrompt()
    {
        return AgentComposer.Instruct(
            _schemas.Instructions(WorkDomains.ManuscriptKey),
            _prompts.ForDomain(WorkDomains.ManuscriptKey),
            _schemas.OutputContract(WorkDomains.ManuscriptKey));
    }

    public async Task<WorkComposition> ComposeAsync(
        string workId,
        string chapterId,
        CancellationToken token)
    {
        return await Task.Run(
            async () =>
            {
                if (Chaptered(workId, chapterId) is not { } chapter)
                {
                    return WorkComposition.None;
                }

                WorkAssembly assembly = Assemble(workId, chapter);

                if (_gate.Hard(workId, chapter, assembly.Slice) is { Length: > 0 } hard)
                {
                    return WorkComposition.None with
                    {
                        WorkId = workId,
                        ChapterId = chapterId,
                        VolumeId = assembly.VolumeId,
                        ChapterTitle = chapter.Title,
                        Stand = WorkCompositionStand.Blocked,
                        Notice = hard
                    };
                }

                JsonElement roster = WorkReferences.Json(_references.Upto(
                    workId,
                    WorkDomains.ManuscriptKey,
                    chapterId,
                    assembly.Blueprints,
                    string.Empty,
                    []));

                JsonElement estimated = WorkInjectionJson.Merge(
                    WorkPlaceholders.Scope(default, chapterId),
                    new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                    {
                        [WorkArguments.Upstream] = roster
                    });

                WorkBudgetResult fitted = await FitAsync(workId, chapter, assembly, estimated, token);

                return Composed(
                    workId,
                    chapter,
                    assembly,
                    fitted,
                    JsonText.Readable(roster),
                    _gate.Soft(workId, chapter),
                    _envelope.Tokens(WorkDomains.ManuscriptKey, estimated),
                    _recall.History(chapter.Words));
            },
            token);
    }

    public WorkComposition Composed(
        string workId,
        WorkIndexEntry chapter,
        WorkAssembly assembly,
        WorkBudgetResult fitted,
        string references,
        string soft,
        int envelope,
        int history)
    {
        AgentBudget budget = _budgets.Domains;
        int input = budget.InputTokens;
        int plan = Math.Max(0, input - history - envelope - WorkBudgetPlan.SafetyTokens);
        string system = SystemPrompt();

        return new WorkComposition(
            workId,
            chapter.Id,
            fitted.Blocked
                ? WorkCompositionStand.Blocked
                : soft.Length > 0
                    ? WorkCompositionStand.Asks
                    : WorkCompositionStand.Ready,
            fitted.Tier)
        {
            VolumeId = assembly.VolumeId,
            ChapterTitle = chapter.Title,
            Notice = fitted.Blocked
                ? WorkGate.Say(_schemas.Notices.BudgetExceeded, chapter.Id)
                : soft,
            Debt = _gate.Owed(workId, chapter),
            Sections = Sections(fitted, references),
            Budget = new WorkCompositionBudget(
                budget.ContextTokens,
                budget.OutputTokens,
                input,
                history,
                envelope,
                WorkBudgetPlan.SafetyTokens,
                plan,
                fitted.Tokens)
            {
                HistoryChapters = _recall.Window(chapter.Words)
            },
            Injection = fitted.Injection,
            SystemPrompt = system,
            SystemTokens = WorkTokens.Estimate(system)
        };
    }

    private static IReadOnlyList<WorkCompositionSection> Sections(
        WorkBudgetResult fitted,
        string references)
    {
        List<WorkCompositionSection> sections = [];

        foreach (string key in WorkBudgetSections.Ordered)
        {
            WorkBudgetSection section = key == WorkBudgetSections.References
                ? new WorkBudgetSection(references, references)
                : fitted.Sections.TryGetValue(key, out WorkBudgetSection? found)
                    ? found
                    : new WorkBudgetSection(string.Empty, string.Empty);

            string body = section.Text.Length == 0 ? section.Full : section.Text;

            sections.Add(new WorkCompositionSection(key, body, WorkTokens.Estimate(section.Text))
            {
                Dropped = section.Text.Length == 0 && section.Full.Length > 0,
                Shadow = section.Trimmed ? WorkTokens.Estimate(section.Full) : 0
            });
        }

        return sections;
    }
}
