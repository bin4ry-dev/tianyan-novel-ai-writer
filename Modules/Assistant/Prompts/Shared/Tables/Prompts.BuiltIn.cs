using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Assistant.Prompts;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(PromptTableFile))]
internal sealed partial class PromptTableJson : JsonSerializerContext
{
}

internal sealed record PromptTableFile
{
    public int Version { get; init; }

    public IReadOnlyList<PromptTableRow>? Rows { get; init; }
}

internal sealed record PromptTableRow
{
    public string? Key { get; init; }

    public string? Title { get; init; }

    public string? Scope { get; init; }

    public string? Body { get; init; }

    public int Version { get; init; }

    public int Order { get; init; }
}

public sealed record PromptEntry
{
    public string Key { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string Scope { get; init; } = PromptScopes.Any;

    public string BodyFile { get; init; } = string.Empty;

    public int Version { get; init; }

    public int Order { get; init; }
}

public static class PromptScopes
{
    public const string Any = "Any";

    public const string Polish = "Polish";

    public const string Generate = "Generate";

    public static IReadOnlyList<string> All { get; } =
    [
        Polish,
        Generate
    ];

    public static IReadOnlyList<string> Legacy { get; } =
    [
        Any,
        "Character",
        "World",
        "Outline",
        "Chapter",
        "Manuscript"
    ];

    public static bool IsKnown(string scope)
    {
        return IsSelectable(scope)
            || Legacy.Contains(scope, StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsSelectable(string scope)
    {
        return All.Contains(scope, StringComparer.OrdinalIgnoreCase);
    }
}

public sealed record PromptCategory(string Key, string Name);

public static class PromptCategories
{
    public const string Creation = "Creation";

    public const string Manuscript = "Manuscript";

    public const string Polish = "Polish";

    public static IReadOnlyList<PromptCategory> All { get; } =
    [
        new PromptCategory(Creation, PromptsText.CategoryCreation),
        new PromptCategory(Manuscript, PromptsText.CategoryManuscript),
        new PromptCategory(Polish, PromptsText.CategoryPolish)
    ];

    public static string Of(string scope)
    {
        return scope switch
        {
            Manuscript => Manuscript,
            Polish => Polish,
            _ => Creation
        };
    }
}

public sealed class PromptBuiltIns
{
    public const string TableSuffix = "Prompts.Resources.Prompts.json";

    public const string BodyPrefix = "Prompts.Resources.Prompts.";

    private static readonly JsonTypeInfo<PromptTableFile> TypeInfo =
        JsonTypeInfoFactory.Readable<PromptTableFile>(PromptTableJson.Default);

    private readonly ILogger<PromptBuiltIns> _logger;

    private readonly Dictionary<string, string> _bodies = new(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<PromptEntry>? _entries;

    public PromptBuiltIns(ILogger<PromptBuiltIns> logger)
    {
        _logger = logger;
    }

    public IReadOnlyList<PromptEntry> Entries => _entries ??= Read();

    public PromptEntry? Find(string key)
    {
        return Entries.FirstOrDefault(entry => string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase));
    }

    public string Body(string key)
    {
        PromptEntry? entry = Find(key);

        if (entry is null || entry.BodyFile.Length == 0)
        {
            return string.Empty;
        }

        if (_bodies.TryGetValue(entry.BodyFile, out string? cached))
        {
            return cached;
        }

        string body = ReadBody(entry.BodyFile);

        _bodies[entry.BodyFile] = body;

        return body;
    }

    private IReadOnlyList<PromptEntry> Read()
    {
        try
        {
            using Stream? stream = Open(name => name.EndsWith(TableSuffix, StringComparison.Ordinal));

            if (stream is null)
            {
                _logger.LogWarning("内置提示词表不在程序集里，只剩用户自建的可用");

                return [];
            }

            PromptTableFile? file = JsonSerializer.Deserialize(stream, TypeInfo);

            if (file?.Rows is null)
            {
                return [];
            }

            List<PromptEntry> entries = [];

            foreach (PromptTableRow row in file.Rows)
            {
                string key = row.Key ?? string.Empty;

                if (key.Length == 0 || entries.Any(entry => entry.Key == key))
                {
                    continue;
                }

                entries.Add(new PromptEntry
                {
                    Key = key,
                    Title = row.Title ?? key,
                    Scope = string.IsNullOrWhiteSpace(row.Scope) ? PromptScopes.Any : row.Scope!.Trim(),
                    BodyFile = row.Body ?? string.Empty,
                    Version = row.Version,
                    Order = row.Order
                });
            }

            return [.. entries.OrderBy(entry => entry.Order)];
        }
        catch (Exception failure) when (failure is JsonException or IOException or NotSupportedException)
        {
            _logger.LogWarning(failure, "读取内置提示词表失败，只剩用户自建的可用");

            return [];
        }
    }

    private string ReadBody(string fileName)
    {
        try
        {
            using Stream? stream = Open(name =>
                name.EndsWith(BodyPrefix + fileName, StringComparison.Ordinal));

            if (stream is null)
            {
                _logger.LogWarning("内置提示词正文缺失：{File}", fileName);

                return string.Empty;
            }

            using StreamReader reader = new(stream, Encoding.UTF8);

            return reader.ReadToEnd();
        }
        catch (Exception failure) when (failure is IOException or NotSupportedException)
        {
            _logger.LogWarning(failure, "读取内置提示词正文失败：{File}", fileName);

            return string.Empty;
        }
    }

    private static Stream? Open(Func<string, bool> match)
    {
        Assembly assembly = typeof(PromptBuiltIns).Assembly;

        string? name = assembly.GetManifestResourceNames().FirstOrDefault(match);

        return name is null ? null : assembly.GetManifestResourceStream(name);
    }
}
