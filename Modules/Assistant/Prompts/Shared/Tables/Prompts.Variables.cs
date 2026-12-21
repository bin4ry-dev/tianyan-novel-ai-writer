using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TY.Modules.Assistant.Prompts;

public static partial class PromptVariables
{
    public const string Open = "{{";

    public const string Close = "}}";

    [GeneratedRegex(@"\{\{([^{}]{1,40})\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    public static IReadOnlyList<string> Names(string body)
    {
        List<string> names = [];

        foreach (Match match in Placeholder().Matches(body))
        {
            string name = match.Groups[1].Value.Trim();

            if (name.Length == 0 || names.Contains(name, StringComparer.Ordinal))
            {
                continue;
            }

            names.Add(name);
        }

        return names;
    }

    public static string Render(string body, IReadOnlyDictionary<string, string> values)
    {
        return Placeholder().Replace(body, match =>
        {
            string name = match.Groups[1].Value.Trim();

            return values.TryGetValue(name, out string? value) ? value : match.Value;
        });
    }

    public static string Preview(string body)
    {
        return Preview(body, Names(body));
    }

    public static string Preview(string body, IReadOnlyList<string> names)
    {
        if (names.Count == 0)
        {
            return body;
        }

        Dictionary<string, string> samples = new(StringComparer.Ordinal);

        foreach (string name in names)
        {
            samples[name] = PromptsText.PreviewSample(name);
        }

        return Render(body, samples);
    }
}
