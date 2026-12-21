using System;
using System.Collections.Generic;
using System.Linq;
using System.Resources;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Text;

namespace TY.Modules.Works;

public static class WorkFeedback
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Modules.Works.Resources.WorksFeedbackText");

    public static IReadOnlyDictionary<GenerationCause, string> Rows { get; } =
        Enum.GetValues<GenerationCause>().ToDictionary(cause => cause, cause => "Status" + cause);

    public static string Title => Manager.Text("StatusTitle");

    public static string Body(GenerationDiagnostic diagnostic)
    {
        string key = Rows.TryGetValue(diagnostic.Cause, out string? known) ? known : Rows[GenerationCause.Unknown];

        if (diagnostic is { Cause: GenerationCause.RequestTimeout, Limit: > 0 })
        {
            key = "StatusRequestTimeoutTimed";
        }

        if (diagnostic is { Cause: GenerationCause.ModelUnavailable, Tool.Length: > 0 })
        {
            key = "StatusDomainModelUnavailable";
        }

        string tool = Named(diagnostic.Tool);
        string body = Manager.Format(key, diagnostic.Count, diagnostic.Limit, tool);

        return diagnostic.Detail.Length > 0
            ? string.Concat(body, Environment.NewLine, diagnostic.Detail)
            : body;
    }

    private static string Named(string tool)
    {
        return WorkDomains.Find(tool)?.Name ?? tool switch
        {
            GenerationTools.Read => WorksText.ToolReadName,
            GenerationTools.List => WorksText.ToolListName,
            GenerationTools.Search => WorksText.ToolSearchName,
            GenerationTools.Brief => WorksText.ToolBriefName,
            GenerationTools.Compose => WorksText.ToolComposeName,
            GenerationTools.Submit => WorksText.ToolSubmitName,
            WebTools.Search => WorksText.ToolWebSearchName,
            WebTools.Fetch => WorksText.ToolWebFetchName,
            WorkLocateTool.ToolName => WorksText.ToolLocateName,
            WorkFetchTool.ToolName => WorksText.ToolFetchName,
            WorkRemoveTool.ToolName => WorksText.ToolDeleteName,
            "" => Manager.Text("StatusOperation"),
            _ => tool
        };
    }

    public static string ForModel(GenerationDiagnostic diagnostic)
    {
        return string.Concat(Body(diagnostic), "\n", Manager.Text("StatusModelInstruction"));
    }

    public static string Closing(GenerationDiagnostic diagnostic)
    {
        return string.Concat(ForModel(diagnostic), "\n", Manager.Text("StatusClosingInstruction"));
    }

    public static string SearchModelUnavailable => Manager.Text("StatusSearchModelUnavailable");

    public static string SearchEncodingUnavailable => Manager.Text("StatusSearchEncodingUnavailable");

    public static string Retrying => Manager.Text("StatusRetrying");
}
