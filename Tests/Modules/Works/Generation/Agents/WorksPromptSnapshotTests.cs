using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksPromptSnapshotTests
{
    private static readonly WorkSchemas Schemas = new(NullLogger<WorkSchemas>.Instance);

    private static IReadOnlyList<string> Callable { get; } = WorkAgentDomains.Keys;

    private static string Snapshot(string domainKey, string craft = "")
    {
        return AgentComposer.Instruct(
            Schemas.Instructions(domainKey),
            craft,
            Schemas.OutputContract(domainKey));
    }

    [Fact]
    public void EveryCallableDomainComesOutAsARolePlusAnOutputContractAndNothingElse()
    {
        foreach (string key in Callable)
        {
            string snapshot = Snapshot(key);

            Assert.StartsWith("<role>", snapshot, StringComparison.Ordinal);
            Assert.EndsWith("</output_contract>", snapshot, StringComparison.Ordinal);
            Assert.Equal(1, Occurrences(snapshot, "<role>"));
            Assert.Equal(1, Occurrences(snapshot, "</role>"));
            Assert.Equal(1, Occurrences(snapshot, "<output_contract>"));
            Assert.Equal(1, Occurrences(snapshot, "</output_contract>"));
            Assert.DoesNotContain("{0}", snapshot, StringComparison.Ordinal);
            Assert.DoesNotContain("{1}", snapshot, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void NoDomainSnapshotAsksForAFieldThatBelongsToAnotherDomain()
    {
        List<string> offenders = [];

        foreach (string key in Callable)
        {
            string snapshot = Snapshot(key);

            string[] mine =
            [
                .. WorkFields.For(key).Select(row => row.Key),
                .. WorkFields.For(key).SelectMany(row => row.Children).Select(child => child.Key)
            ];

            foreach (string other in Callable.Where(candidate => candidate != key))
            {
                foreach (WorkFieldRow row in WorkFields.Filled(other, WorkFieldFill.Generated))
                {
                    if (mine.Contains(row.Key, StringComparer.Ordinal) || row.Key.Length < 6)
                    {
                        continue;
                    }

                    if (Asked(snapshot, row.Key))
                    {
                        offenders.Add($"{key} 的快照里出现了 {other} 的字段 {row.Key}");
                    }
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void EveryGeneratedFieldOfADomainIsNamedInThatDomainsOwnSnapshot()
    {
        List<string> missing = [];

        foreach (string key in Callable.Where(key => !WorkDomains.WritesProse(key)))
        {
            string snapshot = Snapshot(key);

            foreach (WorkFieldRow row in WorkFields.Filled(key, WorkFieldFill.Generated))
            {
                if (!snapshot.Contains(row.Key, StringComparison.Ordinal))
                {
                    missing.Add($"{key}.{row.Key}");
                }
            }
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void NoSnapshotCarriesAFieldNameThatTheTablesNoLongerDeclare()
    {
        string[] retired =
        [
            "TargetWords",
            "WordCount",
            "ChapterWords",
            "SourceText",
            "ProseBody"
        ];

        foreach (string key in Callable)
        {
            string snapshot = Snapshot(key);

            foreach (string gone in retired)
            {
                Assert.DoesNotContain(gone, snapshot, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void TheSystemFilledFieldsAreNeverAskedForInAnySnapshot()
    {
        List<string> offenders = [];

        foreach (string key in Callable)
        {
            string snapshot = Snapshot(key);

            foreach (WorkFieldRow row in WorkFields.Filled(key, WorkFieldFill.System))
            {
                if (Asked(snapshot, row.Key))
                {
                    offenders.Add($"{key} 的快照里要求模型填系统字段 {row.Key}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void OnlyTheWritingDomainsCarryThePrerequisiteLineAndEachNamesItsOwn()
    {
        foreach (string key in Callable)
        {
            string snapshot = Snapshot(key);
            IReadOnlyList<string> demanded = WorkAgentDomains.Demands(key);

            if (demanded.Count == 0)
            {
                Assert.DoesNotContain("硬前置", snapshot, StringComparison.Ordinal);

                continue;
            }

            Assert.Equal(1, Occurrences(snapshot, "硬前置"));

            foreach (string required in demanded)
            {
                Assert.Contains(Schemas.Describe(required), snapshot, StringComparison.Ordinal);
            }

            foreach (string free in Callable.Where(candidate =>
                WorkAgentDomains.Demands(candidate).Count == 0
                && !demanded.Contains(candidate, StringComparer.Ordinal)
                && candidate != key))
            {
                Assert.DoesNotContain(
                    "硬前置：" + Schemas.Describe(free),
                    snapshot,
                    StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void TheManuscriptSnapshotNamesTheTargetOnlyInsideTheGenreBodyAndNeverRendersItItself()
    {
        string genre = BuiltIn("Lingyi");

        Assert.Equal(1, Occurrences(genre, PromptSpecs.TargetWordsMarker));
        Assert.True(PromptSpecs.TargetWords(genre) > 0);

        string snapshot = Snapshot(WorkDomains.ManuscriptKey, genre);

        Assert.Equal(1, Occurrences(snapshot, PromptSpecs.TargetWordsMarker));
        Assert.Equal(0, Occurrences(snapshot, "目标字数："));
        Assert.DoesNotContain("目标字数:", snapshot, StringComparison.Ordinal);

        Assert.Equal(
            PromptSpecs.TargetWords(genre).ToString(CultureInfo.InvariantCulture),
            Numbered(snapshot, PromptSpecs.TargetWordsMarker));

        Assert.Contains(WorkChanges.TextField, snapshot, StringComparison.Ordinal);
        Assert.Contains(WorkChanges.ChangesField, snapshot, StringComparison.Ordinal);
    }

    [Fact]
    public void TheManuscriptSnapshotRendersTheProseGateFromTheCodeConstants()
    {
        string snapshot = Snapshot(WorkDomains.ManuscriptKey, BuiltIn("Lingyi"));

        Assert.Contains(
            Percent(WorkLedgerThresholds.WordCountFloorPercent),
            snapshot,
            StringComparison.Ordinal);

        Assert.Contains(
            Percent(WorkLedgerThresholds.WordCountCeilingPercent),
            snapshot,
            StringComparison.Ordinal);

        Assert.DoesNotContain("两成", snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("0.85", snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("1.25", snapshot, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePolishSnapshotNamesItsOwnRoleAndAsksForBareProseNotJson()
    {
        string snapshot = Snapshot(WorkDomains.PolishKey);

        Assert.NotEmpty(Schemas.Instructions(WorkDomains.PolishKey));
        Assert.NotEmpty(Schemas.OutputContract(WorkDomains.PolishKey));

        Assert.Contains(Schemas.Describe(WorkDomains.PolishKey), snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain(WorkChanges.ChangesField, snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("SubmitEntry", snapshot, StringComparison.Ordinal);

        Assert.Contains(
            Percent(WorkLedgerThresholds.PolishFloorPercent),
            snapshot,
            StringComparison.Ordinal);

        Assert.Contains(
            Percent(WorkLedgerThresholds.PolishCeilingPercent),
            snapshot,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ThePolishTaskRendersBothGatesFromTheSameConstantsTheReviewUses()
    {
        string words = WorkInjectionTask.Gated(Schemas.Labels.PolishWords);
        string target = WorkInjectionTask.Gated(Schemas.Labels.PolishTarget);

        Assert.Contains(
            Percent(WorkLedgerThresholds.PolishFloorPercent),
            words,
            StringComparison.Ordinal);

        Assert.Contains(
            Percent(WorkLedgerThresholds.PolishCeilingPercent),
            words,
            StringComparison.Ordinal);

        Assert.Contains(
            Percent(WorkLedgerThresholds.WordCountFloorPercent),
            target,
            StringComparison.Ordinal);

        Assert.Contains(
            Percent(WorkLedgerThresholds.WordCountCeilingPercent),
            target,
            StringComparison.Ordinal);

        Assert.DoesNotContain("{0}", words, StringComparison.Ordinal);
        Assert.DoesNotContain("{1}", target, StringComparison.Ordinal);
        Assert.DoesNotContain("±5%", words, StringComparison.Ordinal);
        Assert.DoesNotContain("±5%", BuiltIn("Polish"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheCraftLayerLandsInsideTheRoleAndNeverInsideTheOutputContract()
    {
        const string craft = "这是题材手法层的一行。";

        string snapshot = Snapshot(WorkDomains.CharacterKey, craft);

        int role = snapshot.IndexOf("</role>", StringComparison.Ordinal);
        int found = snapshot.IndexOf(craft, StringComparison.Ordinal);

        Assert.True(found > 0);
        Assert.True(found < role);
        Assert.Contains(Schemas.Instructions(WorkDomains.CharacterKey), snapshot, StringComparison.Ordinal);
    }

    private static bool Asked(string snapshot, string fieldKey)
    {
        int index = snapshot.IndexOf(fieldKey + "（", StringComparison.Ordinal);

        while (index >= 0)
        {
            if (index == 0 || !char.IsAsciiLetter(snapshot[index - 1]))
            {
                return true;
            }

            index = snapshot.IndexOf(
                fieldKey + "（",
                index + fieldKey.Length,
                StringComparison.Ordinal);
        }

        return false;
    }

    private static readonly PromptBuiltIns Prompts = new(NullLogger<PromptBuiltIns>.Instance);

    private static string BuiltIn(string key)
    {
        string body = Prompts.Body(key);

        Assert.NotEmpty(body);

        return body;
    }

    private static string Percent(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture) + "%";
    }

    private static string Numbered(string body, string marker)
    {
        int index = body.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        int start = index;

        while (index < body.Length && char.IsAsciiDigit(body[index]))
        {
            index++;
        }

        return body[start..index];
    }

    private static int Occurrences(string body, string needle)
    {
        int found = 0;
        int index = body.IndexOf(needle, StringComparison.Ordinal);

        while (index >= 0)
        {
            found++;
            index = body.IndexOf(needle, index + needle.Length, StringComparison.Ordinal);
        }

        return found;
    }
}
