using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(WorkScaleFile))]
internal sealed partial class WorkScaleJson : JsonSerializerContext
{
}

public sealed record WorkScaleBand(int Recommended, int Floor, int Ceiling)
{
    public int Clamp(int value)
    {
        return Math.Min(Math.Max(value, Floor), Ceiling);
    }

    public bool Holds(int value)
    {
        return value >= Floor && value <= Ceiling;
    }
}

public sealed record WorkScaleChapters
{
    public int Floor { get; init; }

    public int Ceiling { get; init; }

    public int LongWarning { get; init; }
}

public sealed record WorkScaleGroup
{
    public string Key { get; init; } = string.Empty;

    public WorkScaleBand? ChaptersPerVolume { get; init; }

    public IReadOnlyDictionary<string, int>? Stages { get; init; }

    public IReadOnlyDictionary<string, int>? Weights { get; init; }

    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>>? Mix { get; init; }

    public IReadOnlyList<int>? Skips { get; init; }
}

internal sealed record WorkScaleFile
{
    public int Version { get; init; }

    public WorkScaleChapters? Chapters { get; init; }

    public int ChaptersPerPlot { get; init; }

    public IReadOnlyDictionary<string, WorkScaleBand>? Density { get; init; }

    public IReadOnlyList<WorkScaleGroup>? Groups { get; init; }

    public IReadOnlyDictionary<string, string>? Genres { get; init; }
}

public static class WorkScaleTable
{
    public const string ResourceSuffix = "Works.Resources.Scale.json";

    public const string DefaultGroupKey = "Mainstream";

    private static readonly JsonTypeInfo<WorkScaleFile> TypeInfo =
        JsonTypeInfoFactory.Readable<WorkScaleFile>(WorkScaleJson.Default);

    private static readonly WorkScaleFile File = Read();

    private static readonly Dictionary<string, WorkScaleGroup> GroupsByKey =
        (File.Groups ?? []).ToDictionary(row => row.Key, StringComparer.Ordinal);

    public static WorkScaleChapters Chapters { get; } = File.Chapters
        ?? throw new InvalidOperationException($"规模参数表缺总章范围：{ResourceSuffix}");

    public static int ChaptersPerPlot { get; } = File.ChaptersPerPlot > 0
        ? File.ChaptersPerPlot
        : throw new InvalidOperationException($"规模参数表缺每条剧情的平均章数：{ResourceSuffix}");

    public static IReadOnlyList<WorkScaleGroup> Groups { get; } = File.Groups ?? [];

    public static IReadOnlyDictionary<string, string> Genres { get; } =
        File.Genres ?? new Dictionary<string, string>(StringComparer.Ordinal);

    public static WorkScaleGroup Group(string? genreKey)
    {
        if (genreKey is { Length: > 0 }
            && Genres.TryGetValue(genreKey, out string? key)
            && GroupsByKey.TryGetValue(key, out WorkScaleGroup? found))
        {
            return found;
        }

        return GroupsByKey.TryGetValue(DefaultGroupKey, out WorkScaleGroup? fallback)
            ? fallback
            : throw new InvalidOperationException($"规模参数表缺兜底组 {DefaultGroupKey}：{ResourceSuffix}");
    }

    public static WorkScaleBand Density(string domainKey)
    {
        return File.Density is { } rows && rows.TryGetValue(domainKey, out WorkScaleBand? band)
            ? band
            : throw new InvalidOperationException($"规模参数表缺 {domainKey} 的密度：{ResourceSuffix}");
    }

    public static IReadOnlyDictionary<string, double> Shares(WorkScaleGroup group)
    {
        Dictionary<string, double> shares = new(StringComparer.Ordinal);

        if (group.Stages is not { Count: > 0 } stages)
        {
            return shares;
        }

        int total = stages.Values.Sum();

        if (total <= 0)
        {
            return shares;
        }

        foreach ((string stage, int share) in stages)
        {
            shares[stage] = (double)share / total;
        }

        return shares;
    }

    public static IReadOnlyDictionary<string, int> Weights(WorkScaleGroup group)
    {
        return group.Weights is { Count: > 0 } weights
            ? weights
            : WorkAllocation.Weights;
    }

    public static IReadOnlyDictionary<string, int> Mix(WorkScaleGroup group, string stage)
    {
        if (group.Mix is { } own && own.TryGetValue(stage, out IReadOnlyDictionary<string, int>? found) && found.Count > 0)
        {
            return found;
        }

        return GroupsByKey.TryGetValue(DefaultGroupKey, out WorkScaleGroup? fallback)
            && fallback.Mix is { } shared
            && shared.TryGetValue(stage, out IReadOnlyDictionary<string, int>? standard)
            && standard.Count > 0
                ? standard
                : throw new InvalidOperationException($"规模参数表缺 {stage} 阶段的剧情类型配比：{ResourceSuffix}");
    }

    public static bool Skips(WorkScaleGroup group, int assertion)
    {
        return group.Skips is { Count: > 0 } skips && skips.Contains(assertion);
    }

    private static WorkScaleFile Read()
    {
        Assembly assembly = typeof(WorkScaleTable).Assembly;

        string? name = assembly
            .GetManifestResourceNames()
            .FirstOrDefault(candidate => candidate.EndsWith(ResourceSuffix, StringComparison.Ordinal));

        if (name is null)
        {
            throw new InvalidOperationException($"规模参数表不在程序集里：{ResourceSuffix}");
        }

        using Stream stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"规模参数表读不出来：{ResourceSuffix}");

        return JsonSerializer.Deserialize(stream, TypeInfo)
            ?? throw new InvalidOperationException($"规模参数表是空的：{ResourceSuffix}");
    }
}
