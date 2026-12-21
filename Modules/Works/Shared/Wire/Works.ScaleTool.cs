using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkScaleTool : AgentTool
{
    public const string ToolName = "PlanScale";

    private readonly WorkPlanning _planning;

    private readonly ILogger<WorkScaleTool> _logger;

    public WorkScaleTool(WorkPlanning planning, ILogger<WorkScaleTool> logger)
    {
        _planning = planning;
        _logger = logger;
    }

    public override string Name => ToolName;

    public override string Description => WorksText.ToolScaleDescription;

    public override bool IsReadOnly => false;

    public override bool AsksApproval => false;

    protected override AgentToolSchema Describe()
    {
        return AgentToolSchema.Build(schema => schema
            .Choice(
                WorkAnalysisFields.GenreField,
                [.. WorkFields.Find(WorkDomains.MaterialKey, WorkEntries.MaterialGenreField)!
                    .Choices.Select(choice => choice.Key)],
                WorksText.ToolScaleGenreArgument,
                false)
            .Text(WorkArguments.TotalChapters, WorksText.ToolScaleChaptersArgument, false)
            .Text(WorkArguments.TotalVolumes, WorksText.ToolScaleVolumesArgument, false));
    }

    public override string Preview(JsonElement arguments)
    {
        return WorksText.PreviewPlanScale;
    }

    public override async ValueTask<object?> InvokeAsync(AgentToolCall call, CancellationToken token)
    {
        string? genreKey = Optional(call.Arguments, WorkAnalysisFields.GenreField);
        int? chapters = Whole(Optional(call.Arguments, WorkArguments.TotalChapters));

        int? volumes = Whole(Optional(call.Arguments, WorkArguments.TotalVolumes));
        WorkPlanningResult settled = await Task.Run(
            () => _planning.Ask(call.WorkId, genreKey, chapters, volumes),
            token);

        if (!settled.Confirmed || settled.Record is null)
        {
            _logger.LogInformation("作品 {WorkId} 的规模规划没有确认，按单步模式继续", call.WorkId);

            return settled.Notice.Length > 0 ? settled.Notice : WorksPlanText.StatusScaleCancelled;
        }

        string summary = WorksPlanText.SummaryScaleSettled(
            Genre(settled.Record.GenreKey),
            settled.Record.TotalChapters,
            settled.Record.TotalVolumes);

        return new AgentToolReply(string.Concat(
            summary,
            settled.Planned ? WorksPlanText.DirectiveScalePlanned : WorksPlanText.DirectiveScaleStepped))
        {
            ModeKey = settled.Planned ? GenerationModes.Plan : GenerationModes.Step
        };
    }

    private static string Genre(string genreKey)
    {
        return WorkFields.Find(WorkDomains.MaterialKey, WorkEntries.MaterialGenreField)?.Choices
            .FirstOrDefault(choice => choice.Key == genreKey)?.Name ?? genreKey;
    }

    private static int? Whole(string? text)
    {
        return text is { Length: > 0 }
            && int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            && value > 0
                ? value
                : null;
    }
}
