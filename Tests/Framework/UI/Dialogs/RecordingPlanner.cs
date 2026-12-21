using System;
using System.Collections.Generic;
using global::TY.Framework.UI.Dialogs;

namespace TY.Tests.Framework.UI.Dialogs;

public sealed class RecordingPlanner : IPlanner
{
    public List<PlannerRequest> Asked { get; } = new();

    public List<PlannerShaped> Shaped { get; } = new();

    public PlannerAnswer? Answer { get; set; }

    public bool Planned { get; set; } = true;

    public IReadOnlyDictionary<string, int> Edited { get; set; } =
        new Dictionary<string, int>(StringComparer.Ordinal);

    public IReadOnlyList<string> Cleared { get; set; } = [];

    public PlannerAnswer? Ask(PlannerRequest request, IPlannerShape shape)
    {
        Asked.Add(request);
        int value = Answer?.Value ?? request.Value;
        Dictionary<string, int> edited = new(request.InitialEdits, StringComparer.Ordinal);

        foreach ((string key, int number) in Edited)
        {
            edited[key] = number;
        }

        if (Answer is not null)
        {
            foreach ((string key, int number) in Answer.Edited)
            {
                edited[key] = number;
            }
        }

        foreach (string key in Cleared)
        {
            edited.Remove(key);
        }

        Shaped.Add(shape.Shape(Answer?.ChoiceKey ?? request.ChoiceKey, value, edited));

        if (Answer is not null)
        {
            return Answer with { Edited = edited };
        }

        return Cancels ? null : new PlannerAnswer(request.ChoiceKey, value, Planned) { Edited = edited };
    }

    public bool Cancels { get; set; }
}
