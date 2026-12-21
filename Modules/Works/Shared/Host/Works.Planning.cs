using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Dialogs;

namespace TY.Modules.Works;

public sealed record WorkPlanningResult(bool Confirmed, bool Planned, WorkScaleRecord? Record)
{
    public string Notice { get; init; } = string.Empty;

    public static WorkPlanningResult Cancelled { get; } = new(false, false, null);
}

public sealed record WorkPlanningConfirmed(string WorkId, bool Planned);

public sealed class WorkPlanning : IPlannerShape
{
    private readonly WorkScaleStore _scale;

    private readonly WorkStorage _storage;

    private readonly WorkEntries _entries;

    private readonly IPromptCatalog _prompts;

    private readonly IPlanner _planner;

    private readonly ILogger<WorkPlanning> _logger;

    public WorkPlanning(
        WorkScaleStore scale,
        WorkStorage storage,
        WorkEntries entries,
        IPromptCatalog prompts,
        IPlanner planner,
        ILogger<WorkPlanning> logger)
    {
        _scale = scale;
        _storage = storage;
        _entries = entries;
        _prompts = prompts;
        _planner = planner;
        _logger = logger;
    }

    public event Action<WorkPlanningConfirmed>? Confirmed;

    public WorkPlanningResult Ask(string workId, string? genreKey = null, int? totalChapters = null, int? totalVolumes = null)
    {
        WorkScaleRecord? stored = _scale.Read(workId);
        string chosen = genreKey ?? stored?.GenreKey ?? Genre(workId);
        int asked = totalChapters is > 0 and int given
            ? given
            : stored is { TotalChapters: > 0 } ? stored.TotalChapters : 0;

        PlannerRequest request = new(
            WorksPlanText.ScaleTitle,
            WorksPlanText.ScaleChapters,
            WorksPlanText.ScaleGenre)
        {
            Choices = [.. Choices()],
            ChoiceKey = chosen,
            Value = asked,
            Floor = WorkScaleTable.Chapters.Floor,
            Ceiling = WorkScaleTable.Chapters.Ceiling,
            PlanText = WorksPlanText.ScaleConfirmPlan,
            StepText = WorksPlanText.ScaleConfirmStep,
            InitialEdits = Kept(stored, totalVolumes)
        };

        WorkAllocationPlan frame = WorkScaleStore.Frame(stored);
        IReadOnlySet<int> occupied = _scale.Occupied(workId);
        int locked = occupied.Count == 0 ? 0 : occupied.Max();

        if (_planner.Ask(request, new PlanningShape(this, frame, locked)) is not { } answer)
        {
            _scale.Refuse(workId);

            _logger.LogInformation("规模规划被取消，作品 {WorkId} 记下拒绝", workId);

            return WorkPlanningResult.Cancelled;
        }

        if (Bounded(answer.ChoiceKey, answer.Value) is { Length: > 0 } outside)
        {
            _logger.LogWarning("规模规划的总章数缺失或越界，未保存：作品 {WorkId}", workId);

            return WorkPlanningResult.Cancelled with { Notice = outside };
        }

        WorkScalePlan plan = WorkScale.Plan(Asking(answer.ChoiceKey, answer.Value) with
        {
            Edited = Rows(answer.Edited),
            EditedPlots = Plots(answer.Edited),
            Frame = frame,
            LockedVolumes = locked
        }) with { Edits = new Dictionary<string, int>(answer.Edited, StringComparer.Ordinal) };

        if (!_scale.TrySave(workId, answer.ChoiceKey, plan, out WorkScaleRecord? record) || record is null)
        {
            return WorkPlanningResult.Cancelled with { Notice = WorksPlanText.StatusScaleConflict };
        }

        _logger.LogInformation(
            "规模表已确认：作品 {WorkId} 题材 {Genre} 共 {Chapters} 章 {Volumes} 卷，模式 {Mode}",
            workId,
            answer.ChoiceKey,
            plan.TotalChapters,
            plan.TotalVolumes,
            answer.Planned ? "计划" : "单步");

        Confirmed?.Invoke(new WorkPlanningConfirmed(workId, answer.Planned));

        return new WorkPlanningResult(true, answer.Planned, record);
    }

    private sealed record PlanningShape(WorkPlanning Owner, WorkAllocationPlan Frame, int Locked) : IPlannerShape
    {
        public PlannerShaped Shape(string choiceKey, int value, IReadOnlyDictionary<string, int> edited)
            => Owner.Shape(choiceKey, value, edited, Frame, Locked);
    }

    public PlannerShaped Shape(string choiceKey, int value, IReadOnlyDictionary<string, int> edited)
        => Shape(choiceKey, value, edited, WorkAllocationPlan.None, 0);

    private PlannerShaped Shape(string choiceKey, int value, IReadOnlyDictionary<string, int> edited, WorkAllocationPlan frame, int locked)
    {
        if (Bounded(choiceKey, value) is { Length: > 0 } outside)
        {
            return new PlannerShaped([], false) { Warning = outside };
        }

        WorkScalePlan plan = WorkScale.Plan(Asking(choiceKey, value) with
        {
            Edited = Rows(edited),
            EditedPlots = Plots(edited),
            Frame = frame,
            LockedVolumes = locked
        });

        List<PlannerGroup> groups =
        [
            new PlannerGroup(WorksPlanText.ScaleGroupFrame, [.. Framed(plan)]),
            new PlannerGroup(WorksPlanText.ScaleGroupEntities, [.. Entities(plan)])
        ];

        foreach (string stage in WorkAllocation.Stages)
        {
            if (Staged(plan, stage) is { Count: > 0 } rows)
            {
                groups.Add(new PlannerGroup(Stage(stage), rows));
            }
        }

        groups.Add(new PlannerGroup(WorksPlanText.ScaleGroupDerived, [.. Derived(plan)]));

        return new PlannerShaped(groups, plan.IsFeasible)
        {
            Warning = Warned(plan)
        };
    }

    private string Warned(WorkScalePlan plan)
    {
        if (plan.Gaps.FirstOrDefault(gap => gap.Assertion == 8) is { } mismatch)
        {
            int actual = plan.Plots.Where(row => row.Stage == mismatch.Stage && row.EventType != WorkPlotFields.VolumeMain).Sum(row => row.Value);
            return WorksPlanText.NoticeScaleBudget(Stage(mismatch.Stage), plan.StagePlots[mismatch.Stage], actual);
        }

        if (!plan.IsFeasible)
        {
            return WorksPlanText.NoticeScaleInfeasible(
                plan.Gaps.Count,
                plan.Gaps.Sum(gap => gap.Short));
        }

        return plan.LongWarned ? WorksPlanText.NoticeScaleVeryLong(plan.TotalChapters) : string.Empty;
    }

    private IEnumerable<PlannerRow> Framed(WorkScalePlan plan)
    {
        WorkScaleRow volumes = plan.Rows.First(row => row.Key == WorkScale.VolumesKey);

        yield return new PlannerRow(
            volumes.Key,
            WorksText.DomainVolume,
            plan.AskedVolumes ?? 0,
            0,
            volumes.Ceiling)
        {
            Summary = plan.AskedVolumes is null
                ? WorksPlanText.SummaryVolumesAutomatic(plan.TotalVolumes)
                : WorksPlanText.SummaryVolumesSpecified(plan.TotalVolumes)
        };
    }

    private IEnumerable<PlannerRow> Entities(WorkScalePlan plan)
    {
        foreach (string domainKey in WorkScale.Entities)
        {
            WorkScaleRow row = plan.Rows.First(candidate => candidate.Key == domainKey);

            yield return new PlannerRow(row.Key, Domain(domainKey), row.Value, row.Floor, row.Ceiling)
            {
                Summary = Ranged(row.Recommended, row.Floor, row.Ceiling)
            };
        }
    }

    private List<PlannerRow> Staged(WorkScalePlan plan, string stage)
    {
        List<PlannerRow> rows = [];
        WorkScalePlotRow[] staged = [.. plan.Plots.Where(candidate => candidate.Stage == stage)];

        if (staged.Length == 0)
        {
            return rows;
        }

        int counted = staged.Where(row => row.EventType != WorkPlotFields.VolumeMain).Sum(row => row.Value);

        int total = plan.StagePlots[stage];
        rows.Add(new PlannerRow(StageTotalKey(stage), WorksPlanText.ScaleStageTotal, total, total, total)
        {
            Locked = true,
            Summary = WorksPlanText.SummaryScaleStage(counted, plan.StageChapters.GetValueOrDefault(stage))
        });

        foreach (WorkScalePlotRow row in staged)
        {
            bool locked = row.EventType == WorkPlotFields.VolumeMain;

            rows.Add(new PlannerRow(
                WorkScale.Keyed(row.Stage, row.EventType),
                EventType(row.EventType),
                row.Value,
                row.Floor,
                row.Ceiling)
            {
                Locked = locked,
                Summary = locked
                    ? string.Empty
                    : Ranged(row.Recommended, row.Floor, row.Ceiling)
            });
        }

        return rows;
    }

    private IEnumerable<PlannerRow> Derived(WorkScalePlan plan)
    {
        WorkScaleRow outline = plan.Rows.First(candidate => candidate.Key == WorkDomains.OutlineKey);

        yield return new PlannerRow(outline.Key, Domain(outline.Key), outline.Value, outline.Floor, outline.Ceiling)
        {
            Locked = true
        };

        foreach (string domainKey in new[] { WorkDomains.ChapterKey, WorkDomains.BlueprintKey })
        {
            yield return new PlannerRow(
                domainKey,
                Domain(domainKey),
                plan.TotalChapters,
                WorkScaleTable.Chapters.Floor,
                WorkScaleTable.Chapters.Ceiling)
            {
                Primary = true
            };
        }
    }

    private static string Bounded(string genreKey, int chapters)
    {
        if (!Genres().Any(genre => genre.Key == genreKey))
        {
            return WorksPlanText.NoticeScaleGenreMissing;
        }

        WorkScaleChapters bounds = WorkScaleTable.Chapters;

        if (chapters <= 0)
        {
            return WorksPlanText.NoticeScaleChaptersMissing;
        }

        return chapters < bounds.Floor || chapters > bounds.Ceiling
            ? WorksPlanText.NoticeScaleChaptersRange(bounds.Floor, bounds.Ceiling)
            : string.Empty;
    }

    private Dictionary<string, int> Kept(WorkScaleRecord? stored, int? totalVolumes)
    {
        Dictionary<string, int> kept = new(StringComparer.Ordinal)
        {
            [WorkScale.VolumesKey] = totalVolumes ?? stored?.AskedVolumes ?? 0
        };

        if (stored?.Edits is { } edits)
        {
            foreach ((string key, int value) in edits)
            {
                if (key != WorkScale.VolumesKey
                    && (!key.Contains('.', StringComparison.Ordinal) || stored.PlotsVersion == WorkScale.PlotsVersion))
                {
                    kept[key] = value;
                }
            }

            return kept;
        }

        if (stored is not { IsPlanned: true, TotalChapters: > 0 })
        {
            return kept;
        }

        WorkScalePlan bare = WorkScale.Plan(Asking(stored.GenreKey, stored.TotalChapters) with
        {
            AskedVolumes = stored.AskedVolumes,
            Frame = WorkScaleStore.Frame(stored)
        });

        foreach (WorkScaleValue row in stored.Rows)
        {
            if (WorkScale.Entities.Contains(row.Key, StringComparer.Ordinal)
                && bare.Rows.FirstOrDefault(candidate => candidate.Key == row.Key) is { } fresh
                && fresh.Value != row.Value)
            {
                kept[row.Key] = row.Value;
            }
        }

        foreach (WorkScalePlotValue row in stored.PlotsVersion == WorkScale.PlotsVersion ? stored.Plots : [])
        {
            if (row.EventType != WorkPlotFields.VolumeMain
                && bare.Plots.FirstOrDefault(candidate =>
                    candidate.Stage == row.Stage && candidate.EventType == row.EventType) is { } fresh
                && fresh.Value != row.Value)
            {
                kept[WorkScale.Keyed(row.Stage, row.EventType)] = row.Value;
            }
        }

        return kept;
    }

    private WorkScaleAsk Asking(string? genreKey, int chapters)
    {
        return new WorkScaleAsk
        {
            GenreKey = genreKey,
            TotalChapters = chapters,
            WordsPerChapter = _prompts.TargetWords(WorkDomains.ManuscriptKey)
        };
    }

    private string Genre(string workId)
    {
        foreach (WorkIndexEntry entry in _storage.Entries(workId, WorkDomains.MaterialKey))
        {
            if (_entries.Read(workId, WorkDomains.MaterialKey, entry.Id)
                .TryGetValue(WorkEntries.MaterialGenreField, out System.Text.Json.JsonElement value)
                && value.ValueKind == System.Text.Json.JsonValueKind.String
                && value.GetString() is { Length: > 0 } genre)
            {
                return genre;
            }
        }

        return string.Empty;
    }

    private static IEnumerable<PlannerChoice> Choices()
    {
        foreach (WorkFieldChoice choice in Genres())
        {
            yield return new PlannerChoice(choice.Key, choice.Name);
        }
    }

    private static IReadOnlyList<WorkFieldChoice> Genres()
    {
        return WorkFields.Find(WorkDomains.MaterialKey, WorkEntries.MaterialGenreField)?.Choices ?? [];
    }

    private static IReadOnlyDictionary<string, int> Rows(IReadOnlyDictionary<string, int> edited)
    {
        Dictionary<string, int> rows = new(StringComparer.Ordinal);

        foreach ((string key, int value) in edited.Where(pair => !pair.Key.Contains('.', StringComparison.Ordinal)))
        {
            rows[key] = value;
        }

        return rows;
    }

    private static IReadOnlyDictionary<string, int> Plots(IReadOnlyDictionary<string, int> edited)
    {
        Dictionary<string, int> plots = new(StringComparer.Ordinal);

        foreach ((string key, int value) in edited.Where(pair => pair.Key.Contains('.', StringComparison.Ordinal)))
        {
            plots[key] = value;
        }

        return plots;
    }

    public static string StageTotalKey(string stage)
    {
        return string.Concat(stage, "Total");
    }

    private static string Ranged(int recommended, int floor, int ceiling)
    {
        return WorksPlanText.SummaryScaleRange(recommended, floor, ceiling);
    }

    private static string Domain(string domainKey)
    {
        return WorkDomains.Find(domainKey)?.Name ?? domainKey;
    }

    private static string Stage(string stage)
    {
        return WorkCategories.Find(WorkDomains.PlotKey, stage)?.Name ?? stage;
    }

    private static string EventType(string eventType)
    {
        return WorkPlotFields.EventTypes
            .FirstOrDefault(choice => choice.Key == eventType)?.Name ?? eventType;
    }
}
