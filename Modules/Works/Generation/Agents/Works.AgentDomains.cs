using System;
using System.Collections.Generic;
using System.Linq;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public static class WorkAgentDomains
{
    public const int Single = 1;

    public const int Many = 8;

    public const int Pace = 3;

    public static IReadOnlyList<string> Keys { get; } =
    [
        WorkDomains.AnalysisKey,
        WorkDomains.MaterialKey,
        WorkDomains.WorldKey,
        WorkDomains.CharacterKey,
        WorkDomains.FactionKey,
        WorkDomains.PlaceKey,
        WorkDomains.PlotKey,
        WorkDomains.OutlineKey,
        WorkDomains.VolumeKey,
        WorkDomains.ChapterKey,
        WorkDomains.BlueprintKey,
        WorkDomains.ManuscriptKey,
        WorkDomains.PolishKey
    ];

    private static readonly Dictionary<string, IReadOnlyList<string>> Prerequisites =
        new(StringComparer.Ordinal)
        {
            [WorkDomains.AnalysisKey] = [],
            [WorkDomains.MaterialKey] = [],
            [WorkDomains.WorldKey] = [],
            [WorkDomains.CharacterKey] = [],
            [WorkDomains.FactionKey] = [],
            [WorkDomains.PlaceKey] = [],
            [WorkDomains.PlotKey] = [],
            [WorkDomains.OutlineKey] = [WorkDomains.PlotKey],
            [WorkDomains.VolumeKey] = [WorkDomains.OutlineKey],
            [WorkDomains.ChapterKey] = [WorkDomains.OutlineKey, WorkDomains.VolumeKey],
            [WorkDomains.BlueprintKey] =
                [WorkDomains.OutlineKey, WorkDomains.VolumeKey, WorkDomains.ChapterKey],
            [WorkDomains.ManuscriptKey] = [],
            [WorkDomains.PolishKey] = []
        };

    public static IReadOnlyList<string> Demands(string domainKey)
    {
        return Prerequisites.TryGetValue(domainKey, out IReadOnlyList<string>? rows) ? rows : [];
    }

    private static readonly Dictionary<string, int> Sizes = new(StringComparer.Ordinal)
    {
        [WorkDomains.AnalysisKey] = Single,
        [WorkDomains.MaterialKey] = Single,
        [WorkDomains.WorldKey] = Many,
        [WorkDomains.CharacterKey] = Many,
        [WorkDomains.FactionKey] = Many,
        [WorkDomains.PlaceKey] = Many,
        [WorkDomains.PlotKey] = Many,
        [WorkDomains.OutlineKey] = Single,
        [WorkDomains.VolumeKey] = Many,
        [WorkDomains.ChapterKey] = Many,
        [WorkDomains.BlueprintKey] = Many,
        [WorkDomains.ManuscriptKey] = Single,
        [WorkDomains.PolishKey] = Single
    };

    private static readonly Dictionary<string, int> Paces = new(StringComparer.Ordinal)
    {
        [WorkDomains.WorldKey] = Pace,
        [WorkDomains.CharacterKey] = Pace,
        [WorkDomains.FactionKey] = Pace,
        [WorkDomains.PlaceKey] = Pace,
        [WorkDomains.PlotKey] = Pace
    };

    private static readonly Dictionary<string, AgentLane> Lanes = new(StringComparer.Ordinal)
    {
        [WorkDomains.PolishKey] = AgentLane.Polish
    };

    public static AgentLane Lane(string domainKey)
    {
        return Lanes.TryGetValue(domainKey, out AgentLane lane) ? lane : AgentLane.Structured;
    }

    public static IReadOnlyList<string> Requires(string domainKey)
    {
        return WorkDomains.Requires(domainKey);
    }

    private static readonly Dictionary<string, IReadOnlyList<string>> Downstreams = Reverse();

    public static IReadOnlyList<string> Downstream(string domainKey)
    {
        return Downstreams.TryGetValue(domainKey, out IReadOnlyList<string>? rows) ? rows : [];
    }

    private static Dictionary<string, IReadOnlyList<string>> Reverse()
    {
        Dictionary<string, List<string>> found = new(StringComparer.Ordinal);

        foreach (string key in Keys)
        {
            if (WorkDomains.Find(key)?.BranchKey != WorkDomains.DesignBranch)
            {
                continue;
            }

            foreach (string required in Requires(key))
            {
                if (!found.TryGetValue(required, out List<string>? rows))
                {
                    rows = [];
                    found[required] = rows;
                }

                rows.Add(key);
            }
        }

        Dictionary<string, IReadOnlyList<string>> reversed = new(StringComparer.Ordinal);

        foreach ((string key, List<string> rows) in found)
        {
            reversed[key] = [.. rows];
        }

        return reversed;
    }

    public static int Batch(string domainKey)
    {
        return Sizes.TryGetValue(domainKey, out int size) ? size : Single;
    }

    public static int Stride(string domainKey)
    {
        if (WorkSchemas.Allotted(domainKey))
        {
            return int.MaxValue;
        }

        int ceiling = Batch(domainKey);

        return Paces.TryGetValue(domainKey, out int pace) ? Math.Min(pace, ceiling) : ceiling;
    }
}

public sealed class WorkPromptDomains : IPromptDomainCatalog
{
    public IReadOnlyList<PromptDomainInfo> Domains { get; } =
    [
        .. WorkAgentDomains.Keys.Select(key =>
            new PromptDomainInfo(key, WorkDomains.Find(key)?.Name ?? key))
    ];
}
