using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;
using TY.Modules.Assistant.Models;
using TY.Modules.Assistant.Prompts;

namespace TY.Modules.Assistant.Skills;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(SkillTableFile))]
internal sealed partial class SkillTableJson : JsonSerializerContext
{
}

internal sealed record SkillTableFile
{
    public int Version { get; init; }

    public IReadOnlyList<SkillTableRow>? Rows { get; init; }
}

internal sealed record SkillTableRow
{
    public string? Key { get; init; }

    public string? Title { get; init; }

    public string? Scope { get; init; }

    public string? Purpose { get; init; }

    public string? Orchestration { get; init; }

    public string? Output { get; init; }

    public string? Domain { get; init; }

    public IReadOnlyList<string>? Children { get; init; }

    public int Order { get; init; }
}

public sealed class SkillBuiltIns
{
    public const string TableSuffix = "Skills.Resources.Skills.json";

    private static readonly JsonTypeInfo<SkillTableFile> TypeInfo =
        JsonTypeInfoFactory.Readable<SkillTableFile>(SkillTableJson.Default);

    private readonly ILogger<SkillBuiltIns> _logger;

    private IReadOnlyList<SkillPack>? _packs;

    public SkillBuiltIns(ILogger<SkillBuiltIns> logger)
    {
        _logger = logger;
    }

    public IReadOnlyList<SkillPack> Packs => _packs ??= Read();

    public SkillPack? Find(string key)
    {
        return Packs.FirstOrDefault(pack => string.Equals(pack.Key, key, StringComparison.OrdinalIgnoreCase));
    }

    private IReadOnlyList<SkillPack> Read()
    {
        try
        {
            Assembly assembly = typeof(SkillBuiltIns).Assembly;

            string? name = assembly
                .GetManifestResourceNames()
                .FirstOrDefault(candidate => candidate.EndsWith(TableSuffix, StringComparison.Ordinal));

            if (name is null)
            {
                _logger.LogWarning("内置技能包表不在程序集里，只剩用户自建的可用");

                return [];
            }

            using Stream? stream = assembly.GetManifestResourceStream(name);

            if (stream is null)
            {
                return [];
            }

            SkillTableFile? file = JsonSerializer.Deserialize(stream, TypeInfo);

            if (file?.Rows is null)
            {
                return [];
            }

            List<SkillPack> packs = [];

            foreach (SkillTableRow row in file.Rows)
            {
                string key = row.Key ?? string.Empty;

                if (key.Length == 0 || packs.Any(pack => pack.Key == key))
                {
                    continue;
                }

                packs.Add(new SkillPack
                {
                    Key = key,
                    Title = row.Title ?? key,
                    PromptScope = Scope(row.Scope),
                    Purpose = Purpose(row.Purpose),
                    Orchestration = Orchestration(row.Orchestration),
                    Output = Output(row.Output),
                    Domain = row.Domain ?? string.Empty,
                    Children = row.Children ?? [],
                    IsBuiltIn = true,
                    Order = row.Order
                });
            }

            return [.. packs.OrderBy(pack => pack.Order)];
        }
        catch (Exception failure) when (failure is JsonException or IOException or NotSupportedException)
        {
            _logger.LogWarning(failure, "读取内置技能包表失败，只剩用户自建的可用");

            return [];
        }
    }

    private static ModelPurpose Purpose(string? value)
    {
        return Enum.TryParse(value, true, out ModelPurpose purpose) ? purpose : ModelPurpose.Chat;
    }

    private static string Scope(string? value)
    {
        return value is not null && PromptScopes.IsSelectable(value) ? value : PromptScopes.Generate;
    }

    private static SkillOrchestration Orchestration(string? value)
    {
        return Enum.TryParse(value, true, out SkillOrchestration orchestration)
            ? orchestration
            : SkillOrchestration.Single;
    }

    private static SkillOutput Output(string? value)
    {
        return Enum.TryParse(value, true, out SkillOutput output) ? output : SkillOutput.Text;
    }
}

public sealed record SkillCategory(string Key, string Name);

public static class SkillCategories
{
    public static IReadOnlyList<SkillCategory> All { get; } =
    [
        new SkillCategory(PromptScopes.Generate, SkillsText.CategoryManuscript),
        new SkillCategory(PromptScopes.Polish, SkillsText.CategoryPolish)
    ];

    public static string Of(string scope)
    {
        return string.Equals(scope, PromptScopes.Polish, StringComparison.Ordinal)
            ? PromptScopes.Polish
            : PromptScopes.Generate;
    }
}
