using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(WorkSchemaFile))]
internal sealed partial class WorkSchemaJson : JsonSerializerContext
{
}

internal sealed record WorkSchemaFile
{
    public int Version { get; init; }

    public WorkSchemaArguments? Arguments { get; init; }

    public string? Category { get; init; }

    public string? Title { get; init; }

    public WorkSchemaInstructions? Instructions { get; init; }

    public WorkSchemaInjection? Injection { get; init; }

    public WorkSchemaNotices? Notices { get; init; }

    public WorkSchemaRewrite? Rewrite { get; init; }

    public string? Closing { get; init; }

    public WorkSchemaCompaction? Compaction { get; init; }

    public Dictionary<string, string>? Domains { get; init; }

    public Dictionary<string, string>? Fields { get; init; }
}

public sealed record WorkSchemaCompaction
{
    public string? Template { get; init; }

    public string? Fields { get; init; }

    public string? Ledger { get; init; }

    public string? Fallback { get; init; }

    public Dictionary<string, string>? Domains { get; init; }
}

public sealed record WorkSchemaNotices
{
    public string? StructureConflict { get; init; }

    public string? ScaleRequired { get; init; }

    public string? ProseExists { get; init; }

    public string? ChapterGap { get; init; }

    public string? PackageMissing { get; init; }

    public string? PackageStale { get; init; }

    public string? LedgerPending { get; init; }

    public string? BudgetExceeded { get; init; }

    public string? UpstreamMissing { get; init; }

    public string? CountMissing { get; init; }

    public string? SizeMissing { get; init; }

    public string? SourceMissing { get; init; }

    public string? RangeMissing { get; init; }

    public string? PolishScopeMissing { get; init; }

    public string? ProseMissing { get; init; }

    public string? PolishRangeMissing { get; init; }

    public string? PolishNone { get; init; }

    public string? PolishRunning { get; init; }

    public string? PolishRejected { get; init; }

    public string? PolishDone { get; init; }

    public string? SealBlocked { get; init; }

    public string? VolumesFull { get; init; }

    public string? SlotsFull { get; init; }

    public string? BlueprintsCovered { get; init; }

    public string? ScopeFull { get; init; }

    public string? OutlineEnded { get; init; }

    public string? ChapterMissing { get; init; }
}

public sealed record WorkSchemaRewrite
{
    public string? Preamble { get; init; }

    public string? Issues { get; init; }

    public string? Baseline { get; init; }

    public string? Contract { get; init; }

    public string? ChangesOnly { get; init; }

    public string? Whole { get; init; }

    public string? Refill { get; init; }

    public string? Reshape { get; init; }

    public string? Reslot { get; init; }

    public string? PolishPreamble { get; init; }

    public string? PolishContract { get; init; }
}

public sealed record WorkSchemaInjection
{
    public string? Ledger { get; init; }

    public string? LedgerEmpty { get; init; }

    public string? LedgerPartitionEmpty { get; init; }

    public string? LedgerLatest { get; init; }

    public string? LedgerRecent { get; init; }

    public string? Partitions { get; init; }

    public string? Plan { get; init; }

    public string? Blueprint { get; init; }

    public string? Spec { get; init; }

    public string? Genre { get; init; }

    public string? AnalysisSource { get; init; }

    public string? AnalysisAttachment { get; init; }

    public string? AnalysisSourceTruncated { get; init; }

    public string? AnalysisScopeSample { get; init; }

    public string? AnalysisScopeNone { get; init; }

    public string? Standalone { get; init; }

    public string? Outline { get; init; }

    public string? VolumeDesign { get; init; }

    public string? Material { get; init; }

    public string? Warnings { get; init; }

    public string? Continue { get; init; }

    public string? Names { get; init; }

    public string? Skeleton { get; init; }

    public string? Design { get; init; }

    public string? DesignReadable { get; init; }

    public string? DesignEmpty { get; init; }

    public string? Task { get; init; }

    public string? TaskChapter { get; init; }

    public string? TaskCast { get; init; }

    public string? TaskWords { get; init; }

    public string? TaskDeclare { get; init; }

    public string? Memory { get; init; }

    public string? MemorySummaries { get; init; }

    public string? MemoryMilestones { get; init; }

    public string? MemoryHighlights { get; init; }

    public string? MemoryArchives { get; init; }

    public string? MemoryRecall { get; init; }

    public string? MemoryFirstSight { get; init; }

    public string? Trimmed { get; init; }

    public string? PolishTask { get; init; }

    public string? PolishWords { get; init; }

    public string? PolishTarget { get; init; }

    public string? PolishKeep { get; init; }

    public string? PolishSource { get; init; }
}

internal sealed record WorkSchemaArguments
{
    public string? Query { get; init; }

    public string? ScopeId { get; init; }

    public string? ManuscriptScopeId { get; init; }

    public string? EntryId { get; init; }

    public string? Entries { get; init; }

    public string? EditEntryId { get; init; }

    public string? EditEntries { get; init; }

    public string? Index { get; init; }

    public string? Count { get; init; }

    public string? Proceed { get; init; }

    public string? Final { get; init; }

    public string? TotalChapters { get; init; }

    public string? TotalVolumes { get; init; }
}

public sealed record WorkSchemaInstructions
{
    public string? Preamble { get; init; }

    public string? Fields { get; init; }

    public string? Output { get; init; }

    public string? Skeleton { get; init; }

    public string? Category { get; init; }

    public string? Batch { get; init; }

    public string? Boundary { get; init; }

    public string? Downstream { get; init; }

    public string? Upstream { get; init; }

    public string? References { get; init; }

    public string? Prerequisite { get; init; }

    public string? Structure { get; init; }

    public string? Slots { get; init; }

    public string? Seam { get; init; }

    public string? Text { get; init; }

    public string? Protocol { get; init; }

    public string? Importance { get; init; }

    public string? Naming { get; init; }

    public string? Appending { get; init; }

    public string? Polish { get; init; }

    public string? Readers { get; init; }

    public string? Editing { get; init; }

    public string? Blanks { get; init; }

    public string? Lagging { get; init; }

    public string? Uncovered { get; init; }
}
