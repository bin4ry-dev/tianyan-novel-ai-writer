using System;
using System.Collections.Generic;

namespace TY.Modules.Works;

public sealed record WorkHumanizeRule(string Pattern, string Replacement);

public static class WorkHumanize
{
    public static IReadOnlyList<WorkHumanizeRule> Rules { get; } = [];

    public static string Apply(string body)
    {
        string ruled = body;

        foreach (WorkHumanizeRule rule in Rules)
        {
            ruled = ruled.Replace(rule.Pattern, rule.Replacement, StringComparison.Ordinal);
        }

        return ruled;
    }
}
