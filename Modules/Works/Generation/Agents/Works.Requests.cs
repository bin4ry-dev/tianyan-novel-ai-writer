using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public sealed class WorkRequests
{
    private readonly WorkDomainRow _domain;

    private readonly WorkStorage _storage;

    public WorkRequests(WorkDomainRow domain, WorkStorage storage)
    {
        _domain = domain;
        _storage = storage;
    }

    public string Preview(string workId, JsonElement arguments)
    {
        return WorkFieldText.Preview(_domain.Key, arguments, Target(workId, arguments));
    }

    public static string Compose(JsonElement arguments)
    {
        return Compose(arguments, null);
    }

    public static string Compose(JsonElement arguments, WorkSchemaInstructions? lines)
    {
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            return arguments.ValueKind == JsonValueKind.Undefined ? "{}" : JsonText.Readable(arguments);
        }

        string references = Value(arguments, WorkArguments.Upstream);
        string erased = Value(arguments, WorkArguments.Erased);
        string plan = Only(
            arguments,
            WorkArguments.Structure,
            WorkArguments.Slots,
            WorkArguments.VolumeRow,
            WorkArguments.Seam);
        string seal = Only(arguments, [.. WorkSealing.Keys]);
        string rest = seal.Length > 0
            ? Only(arguments, false, [.. Carried, .. Internal, .. WorkSealing.Keys, WorkArguments.Batch, WorkArguments.Patch])
            : Only(arguments, false, [.. Carried, .. Internal]);

        List<string> parts = [];

        if (references.Length > 0)
        {
            parts.Add(AgentComposer.Section("references", references));
        }

        if (erased.Length > 0)
        {
            parts.Add(AgentComposer.Section("erased", erased));
        }

        if (plan.Length > 0)
        {
            parts.Add(AgentComposer.Section("plan", plan));
        }

        if (seal.Length > 0)
        {
            parts.Add(AgentComposer.Section("seal", Sealed(arguments, lines, seal)));
        }

        if (rest.Length > 0 || seal.Length == 0)
        {
            parts.Add(rest.Length > 0 ? rest : "{}");
        }

        return string.Join("\n", parts);
    }

    private static string Sealed(JsonElement arguments, WorkSchemaInstructions? lines, string payload)
    {
        string directive = Directed(arguments, lines);

        return directive.Length == 0 ? payload : string.Concat(directive, "\n", payload);
    }

    private static string Directed(JsonElement arguments, WorkSchemaInstructions? lines)
    {
        if (lines is null)
        {
            return string.Empty;
        }

        if (arguments.TryGetProperty(WorkArguments.Blanks, out _) && lines.Blanks is { Length: > 0 } blanks)
        {
            return blanks;
        }

        if (arguments.TryGetProperty(WorkArguments.Lagging, out _) && lines.Lagging is { Length: > 0 } lagging)
        {
            return lagging;
        }

        return arguments.TryGetProperty(WorkArguments.Uncovered, out _) && lines.Uncovered is { Length: > 0 } covering
            ? covering
            : string.Empty;
    }

    private static IReadOnlyList<string> Carried { get; } =
    [
        WorkArguments.Upstream,
        WorkArguments.Erased,
        WorkArguments.Structure,
        WorkArguments.Slots,
        WorkArguments.VolumeRow,
        WorkArguments.Seam
    ];

    public static IReadOnlyList<string> Internal { get; } =
    [
        WorkArguments.FrameStamp,
        WorkArguments.Source,
        WorkArguments.Keep,
        WorkArguments.Final
    ];

    private static string Only(JsonElement arguments, params string[] names)
    {
        return Only(arguments, true, names);
    }

    private static string Value(JsonElement arguments, string name)
    {
        return arguments.TryGetProperty(name, out JsonElement value) ? JsonText.Readable(value) : string.Empty;
    }

    private static string Only(JsonElement arguments, bool included, params string[] names)
    {
        HashSet<string> listed = new(names, StringComparer.Ordinal);

        using System.IO.MemoryStream buffer = new();

        bool any = false;

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            writer.WriteStartObject();

            foreach (JsonProperty property in arguments.EnumerateObject())
            {
                if (listed.Contains(property.Name) != included)
                {
                    continue;
                }

                any = true;

                writer.WritePropertyName(property.Name);
                property.Value.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        return any ? System.Text.Encoding.UTF8.GetString(buffer.ToArray()) : string.Empty;
    }

    private string Target(string workId, JsonElement arguments)
    {
        if (WorkFieldText.Read(arguments, WorkArguments.Entry) is { Length: > 0 } entryId)
        {
            return Titled(workId, _domain.Key, entryId, entryId);
        }

        if (WorkFieldText.Read(arguments, WorkArguments.Scope) is not { Length: > 0 } scopeId)
        {
            return string.Empty;
        }

        string chapter = Titled(workId, WorkDomains.ChapterKey, scopeId, string.Empty);

        if (chapter.Length > 0)
        {
            return chapter;
        }

        string volume = Titled(workId, WorkDomains.VolumeKey, scopeId, string.Empty);

        return volume.Length > 0 ? volume : scopeId;
    }

    private string Titled(string workId, string domainKey, string entryId, string fallback)
    {
        return _storage
            .Entries(workId, domainKey)
            .FirstOrDefault(entry => entry.Id == entryId)
            ?.Title
            ?? fallback;
    }
}
