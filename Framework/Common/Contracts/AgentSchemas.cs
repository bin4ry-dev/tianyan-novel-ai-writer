using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Helpers.Json;

namespace TY.Framework.Common.Contracts;

public abstract class AgentTool : IAgentTool
{
    private readonly Lazy<AgentToolSchema> _schema;

    protected AgentTool()
    {
        _schema = new Lazy<AgentToolSchema>(Describe);
    }

    public abstract string Name { get; }

    public abstract string Description { get; }

    public abstract bool IsReadOnly { get; }

    public virtual bool AsksApproval => !IsReadOnly;

    public JsonElement JsonSchema => _schema.Value.Json;

    public virtual string Preview(JsonElement arguments)
    {
        return string.Empty;
    }

    public abstract ValueTask<object?> InvokeAsync(AgentToolCall call, CancellationToken token);

    protected abstract AgentToolSchema Describe();

    protected static string Text(JsonElement arguments, string name)
    {
        return AgentArguments.Text(arguments, name);
    }

    protected static string? Optional(JsonElement arguments, string name)
    {
        return AgentArguments.Optional(arguments, name);
    }

    protected IReadOnlyList<string> Missing(JsonElement arguments)
    {
        return _schema.Value.Missing(arguments);
    }
}

public sealed record AgentArgument(string Name)
{
    public string Description { get; init; } = string.Empty;

    public IReadOnlyList<string> Choices { get; init; } = [];

    public bool Required { get; init; } = true;
}

public sealed class AgentSchemaBuilder
{
    private readonly List<AgentArgument> _arguments = [];

    public AgentSchemaBuilder Text(string name, string description = "", bool required = true)
    {
        return Add(new AgentArgument(name)
        {
            Description = description,
            Required = required
        });
    }

    public AgentSchemaBuilder Choice(
        string name,
        IReadOnlyList<string> choices,
        string description = "",
        bool required = true)
    {
        return Add(new AgentArgument(name)
        {
            Description = description,
            Required = required,
            Choices = choices
        });
    }

    internal IReadOnlyList<AgentArgument> Arguments => _arguments;

    private AgentSchemaBuilder Add(AgentArgument argument)
    {
        _arguments.RemoveAll(held => string.Equals(held.Name, argument.Name, StringComparison.Ordinal));
        _arguments.Add(argument);

        return this;
    }
}

public sealed class AgentToolSchema
{
    private AgentToolSchema(JsonElement json)
    {
        Json = json;
    }

    public JsonElement Json { get; }

    public static AgentToolSchema Build(Action<AgentSchemaBuilder> describe)
    {
        AgentSchemaBuilder builder = new();

        describe(builder);

        return new AgentToolSchema(Write(builder.Arguments));
    }

    public IReadOnlyList<string> Missing(JsonElement arguments)
    {
        return AgentArguments.Missing(Json, arguments);
    }

    private static JsonElement Write(IReadOnlyList<AgentArgument> arguments)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "object");
            writer.WriteStartObject("properties");

            foreach (AgentArgument argument in arguments)
            {
                Property(writer, argument);
            }

            writer.WriteEndObject();
            writer.WriteStartArray("required");

            foreach (AgentArgument argument in arguments)
            {
                if (argument.Required)
                {
                    writer.WriteStringValue(argument.Name);
                }
            }

            writer.WriteEndArray();
            writer.WriteBoolean("additionalProperties", false);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    private static void Property(Utf8JsonWriter writer, AgentArgument argument)
    {
        writer.WriteStartObject(argument.Name);
        writer.WriteString("type", "string");

        if (argument.Choices.Count > 0)
        {
            writer.WriteStartArray("enum");

            foreach (string choice in argument.Choices)
            {
                writer.WriteStringValue(choice);
            }

            writer.WriteEndArray();
        }

        if (argument.Description.Length > 0)
        {
            writer.WriteString("description", argument.Description);
        }

        writer.WriteEndObject();
    }
}

public static class AgentArguments
{
    public const string RequiredKeyword = "required";

    public static string Text(JsonElement arguments, string name)
    {
        return Optional(arguments, name) ?? string.Empty;
    }

    public static string? Optional(JsonElement arguments, string name)
    {
        return JsonValues.Text(arguments, name);
    }

    public static IReadOnlyList<string> Missing(JsonElement schema, JsonElement arguments)
    {
        if (schema.ValueKind != JsonValueKind.Object
            || !schema.TryGetProperty(RequiredKeyword, out JsonElement required)
            || required.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<string> missing = [];

        foreach (JsonElement name in required.EnumerateArray())
        {
            if (name.GetString() is { Length: > 0 } key && !Filled(arguments, key))
            {
                missing.Add(key);
            }
        }

        return missing;
    }

    public static bool Filled(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => false,
            JsonValueKind.String => value.GetString()?.Trim().Length > 0,
            JsonValueKind.Array => value.GetArrayLength() > 0,
            JsonValueKind.Object => value.EnumerateObject().MoveNext(),
            _ => true
        };
    }

    private static bool Filled(JsonElement arguments, string name)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(name, out JsonElement value)
            && Filled(value);
    }
}
