using System.Collections.Generic;
using System.Text;

namespace TY.Services.Modules.Assistant.Agents;

public static class AgentReferences
{
    public const string Marker = "[References]";

    private const string Instruction =
        "[References] The user has explicitly specified the following entries. Use these identifiers directly; do not list or guess entries:";

    private const char NameOpen = '《';

    private const string NameClose = "》：";

    public static string Block(IReadOnlyList<(string Domain, string Title, string Id)> entries)
    {
        StringBuilder builder = new();

        builder.Append(Instruction);

        foreach ((string domain, string title, string id) in entries)
        {
            builder.Append('\n');
            builder.Append("- ");
            builder.Append(domain);
            builder.Append(NameOpen);
            builder.Append(title);
            builder.Append(NameClose);
            builder.Append(id);
        }

        return builder.ToString();
    }

    public static string Strip(string body, out IReadOnlyList<string> titles)
    {
        if (!body.StartsWith(Marker, System.StringComparison.Ordinal))
        {
            titles = [];

            return body;
        }

        string[] lines = body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        List<string> found = [];

        int index = 1;

        for (; index < lines.Length; index++)
        {
            string line = lines[index];

            if (line.Length == 0)
            {
                index++;

                break;
            }

            int open = line.IndexOf(NameOpen);
            int close = line.IndexOf(NameClose, System.StringComparison.Ordinal);

            if (open >= 0 && close > open)
            {
                found.Add(line[(open + 1)..close]);
            }
        }

        titles = found;

        return index >= lines.Length ? string.Empty : string.Join("\n", lines[index..]);
    }
}
