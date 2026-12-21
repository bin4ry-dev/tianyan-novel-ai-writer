using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

public sealed class WorkSchemas
{
    public const string ToolsResource = "Works.Resources.Tools.json";

    public const string PromptsResource = "Works.Resources.Prompts.json";

    public const string FieldsResource = "Works.Resources.Fields.json";

    private static readonly JsonTypeInfo<WorkSchemaFile> TypeInfo =
        JsonTypeInfoFactory.Readable<WorkSchemaFile>(WorkSchemaJson.Default);

    private readonly ILogger<WorkSchemas> _logger;

    private readonly ConcurrentDictionary<string, JsonElement> _inputs = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, JsonElement> _outputs = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, string> _instructions = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, (int Revision, string Text)> _contracts = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, (int Revision, string Text)> _summaries = new(StringComparer.Ordinal);

    private WorkSchemaFile? _file;

    private readonly WorkSchemaPrompts _prompts;

    private readonly WorkWordGateStore? _store;

    public WorkSchemas(ILogger<WorkSchemas> logger)
        : this(logger, null)
    {
    }

    public WorkSchemas(ILogger<WorkSchemas> logger, WorkWordGateStore? store)
    {
        _logger = logger;
        _store = store;
        _prompts = new WorkSchemaPrompts(() => File.Instructions, Describe, Description, () => Gates);
    }

    public WorkWordGates Gates => _store?.Current ?? WorkWordGates.Default;

    private WorkSchemaFile File => _file ??= Read();

    public WorkSchemaInjection Labels => File.Injection ?? new WorkSchemaInjection();

    public WorkSchemaInstructions Lines => File.Instructions ?? new WorkSchemaInstructions();

    public WorkSchemaNotices Notices => File.Notices ?? new WorkSchemaNotices();

    public WorkSchemaRewrite Rewrite => File.Rewrite ?? new WorkSchemaRewrite();

    public string Closing => File.Closing ?? string.Empty;

    public string Describe(string domainKey)
    {
        return File.Domains?.TryGetValue(domainKey, out string? text) == true ? text : domainKey;
    }

    public string Summarize(string domainKey)
    {
        return Stamped(
            _summaries,
            domainKey,
            key => WorkCompactionPrompts.Build(File.Compaction, File.Fields, key, Gates));
    }

    private string Stamped(
        ConcurrentDictionary<string, (int Revision, string Text)> cache,
        string domainKey,
        Func<string, string> build)
    {
        int revision = _store?.Revision ?? 0;

        if (cache.TryGetValue(domainKey, out (int Revision, string Text) kept) && kept.Revision == revision)
        {
            return kept.Text;
        }

        string text = build(domainKey);

        cache[domainKey] = (revision, text);

        return text;
    }

    public JsonElement Input(string domainKey)
    {
        return _inputs.GetOrAdd(domainKey, BuildInput);
    }

    public JsonElement Output(string domainKey)
    {
        return _outputs.GetOrAdd(domainKey, BuildOutput);
    }

    public string Instructions(string domainKey)
    {
        return _instructions.GetOrAdd(domainKey, _prompts.BuildInstructions);
    }

    public string OutputContract(string domainKey)
    {
        return Stamped(_contracts, domainKey, _prompts.BuildContract);
    }

    public static bool NeedsScope(string domainKey)
    {
        return domainKey is WorkDomains.ChapterKey or WorkDomains.BlueprintKey
            || WorkDomains.WritesProse(domainKey);
    }

    private JsonElement BuildInput(string domainKey)
    {
        bool manuscript = WorkDomains.WritesProse(domainKey);
        bool scoped = NeedsScope(domainKey);

        IReadOnlyList<WorkFieldRow> asked = [.. WorkFields.Filled(domainKey, WorkFieldFill.Input)];

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "object");
            writer.WriteStartObject("properties");

            Argument(writer, WorkArguments.Query, File.Arguments?.Query);

            if (scoped)
            {
                Argument(
                    writer,
                    WorkArguments.Scope,
                    manuscript ? File.Arguments?.ManuscriptScopeId : File.Arguments?.ScopeId);
            }

            Argument(writer, WorkArguments.Final, File.Arguments?.Final, "boolean");

            if (!manuscript)
            {
                Argument(writer, WorkArguments.Entry, File.Arguments?.EntryId);

                if (Batched(domainKey))
                {
                    Argument(writer, WorkArguments.Count, File.Arguments?.Count, "integer");
                    Argument(writer, WorkArguments.Proceed, File.Arguments?.Proceed, "boolean");
                }

                if (Allocating(domainKey))
                {
                    Argument(writer, WorkArguments.TotalChapters, File.Arguments?.TotalChapters, "integer");
                    Argument(writer, WorkArguments.TotalVolumes, File.Arguments?.TotalVolumes, "integer");
                    Argument(writer, WorkArguments.Proceed, File.Arguments?.Proceed, "boolean");
                }

                foreach (WorkFieldRow row in asked)
                {
                    Property(writer, domainKey, null, row);
                }
            }
            else if (domainKey == WorkDomains.ManuscriptKey)
            {
                Argument(writer, WorkArguments.Proceed, File.Arguments?.Proceed, "boolean");
            }

            writer.WriteEndObject();

            writer.WriteStartArray("required");
            writer.WriteStringValue(WorkArguments.Query);

            if (scoped)
            {
                writer.WriteStringValue(WorkArguments.Scope);
            }

            foreach (WorkFieldRow row in asked)
            {
                if (WorkFields.Demanded(row) && !(domainKey == WorkDomains.PlotKey && row.Key == "EventType"))
                {
                    writer.WriteStringValue(row.Key);
                }
            }

            writer.WriteEndArray();
            writer.WriteBoolean("additionalProperties", false);
            writer.WriteEndObject();
        }

        return Parse(buffer);
    }

    private JsonElement Manuscript()
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "object");
            writer.WriteStartObject("properties");

            writer.WriteStartObject(WorkChanges.TextField);
            writer.WriteString("type", "string");
            writer.WriteEndObject();

            writer.WritePropertyName(WorkChanges.ChangesField);
            WorkChanges.Schema.WriteTo(writer);

            writer.WriteEndObject();

            writer.WriteStartArray("required");
            writer.WriteStringValue(WorkChanges.TextField);
            writer.WriteStringValue(WorkChanges.ChangesField);
            writer.WriteEndArray();

            writer.WriteBoolean("additionalProperties", false);
            writer.WriteEndObject();
        }

        return Parse(buffer);
    }

    private JsonElement BuildOutput(string domainKey)
    {
        if (domainKey == WorkDomains.PolishKey)
        {
            return default;
        }

        if (domainKey == WorkDomains.ManuscriptKey)
        {
            return Manuscript();
        }

        bool batched = WorkAgentDomains.Batch(domainKey) > WorkAgentDomains.Single;

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            if (!batched)
            {
                Entry(writer, domainKey, false);
            }
            else
            {
                writer.WriteStartObject();
                writer.WriteString("type", "object");
                writer.WriteStartObject("properties");
                writer.WritePropertyName(WorkArguments.Entries);
                writer.WriteStartObject();
                writer.WriteString("type", "array");

                if (File.Arguments?.Entries is { Length: > 0 } listed)
                {
                    writer.WriteString("description", listed);
                }

                writer.WritePropertyName("items");

                Entry(writer, domainKey, true);

                writer.WriteEndObject();
                writer.WriteEndObject();
                writer.WriteStartArray("required");
                writer.WriteStringValue(WorkArguments.Entries);
                writer.WriteEndArray();
                writer.WriteBoolean("additionalProperties", false);
                writer.WriteEndObject();
            }
        }

        return Parse(buffer);
    }

    public JsonElement Sealed(
        string domainKey,
        WorkSealKind kind,
        IReadOnlyList<string> fields,
        IReadOnlyList<string> targets)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "object");
            writer.WriteStartObject("properties");
            writer.WritePropertyName(WorkArguments.Entries);
            writer.WriteStartObject();
            writer.WriteString("type", "array");

            if (File.Arguments?.EditEntries is { Length: > 0 } listed)
            {
                writer.WriteString("description", listed);
            }

            writer.WritePropertyName("items");

            if (kind == WorkSealKind.Filling)
            {
                Patched(writer, domainKey, fields, targets);
            }
            else
            {
                Entry(writer, domainKey, false, targets);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteStartArray("required");
            writer.WriteStringValue(WorkArguments.Entries);
            writer.WriteEndArray();
            writer.WriteBoolean("additionalProperties", false);
            writer.WriteEndObject();
        }

        return Parse(buffer);
    }

    private void Patched(
        Utf8JsonWriter writer,
        string domainKey,
        IReadOnlyList<string> fields,
        IReadOnlyList<string> targets)
    {
        List<WorkFieldRow> rows = [];

        foreach (string key in fields)
        {
            if (WorkFields.Find(domainKey, key) is { } row && !rows.Contains(row))
            {
                rows.Add(row);
            }
        }

        writer.WriteStartObject();
        writer.WriteString("type", "object");
        writer.WriteStartObject("properties");

        Target(writer, targets);

        foreach (WorkFieldRow row in rows)
        {
            Property(writer, domainKey, null, row);
        }

        writer.WriteEndObject();
        writer.WriteStartArray("required");
        writer.WriteStringValue(WorkArguments.Entry);

        foreach (WorkFieldRow row in rows)
        {
            writer.WriteStringValue(row.Key);
        }

        writer.WriteEndArray();
        writer.WriteBoolean("additionalProperties", false);
        writer.WriteEndObject();
    }

    private void Target(Utf8JsonWriter writer, IReadOnlyList<string> targets)
    {
        writer.WriteStartObject(WorkArguments.Entry);
        writer.WriteString("type", "string");

        if (targets.Count > 0)
        {
            writer.WriteStartArray("enum");

            foreach (string target in targets)
            {
                writer.WriteStringValue(target);
            }

            writer.WriteEndArray();
        }

        if (File.Arguments?.EditEntryId is { Length: > 0 } description)
        {
            writer.WriteString("description", description);
        }

        writer.WriteEndObject();
    }

    private void Entry(Utf8JsonWriter writer, string domainKey, bool numbered, IReadOnlyList<string>? targets = null)
    {
        IReadOnlyList<WorkFieldRow> written = [.. WorkFields.Filled(domainKey, WorkFieldFill.Generated)];
        IReadOnlyList<WorkCategoryRow> categories = WorkDomains.Find(domainKey)?.CategorySource
            == WorkCategorySource.Fixed
            ? WorkCategories.Fixed(domainKey)
            : [];

        writer.WriteStartObject();
        writer.WriteString("type", "object");
        writer.WriteStartObject("properties");

        if (targets is not null)
        {
            Target(writer, targets);
        }

        if (numbered)
        {
            writer.WriteStartObject(WorkArguments.Index);
            writer.WriteString("type", "integer");

            if (File.Arguments?.Index is { Length: > 0 } numbering)
            {
                writer.WriteString("description", numbering);
            }

            writer.WriteEndObject();
        }

        Argument(writer, WorkArguments.Title, File.Title);

        foreach (WorkFieldRow row in written)
        {
            Property(writer, domainKey, null, row);
        }

        if (categories.Count > 0)
        {
            writer.WriteStartObject(WorkArguments.Category);
            writer.WriteString("type", "string");
            writer.WriteStartArray("enum");

            foreach (WorkCategoryRow category in categories)
            {
                writer.WriteStringValue(category.Key);
            }

            writer.WriteEndArray();

            if (File.Category is { Length: > 0 } description)
            {
                writer.WriteString("description", description);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndObject();

        writer.WriteStartArray("required");

        if (targets is not null)
        {
            writer.WriteStringValue(WorkArguments.Entry);
        }

        if (numbered)
        {
            writer.WriteStringValue(WorkArguments.Index);
        }

        writer.WriteStringValue(WorkArguments.Title);

        foreach (WorkFieldRow row in written)
        {
            writer.WriteStringValue(row.Key);
        }

        if (categories.Count > 0)
        {
            writer.WriteStringValue(WorkArguments.Category);
        }

        writer.WriteEndArray();
        writer.WriteBoolean("additionalProperties", false);
        writer.WriteEndObject();
    }

    public static bool Batched(string domainKey)
    {
        return WorkAgentDomains.Batch(domainKey) > WorkAgentDomains.Single;
    }

    public static bool Allocating(string domainKey)
    {
        return domainKey == WorkDomains.OutlineKey;
    }

    public static bool Counted(string domainKey)
    {
        return Batched(domainKey) && !Allotted(domainKey);
    }

    public static bool Allotted(string domainKey)
    {
        return domainKey is WorkDomains.VolumeKey
            or WorkDomains.ChapterKey
            or WorkDomains.BlueprintKey;
    }

    public static bool Categorized(string domainKey)
    {
        return WorkDomains.Find(domainKey)?.CategorySource == WorkCategorySource.Fixed
            && WorkCategories.Fixed(domainKey).Count > 0;
    }

    private void Property(Utf8JsonWriter writer, string domainKey, string? tableKey, WorkFieldRow row)
    {
        writer.WriteStartObject(row.Key);

        switch (row.Kind)
        {
            case WorkFieldKind.Number:
                writer.WriteString("type", "integer");

                break;

            case WorkFieldKind.Choice:
                writer.WriteString("type", "string");
                writer.WriteStartArray("enum");

                foreach (WorkFieldChoice choice in row.Choices)
                {
                    writer.WriteStringValue(choice.Key);
                }

                writer.WriteEndArray();

                break;

            case WorkFieldKind.Reference when row.Multiple:
                writer.WriteString("type", "array");
                writer.WriteStartObject("items");
                writer.WriteString("type", "string");
                writer.WriteEndObject();

                break;

            case WorkFieldKind.Table:
                writer.WriteString("type", "array");
                writer.WriteStartObject("items");
                writer.WriteString("type", "object");
                writer.WriteStartObject("properties");

                foreach (WorkFieldRow child in row.Children)
                {
                    Property(writer, domainKey, row.Key, child);
                }

                writer.WriteEndObject();
                writer.WriteStartArray("required");

                foreach (WorkFieldRow child in row.Children)
                {
                    writer.WriteStringValue(child.Key);
                }

                writer.WriteEndArray();
                writer.WriteBoolean("additionalProperties", false);
                writer.WriteEndObject();

                break;

            default:
                writer.WriteString("type", "string");

                break;
        }

        if (Description(domainKey, tableKey, row) is { Length: > 0 } description)
        {
            writer.WriteString("description", description);
        }

        writer.WriteEndObject();
    }

    public static bool Referencing(string domainKey)
    {
        return Carries(WorkFields.For(domainKey));
    }

    private static bool Carries(IReadOnlyList<WorkFieldRow> rows)
    {
        foreach (WorkFieldRow row in rows)
        {
            if (row.Kind == WorkFieldKind.Reference || Carries(row.Children))
            {
                return true;
            }
        }

        return false;
    }

    private static void Argument(Utf8JsonWriter writer, string name, string? description)
    {
        Argument(writer, name, description, "string");
    }

    private static void Argument(Utf8JsonWriter writer, string name, string? description, string kind)
    {
        writer.WriteStartObject(name);
        writer.WriteString("type", kind);

        if (description is { Length: > 0 })
        {
            writer.WriteString("description", description);
        }

        writer.WriteEndObject();
    }

    private string Description(string domainKey, string? tableKey, WorkFieldRow row)
    {
        string path = tableKey is null
            ? string.Concat(domainKey, ".", row.Key)
            : string.Concat(domainKey, ".", tableKey, ".", row.Key);

        return File.Fields?.TryGetValue(path, out string? text) == true ? text : string.Empty;
    }

    private static JsonElement Parse(MemoryStream buffer)
    {
        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    private WorkSchemaFile Read()
    {
        WorkSchemaFile tools = ReadPart(ToolsResource);
        WorkSchemaFile prompts = ReadPart(PromptsResource);
        WorkSchemaFile fields = ReadPart(FieldsResource);

        return new WorkSchemaFile
        {
            Version = tools.Version,
            Arguments = tools.Arguments,
            Title = tools.Title,
            Category = tools.Category,
            Domains = tools.Domains,
            Notices = tools.Notices,
            Instructions = prompts.Instructions,
            Injection = prompts.Injection,
            Rewrite = prompts.Rewrite,
            Closing = prompts.Closing,
            Compaction = prompts.Compaction,
            Fields = fields.Fields
        };
    }

    private WorkSchemaFile ReadPart(string suffix)
    {
        Assembly assembly = typeof(WorkSchemas).Assembly;

        string? name = assembly
            .GetManifestResourceNames()
            .FirstOrDefault(candidate => candidate.EndsWith(suffix, StringComparison.Ordinal));

        if (name is null)
        {
            _logger.LogWarning("给模型看的 schema 文案表不在程序集里，描述会是空的：{Resource}", suffix);

            return new WorkSchemaFile();
        }

        using Stream? stream = assembly.GetManifestResourceStream(name);

        if (stream is null)
        {
            return new WorkSchemaFile();
        }

        try
        {
            return JsonSerializer.Deserialize(stream, TypeInfo) ?? new WorkSchemaFile();
        }
        catch (JsonException failure)
        {
            _logger.LogWarning(failure, "给模型看的 schema 文案表读不出来，描述会是空的：{Resource}", suffix);

            return new WorkSchemaFile();
        }
    }
}
