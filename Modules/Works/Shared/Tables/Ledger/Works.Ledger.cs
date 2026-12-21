using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;

namespace TY.Modules.Works;

public enum WorkLedgerMerge
{
    Accumulate,
    Replace,
    Mixed
}

public enum WorkLedgerImportance
{
    Normal,
    Important,
    Critical
}

public enum WorkLedgerFieldKind
{
    Text,
    Number,
    Choice,
    Reference,
    Table
}

public sealed record WorkLedgerField(string Key, WorkLedgerFieldKind Kind)
{
    public bool Required { get; init; }

    public bool Multiple { get; init; }

    public string? ReferenceKey { get; init; }

    public bool Appendable { get; init; }

    public string? NameKey { get; init; }

    public bool Momentary { get; init; }

    public IReadOnlyList<string> Values { get; init; } = [];

    public IReadOnlyList<string> Closing { get; init; } = [];

    public IReadOnlyList<string> Final { get; init; } = [];

    public IReadOnlyList<WorkLedgerField> Children { get; init; } = [];
}

public sealed record WorkLedgerRow(
    string Key,
    string Name,
    WorkLedgerMerge Merge,
    IReadOnlyList<WorkLedgerField> Fields)
{
    public bool Single { get; init; }
}

public sealed record WorkLedgerEntityRow(string Kind, string Name)
{
    public string? DomainKey { get; init; }

    public bool Drafted => DomainKey is { Length: > 0 };
}

public static class WorkLedger
{
    public const string CharacterStatesKey = "CharacterStates";

    public const string CharacterPlacesKey = "CharacterPlaces";

    public const string ConflictsKey = "Conflicts";

    public const string ForeshadowingsKey = "Foreshadowings";

    public const string PlotPointsKey = "PlotPoints";

    public const string PlaceStatesKey = "PlaceStates";

    public const string FactionStatesKey = "FactionStates";

    public const string TimelineKey = "Timeline";

    public const string PropsKey = "Props";

    public const string SecretsKey = "Secrets";

    public const string PledgesKey = "Pledges";

    public const string DeadlinesKey = "Deadlines";

    public const string PropKind = "Prop";

    public const string SecretKind = "Secret";

    public const string PledgeKind = "Pledge";

    public const string DeadlineKind = "Deadline";

    public const string DraftCharacterKind = "DraftCharacter";

    public const string DraftFactionKind = "DraftFaction";

    public const string DraftPlaceKind = "DraftPlace";

    public const string NameField = "Name";

    public const string ToNameField = "ToName";

    public const string ImportanceField = "Importance";

    public const string CausedByField = "CausedBy";

    public const string KeyEventField = "KeyEvent";

    public const string OverdueField = "Overdue";

    public const string DueField = "DueChapter";

    public const string CharacterField = "Character";

    public const string FromField = "From";

    public const string ToField = "To";

    public const string RelationsField = "Relations";

    public const string TargetField = "Target";

    public const string TrustDeltaField = "TrustDelta";

    public const string GainedAbilitiesField = "GainedAbilities";

    public const string LostAbilitiesField = "LostAbilities";

    public const string LevelField = "Level";

    public const string KnowersField = "Knowers";

    public const string ActionField = "Action";

    public const string Setup = "Setup";

    public const string Reveal = "Reveal";

    public const string Clear = "Clear";

    public const string Late = "Late";

    public static IReadOnlyList<WorkLedgerField> Fixed { get; } =
    [
        Choice(ImportanceField, [.. Enum.GetNames<WorkLedgerImportance>()]),
        Moment(CausedByField),
        Moment(KeyEventField)
    ];

    public static IReadOnlyList<WorkLedgerEntityRow> Entities { get; } =
    [
        new WorkLedgerEntityRow(PropKind, WorksLedgerText.LedgerEntityProp),
        new WorkLedgerEntityRow(SecretKind, WorksLedgerText.LedgerEntitySecret),
        new WorkLedgerEntityRow(PledgeKind, WorksLedgerText.LedgerEntityPledge),
        new WorkLedgerEntityRow(DeadlineKind, WorksLedgerText.LedgerEntityDeadline),
        new WorkLedgerEntityRow(DraftCharacterKind, WorksLedgerText.LedgerEntityDraftCharacter)
        {
            DomainKey = WorkDomains.CharacterKey
        },
        new WorkLedgerEntityRow(DraftFactionKind, WorksLedgerText.LedgerEntityDraftFaction)
        {
            DomainKey = WorkDomains.FactionKey
        },
        new WorkLedgerEntityRow(DraftPlaceKind, WorksLedgerText.LedgerEntityDraftPlace)
        {
            DomainKey = WorkDomains.PlaceKey
        }
    ];

    public static IReadOnlyList<WorkLedgerRow> All { get; } =
    [
        Row(
            CharacterStatesKey,
            WorksLedgerText.LedgerCharacterStates,
            WorkLedgerMerge.Accumulate,
            Reference(
                CharacterField,
                WorkDomains.CharacterKey,
                true,
                appendable: true,
                nameKey: NameField),
            Text(NameField),
            Text(LevelField),
            Text(GainedAbilitiesField, multiple: true),
            Text(LostAbilitiesField, multiple: true),
            Table(
                RelationsField,
                Reference(TargetField, WorkDomains.CharacterKey, true),
                Text("Relation"),
                Number(TrustDeltaField),
                Text("Phase")),
            Text("Mood")),

        Row(
            CharacterPlacesKey,
            WorksLedgerText.LedgerCharacterPlaces,
            WorkLedgerMerge.Accumulate,
            Reference(CharacterField, WorkDomains.CharacterKey, true),
            Reference(FromField, WorkDomains.PlaceKey),
            Reference(
                ToField,
                WorkDomains.PlaceKey,
                true,
                appendable: true,
                nameKey: ToNameField),
            Text(ToNameField)),

        Row(
            ConflictsKey,
            WorksLedgerText.LedgerConflicts,
            WorkLedgerMerge.Mixed,
            Reference("Conflict", WorkDomains.PlotKey, true),
            Choice("Status", ["Pending", "Active", "Climax", "Resolved"], ["Resolved"]),
            Moment("Event")),

        Row(
            ForeshadowingsKey,
            WorksLedgerText.LedgerForeshadowings,
            WorkLedgerMerge.Mixed,
            Reference("Foreshadow", WorkDomains.PlotKey, true),
            Choice(ActionField, [Setup, Reveal], [Reveal]),
            Number(DueField),
            Choice(OverdueField, [Clear, Late])),

        Row(
            PlotPointsKey,
            WorksLedgerText.LedgerPlotPoints,
            WorkLedgerMerge.Accumulate,
            Reference("Plot", WorkDomains.PlotKey),
            Text("Keywords", multiple: true),
            Text("Context"),
            Reference("Characters", WorkDomains.CharacterKey, multiple: true),
            Text("Storyline")),

        Row(
            PlaceStatesKey,
            WorksLedgerText.LedgerPlaceStates,
            WorkLedgerMerge.Replace,
            Reference(
                "Place",
                WorkDomains.PlaceKey,
                true,
                appendable: true,
                nameKey: NameField),
            Text(NameField),
            Text("Status"),
            Moment("Event")),

        Row(
            FactionStatesKey,
            WorksLedgerText.LedgerFactionStates,
            WorkLedgerMerge.Replace,
            Reference(
                "Faction",
                WorkDomains.FactionKey,
                true,
                appendable: true,
                nameKey: NameField),
            Text(NameField),
            Text("Status"),
            Moment("Event")),

        Single(
            TimelineKey,
            WorksLedgerText.LedgerTimeline,
            WorkLedgerMerge.Accumulate,
            Text("Period"),
            Text("Elapsed")),

        Row(
            PropsKey,
            WorksLedgerText.LedgerProps,
            WorkLedgerMerge.Mixed,
            Reference("Prop", PropKind, true, appendable: true, nameKey: NameField),
            Text(NameField),
            Reference(FromField, WorkDomains.CharacterKey),
            Reference(ToField, WorkDomains.CharacterKey),
            Text("Status")),

        Row(
            SecretsKey,
            WorksLedgerText.LedgerSecrets,
            WorkLedgerMerge.Accumulate,
            Reference("Secret", SecretKind, true, appendable: true, nameKey: NameField),
            Text(NameField),
            Reference(KnowersField, WorkDomains.CharacterKey, multiple: true),
            Moment("Method"),
            Choice("Status", ["Hidden", "Revealed"], final: ["Revealed"])),

        Row(
            PledgesKey,
            WorksLedgerText.LedgerPledges,
            WorkLedgerMerge.Mixed,
            Reference("Pledge", PledgeKind, true, appendable: true, nameKey: NameField),
            Text(NameField),
            Reference("Parties", WorkDomains.CharacterKey, multiple: true),
            Choice("Status", ["Active", "Fulfilled", "Broken"], ["Fulfilled"], ["Fulfilled", "Broken"]),
            Text("Condition"),
            Text("Consequence"),
            Number(DueField),
            Choice(OverdueField, [Clear, Late])),

        Row(
            DeadlinesKey,
            WorksLedgerText.LedgerDeadlines,
            WorkLedgerMerge.Mixed,
            Reference("Deadline", DeadlineKind, true, appendable: true, nameKey: NameField),
            Text(NameField),
            Reference("Parties", WorkDomains.CharacterKey, multiple: true),
            Choice("Status", ["Active", "Met", "Missed"], ["Met"], ["Met", "Missed"]),
            Text("Due"),
            Number(DueField),
            Text("Trigger"),
            Text("Consequence"),
            Choice(OverdueField, [Clear, Late]))
    ];

    public static IReadOnlyList<string> Keys { get; } = [.. All.Select(row => row.Key)];

    public static IReadOnlyList<string> EntityKinds { get; } = [.. Entities.Select(row => row.Kind)];

    public static IReadOnlySet<string> Citable { get; } = Cited();

    private static IReadOnlySet<string> Cited()
    {
        HashSet<string> cited = new(StringComparer.Ordinal);

        foreach (WorkLedgerRow partition in All)
        {
            foreach (WorkLedgerField field in WorkLedgerShape.Of(partition).References)
            {
                if (field.ReferenceKey is { Length: > 0 } key)
                {
                    cited.Add(key);
                }
            }
        }

        foreach (WorkLedgerEntityRow row in Entities)
        {
            cited.Add(row.Kind);

            if (row.DomainKey is { Length: > 0 } domainKey)
            {
                cited.Add(domainKey);
            }
        }

        return cited;
    }

    private static readonly FrozenDictionary<string, WorkLedgerRow> Rows =
        All.ToFrozenDictionary(row => row.Key, StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, WorkLedgerEntityRow> Kinds =
        Entities.ToFrozenDictionary(row => row.Kind, StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> Drafts =
        Entities
            .Where(row => row.Drafted)
            .ToFrozenDictionary(row => row.DomainKey!, row => row.Kind, StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, WorkLedgerShape> Shapes =
        All.ToFrozenDictionary(row => row.Key, WorkLedgerShape.Of, StringComparer.Ordinal);

    public static WorkLedgerRow? Find(string? key)
    {
        return key is not null && Rows.TryGetValue(key, out WorkLedgerRow? row) ? row : null;
    }

    public static WorkLedgerEntityRow? Entity(string? kind)
    {
        return kind is not null && Kinds.TryGetValue(kind, out WorkLedgerEntityRow? row) ? row : null;
    }

    public static bool Declares(string? key)
    {
        return key is not null && Rows.ContainsKey(key);
    }

    public static bool IsRegistry(string? referenceKey)
    {
        return referenceKey is not null && Kinds.ContainsKey(referenceKey);
    }

    public static bool IsDrafted(string? kind)
    {
        return Entity(kind) is { Drafted: true };
    }

    public static string? Draft(string? domainKey)
    {
        return domainKey is not null && Drafts.TryGetValue(domainKey, out string? kind) ? kind : null;
    }

    public static string? Designed(string? kind)
    {
        return Entity(kind)?.DomainKey;
    }

    public static string? Storing(string? referenceKey)
    {
        return IsRegistry(referenceKey) ? referenceKey : Draft(referenceKey);
    }

    public static IReadOnlyList<WorkLedgerField> References(string partitionKey)
    {
        return Shape(partitionKey)?.References ?? [];
    }

    public static string? Anchor(string partitionKey)
    {
        return Shape(partitionKey)?.Anchor;
    }

    public static WorkLedgerField? Ladder(string partitionKey)
    {
        return Shape(partitionKey)?.Ladder;
    }

    public static IReadOnlyList<WorkLedgerField> Plain(string partitionKey)
    {
        return Shape(partitionKey)?.Plain ?? [];
    }

    private static WorkLedgerShape? Shape(string partitionKey)
    {
        return Shapes.TryGetValue(partitionKey, out WorkLedgerShape? shape) ? shape : null;
    }

    private static WorkLedgerRow Row(
        string key,
        string name,
        WorkLedgerMerge merge,
        params WorkLedgerField[] fields)
    {
        return new WorkLedgerRow(key, name, merge, [.. fields, .. Fixed]);
    }

    private static WorkLedgerRow Single(
        string key,
        string name,
        WorkLedgerMerge merge,
        params WorkLedgerField[] fields)
    {
        return Row(key, name, merge, fields) with { Single = true };
    }

    private static WorkLedgerField Text(string key, bool required = false, bool multiple = false)
    {
        return new WorkLedgerField(key, WorkLedgerFieldKind.Text)
        {
            Required = required,
            Multiple = multiple
        };
    }

    private static WorkLedgerField Number(string key)
    {
        return new WorkLedgerField(key, WorkLedgerFieldKind.Number);
    }

    private static WorkLedgerField Moment(string key)
    {
        return Text(key) with { Momentary = true };
    }

    private static WorkLedgerField Choice(
        string key,
        IReadOnlyList<string> values,
        IReadOnlyList<string>? closing = null,
        IReadOnlyList<string>? final = null)
    {
        return new WorkLedgerField(key, WorkLedgerFieldKind.Choice)
        {
            Values = values,
            Closing = closing ?? [],
            Final = final ?? closing ?? []
        };
    }

    private static WorkLedgerField Reference(
        string key,
        string referenceKey,
        bool required = false,
        bool multiple = false,
        bool appendable = false,
        string? nameKey = null)
    {
        return new WorkLedgerField(key, WorkLedgerFieldKind.Reference)
        {
            Required = required,
            Multiple = multiple,
            ReferenceKey = referenceKey,
            Appendable = appendable,
            NameKey = nameKey
        };
    }

    private static WorkLedgerField Table(string key, params WorkLedgerField[] children)
    {
        return new WorkLedgerField(key, WorkLedgerFieldKind.Table) { Children = children };
    }

    private sealed class WorkLedgerShape
    {
        private WorkLedgerShape(
            IReadOnlyList<WorkLedgerField> references,
            string? anchor,
            WorkLedgerField? ladder,
            IReadOnlyList<WorkLedgerField> plain)
        {
            References = references;
            Anchor = anchor;
            Ladder = ladder;
            Plain = plain;
        }

        public IReadOnlyList<WorkLedgerField> References { get; }

        public string? Anchor { get; }

        public WorkLedgerField? Ladder { get; }

        public IReadOnlyList<WorkLedgerField> Plain { get; }

        public static WorkLedgerShape Of(WorkLedgerRow row)
        {
            List<WorkLedgerField> references = [];
            List<WorkLedgerField> plain = [];
            string? anchor = null;
            WorkLedgerField? ladder = null;

            foreach (WorkLedgerField field in row.Fields)
            {
                if (field.Kind == WorkLedgerFieldKind.Reference)
                {
                    references.Add(field);

                    if (anchor is null && field is { Required: true, Multiple: false })
                    {
                        anchor = field.Key;
                    }
                }

                if (field.Kind is WorkLedgerFieldKind.Text or WorkLedgerFieldKind.Choice)
                {
                    plain.Add(field);
                }

                if (ladder is null
                    && field.Kind == WorkLedgerFieldKind.Choice
                    && field.Key != ImportanceField)
                {
                    ladder = field;
                }

                foreach (WorkLedgerField child in field.Children)
                {
                    if (child.Kind == WorkLedgerFieldKind.Reference)
                    {
                        references.Add(child);
                    }
                }
            }

            return new WorkLedgerShape(references, anchor, ladder, plain);
        }
    }
}
