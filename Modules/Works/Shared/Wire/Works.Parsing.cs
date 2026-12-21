using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(WorkParsingFile))]
internal sealed partial class WorkParsingJson : JsonSerializerContext
{
}

internal sealed record WorkParsingFile
{
    public string? ChapterMark { get; init; }

    public string? WordMark { get; init; }

    public List<string>? NoiseWords { get; init; }

    public List<string>? AdMarkers { get; init; }

    public List<string>? AuthorLabels { get; init; }

    public List<string>? HomeLabels { get; init; }
}

public static class WorkParsing
{
    public const string ResourceSuffix = "Works.Resources.Parsing.json";

    private static readonly WorkParsingFile Table = Read();

    public static Regex ChapterMark { get; } = new(Table.ChapterMark ?? "$^", RegexOptions.Compiled);

    public static Regex WordMark { get; } = new(Table.WordMark ?? "$^", RegexOptions.Compiled);

    public static IReadOnlyList<string> NoiseWords { get; } = Table.NoiseWords ?? [];

    public static IReadOnlyList<string> AdMarkers { get; } = Table.AdMarkers ?? [];

    public static IReadOnlyList<string> AuthorLabels { get; } = Table.AuthorLabels ?? [];

    public static IReadOnlyList<string> HomeLabels { get; } = Table.HomeLabels ?? [];

    private static WorkParsingFile Read()
    {
        Assembly assembly = typeof(WorkParsing).Assembly;

        string? name = assembly
            .GetManifestResourceNames()
            .FirstOrDefault(candidate => candidate.EndsWith(ResourceSuffix, StringComparison.Ordinal));

        if (name is null)
        {
            return new WorkParsingFile();
        }

        using Stream? stream = assembly.GetManifestResourceStream(name);

        if (stream is null)
        {
            return new WorkParsingFile();
        }

        try
        {
            return JsonSerializer.Deserialize(
                stream,
                JsonTypeInfoFactory.Readable<WorkParsingFile>(WorkParsingJson.Default))
                ?? new WorkParsingFile();
        }
        catch (JsonException)
        {
            return new WorkParsingFile();
        }
    }
}
