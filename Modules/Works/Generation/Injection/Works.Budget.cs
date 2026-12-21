using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record WorkBudgetPlan(int Tokens)
{
    public const int SafetyTokens = 600;

    public static WorkBudgetPlan Unbounded { get; } = new(int.MaxValue);

    public static WorkBudgetPlan For(AgentBudget budget, int historyTokens, int envelopeTokens)
    {
        return budget.IsKnown
            ? new WorkBudgetPlan(Math.Max(
                0,
                budget.InputTokens - historyTokens - envelopeTokens - SafetyTokens))
            : Unbounded;
    }

    public bool Fits(int used) => used <= Tokens;
}

public enum WorkBudgetTier
{
    Full,
    LeanMemory,
    DigestMemory,
    NoMemory,
    LeanDesign,
    TrimmedDesign,
    Blocked
}

public static class WorkBudgetSections
{
    public const string Constraints = "constraints";

    public const string ChapterPlan = "chapter_plan";

    public const string ChangesSkeleton = "changes_skeleton";

    public const string References = "references";

    public const string Background = "background";

    public const string Memory = "memory";

    public const string Task = "task";

    public static IReadOnlyList<string> Ordered { get; } =
    [
        Constraints,
        ChapterPlan,
        ChangesSkeleton,
        References,
        Background,
        Memory,
        Task
    ];
}

public sealed record WorkBudgetBaseline(string Constraints, string ChapterPlan, string ChangesSkeleton)
{
    private string? _text;

    public string Text => _text ??= string.Join(
        Environment.NewLine,
        new[]
        {
            AgentComposer.Section(WorkBudgetSections.Constraints, Constraints),
            AgentComposer.Section(WorkBudgetSections.ChapterPlan, ChapterPlan),
            AgentComposer.Section(WorkBudgetSections.ChangesSkeleton, ChangesSkeleton)
        }.Where(part => part.Length > 0));
}

public sealed record WorkBudgetSection(string Text, string Full)
{
    public bool Trimmed => Full.Length > Text.Length;
}

public sealed record WorkBudgetResult(AgentInjection Injection, int Tokens)
{
    public bool Blocked { get; init; }

    public WorkBudgetTier Tier { get; init; }

    public IReadOnlyDictionary<string, WorkBudgetSection> Sections { get; init; } =
        new Dictionary<string, WorkBudgetSection>(StringComparer.Ordinal);
}

public sealed record WorkBudgetSource
{
    public string Chapter { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public int Words { get; init; }

    public IReadOnlyList<string> Cast { get; init; } = [];

    public IReadOnlyList<string> Roster { get; init; } = [];

    public IReadOnlyDictionary<string, WorkLedgerState> Ledger { get; init; } =
        new Dictionary<string, WorkLedgerState>(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> Trail { get; init; } =
        new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, string> Names { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public WorkPackageDesign? Design { get; init; }

    public WorkPackageSlice? Slice { get; init; }

    public IReadOnlyDictionary<string, string> Plan { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public IReadOnlyList<WorkPackageRow> Blueprints { get; init; } = [];

    public WorkPackageRow? Volume { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public IReadOnlyDictionary<string, List<WorkPackageRow>> Elements { get; init; } =
        new Dictionary<string, List<WorkPackageRow>>(StringComparer.Ordinal);

    public string Memory { get; init; } = string.Empty;

    public string MemoryLean { get; init; } = string.Empty;

    public string MemoryDigest { get; init; } = string.Empty;

    public Func<WorkRecallTier, string>? Recall { get; init; }

    public string Prose { get; init; } = string.Empty;

    public bool DescriptiveOnDemand { get; init; }
}

public sealed class WorkBudget
{
    private readonly WorkSchemas _schemas;

    public WorkBudget(WorkSchemas schemas)
    {
        _schemas = schemas;
    }

    public AgentInjection Render(WorkBudgetSource source, WorkBudgetPlan plan)
    {
        return Fit(source, plan).Injection;
    }

    public WorkBudgetResult Fit(WorkBudgetSource source, WorkBudgetPlan plan)
    {
        WorkSchemaInjection labels = _schemas.Labels;

        WorkBudgetBaseline baseline = Baseline(source, labels);
        string task = Task(source, labels);
        string design = WorkBudgetDesign.Render(source, labels, false, false);

        string memoryFull = source.Recall?.Invoke(WorkRecallTier.Full) ?? source.Memory;
        WorkBudgetTier[] rungs =
        [
            WorkBudgetTier.Full,
            WorkBudgetTier.LeanMemory,
            WorkBudgetTier.DigestMemory,
            WorkBudgetTier.NoMemory,
            WorkBudgetTier.LeanDesign,
            WorkBudgetTier.TrimmedDesign
        ];

        foreach (WorkBudgetTier tier in rungs)
        {
            string memory = tier switch
            {
                WorkBudgetTier.Full => memoryFull,
                WorkBudgetTier.LeanMemory => source.Recall?.Invoke(WorkRecallTier.Lean) ?? source.MemoryLean,
                WorkBudgetTier.DigestMemory => source.Recall?.Invoke(WorkRecallTier.Digest) ?? source.MemoryDigest,
                _ => string.Empty
            };
            string shaped = tier switch
            {
                WorkBudgetTier.LeanDesign => WorkBudgetDesign.Render(source, labels, true, false),
                WorkBudgetTier.TrimmedDesign => WorkBudgetDesign.Render(source, labels, true, true),
                _ => design
            };

            if (memory.Length == 0 && (tier is WorkBudgetTier.LeanMemory or WorkBudgetTier.DigestMemory))
            {
                continue;
            }

            int used = WorkTokens.Estimate(baseline.Text, memory, shaped, task);

            if (!plan.Fits(used))
            {
                continue;
            }

            return new WorkBudgetResult(new AgentInjection(baseline.Text, memory, shaped, task), used)
            {
                Tier = tier,
                Sections = Sectioned(baseline, memory, shaped, task, memoryFull, design)
            };
        }

        int floor = WorkTokens.Estimate(baseline.Text, string.Empty, string.Empty, task);

        return new WorkBudgetResult(
            new AgentInjection(baseline.Text, string.Empty, string.Empty, task),
            floor)
        {
            Blocked = true,
            Tier = WorkBudgetTier.Blocked,
            Sections = Sectioned(baseline, string.Empty, string.Empty, task, memoryFull, design)
        };
    }

    private static IReadOnlyDictionary<string, WorkBudgetSection> Sectioned(
        WorkBudgetBaseline baseline,
        string memory,
        string design,
        string task,
        string memoryFull,
        string designFull)
    {
        return new Dictionary<string, WorkBudgetSection>(StringComparer.Ordinal)
        {
            [WorkBudgetSections.Constraints] = new(baseline.Constraints, baseline.Constraints),
            [WorkBudgetSections.ChapterPlan] = new(baseline.ChapterPlan, baseline.ChapterPlan),
            [WorkBudgetSections.ChangesSkeleton] = new(baseline.ChangesSkeleton, baseline.ChangesSkeleton),
            [WorkBudgetSections.Background] = new(design, designFull),
            [WorkBudgetSections.Memory] = new(memory, memoryFull),
            [WorkBudgetSections.Task] = new(task, task)
        };
    }

    private WorkBudgetBaseline Baseline(WorkBudgetSource source, WorkSchemaInjection labels)
    {
        StringBuilder constraints = new();

        constraints.AppendLine(labels.Ledger ?? string.Empty);

        if (!WorkBudgetLedger.Render(constraints, source, labels))
        {
            constraints.AppendLine(labels.LedgerEmpty ?? string.Empty);
        }

        Names(constraints, source, labels);

        Partitions(constraints, source, labels);
        Spec(constraints, source, labels);

        StringBuilder plan = new();

        Plan(plan, source, labels);
        Blueprint(plan, source, labels);

        StringBuilder skeleton = new();

        skeleton.AppendLine(labels.Skeleton ?? string.Empty);
        skeleton.AppendLine(Skeleton(source));

        return new WorkBudgetBaseline(
            constraints.ToString().TrimEnd(),
            plan.ToString().TrimEnd(),
            skeleton.ToString().TrimEnd());
    }

    private static void Names(StringBuilder body, WorkBudgetSource source, WorkSchemaInjection labels)
    {
        List<KeyValuePair<string, string>> cited =
        [
            .. source.Names
                .Where(pair => Citable(pair.Key))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
        ];

        if (cited.Count == 0)
        {
            return;
        }

        body.AppendLine(labels.Names ?? string.Empty);

        foreach ((string id, string name) in cited)
        {
            body.Append("- ");
            body.Append(name);
            body.Append('（');
            body.Append(id);
            body.AppendLine("）");
        }
    }

    private static bool Citable(string entryId)
    {
        int separator = entryId.LastIndexOf('-');

        return separator > 0 && WorkLedger.Citable.Contains(entryId[..separator]);
    }

    private static void Partitions(StringBuilder body, WorkBudgetSource source, WorkSchemaInjection labels)
    {
        body.AppendLine(labels.Partitions ?? string.Empty);

        foreach (WorkLedgerRow partition in WorkLedger.All)
        {
            body.Append('[');
            body.Append(partition.Key);
            body.Append("] ");
            body.Append(partition.Name);
            body.Append('：');

            if (WorkBudgetLedger.Rows(source, partition.Key).Count == 0)
            {
                body.AppendLine(labels.LedgerPartitionEmpty ?? string.Empty);

                continue;
            }

            body.AppendLine(string.Join(
                "、",
                partition.Fields.Select(field => field.Children.Count == 0
                    ? field.Key
                    : string.Concat(
                        field.Key,
                        "（",
                        string.Join("、", field.Children.Select(child => child.Key)),
                        "）"))));
        }
    }

    private static readonly string[] SpecFields = ["Theme"];

    private static void Spec(StringBuilder body, WorkBudgetSource source, WorkSchemaInjection labels)
    {
        if (Picked(source.Design?.Materials, "Genre") is { Length: > 0 } genre)
        {
            body.Append(labels.Genre ?? string.Empty);
            body.Append('：');
            body.AppendLine(Cut(genre));
        }

        List<string> spoken = [];

        foreach (string key in SpecFields)
        {
            if (Picked(source.Design?.Outline, key) is { Length: > 0 } value)
            {
                spoken.Add(string.Concat(key, "=", Cut(value)));
            }
        }

        if (spoken.Count == 0)
        {
            return;
        }

        body.Append(labels.Spec ?? string.Empty);
        body.Append('：');
        body.AppendLine(string.Join(" · ", spoken));
    }

    private static string Picked(IReadOnlyList<WorkPackageRow>? rows, string key)
    {
        foreach (WorkPackageRow row in rows ?? [])
        {
            if (row.Fields.TryGetValue(key, out string? value) && value.Length > 0)
            {
                return value;
            }
        }

        return string.Empty;
    }

    private static void Plan(StringBuilder body, WorkBudgetSource source, WorkSchemaInjection labels)
    {
        if (source.Plan.Count == 0)
        {
            return;
        }

        body.AppendLine(labels.Plan ?? string.Empty);

        foreach ((string key, string value) in source.Plan)
        {
            body.Append("- ");
            body.Append(key);
            body.Append('：');
            body.AppendLine(Cut(value));
        }
    }

    private static void Blueprint(StringBuilder body, WorkBudgetSource source, WorkSchemaInjection labels)
    {
        if (source.Blueprints.Count == 0)
        {
            return;
        }

        body.AppendLine(labels.Blueprint ?? string.Empty);

        foreach (WorkPackageRow row in source.Blueprints.Take(WorkLedgerThresholds.Blueprints))
        {
            WorkBudgetDesign.Append(body, row, WorkDomains.BlueprintKey, false);
        }
    }

    private static string Skeleton(WorkBudgetSource source)
    {
        StringBuilder body = new();

        body.Append('{');

        for (int index = 0; index < WorkLedger.All.Count; index++)
        {
            WorkLedgerRow partition = WorkLedger.All[index];

            body.Append('"');
            body.Append(partition.Key);
            body.Append("\":");

            if (partition.Single)
            {
                body.Append("{}");
            }
            else
            {
                body.Append('[');
                body.Append(string.Join(',', Prefilled(source, partition)));
                body.Append(']');
            }

            if (index < WorkLedger.All.Count - 1)
            {
                body.Append(',');
            }
        }

        body.Append('}');

        return body.ToString();
    }

    private static IEnumerable<string> Prefilled(WorkBudgetSource source, WorkLedgerRow partition)
    {
        if (WorkLedger.Anchor(partition.Key) is not { } anchor
            || WorkLedger.References(partition.Key).FirstOrDefault(field => field.Key == anchor)
                is not { ReferenceKey: { } target })
        {
            yield break;
        }

        IReadOnlyList<string> wanted = target switch
        {
            WorkDomains.CharacterKey => source.Slice?.Characters ?? [],
            WorkDomains.FactionKey => source.Slice?.Factions ?? [],
            WorkDomains.PlaceKey => source.Slice?.Places ?? [],
            WorkDomains.PlotKey => source.Slice?.Plots ?? [],
            _ => []
        };

        foreach (string entity in wanted.Take(WorkLedgerThresholds.SkeletonRows))
        {
            yield return string.Concat(
                "{\"",
                anchor,
                "\":\"",
                entity,
                "\"}");
        }
    }

    public static string Cut(string value)
    {
        return value.Length <= WorkLedgerThresholds.FieldCeiling ? value : value[..WorkLedgerThresholds.FieldCeiling];
    }

    private string Task(WorkBudgetSource source, WorkSchemaInjection labels)
    {
        StringBuilder body = new();

        body.AppendLine(labels.Task ?? string.Empty);

        body.Append(labels.TaskChapter ?? string.Empty);
        body.Append('：');
        body.Append(source.Title);
        body.Append('（');
        body.Append(source.Chapter);
        body.AppendLine("）");

        if (source.Cast.Count > 0)
        {
            body.Append(labels.TaskCast ?? string.Empty);
            body.Append('：');
            body.AppendLine(string.Join(
                "、",
                source.Cast.Select(id => source.Names.TryGetValue(id, out string? name) ? name : id)));
        }

        if (source.Slice is { } slice)
        {
            foreach (string plot in slice.Conflicts.Concat(slice.ForeshadowSetups).Concat(slice.ForeshadowPayoffs))
            {
                body.Append("- ");
                body.AppendLine(source.Names.TryGetValue(plot, out string? name) ? name : plot);
            }
        }

        if (source.Warnings.Count > 0)
        {
            body.AppendLine(labels.Warnings ?? string.Empty);

            foreach (string warning in source.Warnings.Take(WorkLedgerThresholds.RewriteIssues))
            {
                body.Append("- ");
                body.AppendLine(Cut(warning));
            }
        }

        if (source.Prose.Length > 0)
        {
            body.AppendLine(labels.TaskDeclare ?? string.Empty);
            body.AppendLine("<source>");
            body.AppendLine(source.Prose);
            body.AppendLine("</source>");
        }

        return body.ToString();
    }
}
