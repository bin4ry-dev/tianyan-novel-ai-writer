using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Microsoft.Extensions.Logging;

namespace TY.Framework.UI.Dialogs;

public sealed record PlannerChoice(string Key, string Name);

public sealed record PlannerRow(string Key, string Name, int Value, int Floor, int Ceiling)
{
    public bool Locked { get; init; }

    public bool Primary { get; init; }

    public bool Editable => !Locked;

    public string Summary { get; init; } = string.Empty;
}

public sealed record PlannerGroup(string Name, IReadOnlyList<PlannerRow> Rows);

public sealed record PlannerRequest(string Title, string Label, string ChoiceLabel)
{
    public IReadOnlyList<PlannerChoice> Choices { get; init; } = [];

    public string ChoiceKey { get; init; } = string.Empty;

    public int Value { get; init; }

    public int Floor { get; init; }

    public int Ceiling { get; init; }

    public string PlanText { get; init; } = string.Empty;

    public string StepText { get; init; } = string.Empty;

    public IReadOnlyDictionary<string, int> InitialEdits { get; init; } =
        new Dictionary<string, int>(StringComparer.Ordinal);

    public string CancelText { get; init; } = string.Empty;
}

public sealed record PlannerAnswer(string ChoiceKey, int Value, bool Planned)
{
    public IReadOnlyDictionary<string, int> Edited { get; init; } =
        new Dictionary<string, int>(StringComparer.Ordinal);
}

public sealed record PlannerShaped(IReadOnlyList<PlannerGroup> Groups, bool Feasible)
{
    public string Warning { get; init; } = string.Empty;
}

public interface IPlannerShape
{
    PlannerShaped Shape(string choiceKey, int value, IReadOnlyDictionary<string, int> edited);
}

public interface IPlanner
{
    PlannerAnswer? Ask(PlannerRequest request, IPlannerShape shape);
}

public sealed class DialogPlanner : IPlanner
{
    private readonly ILogger<DialogPlanner> _logger;

    public DialogPlanner(ILogger<DialogPlanner> logger)
    {
        _logger = logger;
    }

    public PlannerAnswer? Ask(PlannerRequest request, IPlannerShape shape)
    {
        Application? application = Application.Current;

        if (application is null)
        {
            _logger.LogWarning("没有可用的应用实例，规划弹窗跳过");

            return null;
        }

        return application.Dispatcher.CheckAccess()
            ? Open(application, request, shape)
            : application.Dispatcher.Invoke(() => Open(application, request, shape));
    }

    private PlannerAnswer? Open(Application application, PlannerRequest request, IPlannerShape shape)
    {
        PlannerDialog dialog = new(request, shape)
        {
            Owner = Owner(application)
        };

        if (dialog.ShowDialog() != true)
        {
            _logger.LogInformation("规划弹窗 {Title} 被取消", request.Title);

            return null;
        }

        return dialog.Answer;
    }

    private static Window? Owner(Application application)
    {
        Window[] windows = [.. application.Windows.OfType<Window>().Where(window => window.IsVisible)];

        return windows.FirstOrDefault(window => window.IsActive) ?? windows.FirstOrDefault();
    }
}
