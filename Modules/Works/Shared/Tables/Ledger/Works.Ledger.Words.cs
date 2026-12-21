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
[JsonSerializable(typeof(WorkLedgerWordFile))]
internal sealed partial class WorkLedgerWordJson : JsonSerializerContext
{
}

internal sealed record WorkLedgerWordFile
{
    public int Version { get; init; }

    public WorkLedgerImportanceWords? Importance { get; init; }

    public IReadOnlyList<string>? Refusals { get; init; }

    public IReadOnlyList<WorkLedgerColorRow>? Colors { get; init; }
}

internal sealed record WorkLedgerImportanceWords
{
    public IReadOnlyList<string>? Critical { get; init; }

    public IReadOnlyList<string>? Important { get; init; }
}

public sealed record WorkLedgerColorRow
{
    public string Tier { get; init; } = string.Empty;

    public IReadOnlyList<string> Writings { get; init; } = [];
}

public static class WorkLedgerWords
{
    public const string ResourceSuffix = "Works.Resources.Ledger.json";

    public const string UnknownColor = "";

    private static readonly JsonTypeInfo<WorkLedgerWordFile> TypeInfo =
        JsonTypeInfoFactory.Readable<WorkLedgerWordFile>(WorkLedgerWordJson.Default);

    private static readonly WorkLedgerWordFile File = Read();

    public static IReadOnlyList<string> Critical { get; } = File.Importance?.Critical ?? [];

    public static IReadOnlyList<string> Important { get; } = File.Importance?.Important ?? [];

    public static IReadOnlyList<WorkLedgerColorRow> Colors { get; } = File.Colors ?? [];

    public static IReadOnlyList<string> Refusals { get; } = File.Refusals ?? [];

    public static bool Refused(string text)
    {
        return text.Length > 0 && Hit(Refusals, text);
    }

    public static WorkLedgerImportance Weigh(string text)
    {
        if (text.Length == 0)
        {
            return WorkLedgerImportance.Normal;
        }

        if (Hit(Critical, text))
        {
            return WorkLedgerImportance.Critical;
        }

        return Hit(Important, text) ? WorkLedgerImportance.Important : WorkLedgerImportance.Normal;
    }

    public static string Tier(string text)
    {
        string tier = UnknownColor;
        int longest = 0;

        foreach (WorkLedgerColorRow row in Colors)
        {
            foreach (string writing in row.Writings)
            {
                if (writing.Length > longest && text.Contains(writing, StringComparison.Ordinal))
                {
                    tier = row.Tier;
                    longest = writing.Length;
                }
            }
        }

        return tier;
    }

    public static bool Agree(string left, string right)
    {
        string first = Tier(left);
        string second = Tier(right);

        return first.Length == 0 || second.Length == 0 || string.Equals(first, second, StringComparison.Ordinal);
    }

    private static bool Hit(IReadOnlyList<string> words, string text)
    {
        for (int index = 0; index < words.Count; index++)
        {
            if (text.Contains(words[index], StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static WorkLedgerWordFile Read()
    {
        Assembly assembly = typeof(WorkLedgerWords).Assembly;

        string? name = assembly
            .GetManifestResourceNames()
            .FirstOrDefault(candidate => candidate.EndsWith(ResourceSuffix, StringComparison.Ordinal));

        if (name is null)
        {
            throw new InvalidOperationException($"账本词表不在程序集里：{ResourceSuffix}");
        }

        using Stream stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"账本词表读不出来：{ResourceSuffix}");

        return JsonSerializer.Deserialize(stream, TypeInfo)
            ?? throw new InvalidOperationException($"账本词表是空的：{ResourceSuffix}");
    }
}
