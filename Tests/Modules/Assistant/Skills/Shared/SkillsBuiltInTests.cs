using System;
using System.Linq;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Modules.Assistant.Skills;
using Xunit;

namespace TY.Tests.Modules.Assistant.Skills;

public class SkillsBuiltInTests
{
    [Fact]
    public void NoSkillPackShipsWithTheVersionAnyMore()
    {
        using SkillsFixture fixture = new();

        Assert.Empty(fixture.BuiltIns.Packs);
        Assert.Null(fixture.BuiltIns.Find("Main"));
    }

    [Fact]
    public void TheTableItselfIsStillInTheAssemblySoBuiltInsCanComeBack()
    {
        using SkillsFixture fixture = new();

        Assert.NotNull(typeof(SkillBuiltIns).Assembly
            .GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(SkillBuiltIns.TableSuffix, StringComparison.Ordinal)));

        Assert.Empty(fixture.BuiltIns.Packs);
        Assert.Empty(fixture.BuiltInLog.Messages);
    }

    [Fact]
    public void EveryPackNamesOneOfTheTwoPromptBucketsAndThatBucketHasPrompts()
    {
        using SkillsFixture fixture = new();

        foreach (SkillPack pack in fixture.BuiltIns.Packs)
        {
            Assert.True(
                PromptScopes.IsSelectable(pack.PromptScope),
                $"{pack.Key} 的提示词档不在两档里：{pack.PromptScope}");

            Assert.NotEqual(string.Empty, fixture.Scoped(pack.PromptScope));
        }
    }

    [Fact]
    public void EveryChildKeyPointsAtAnotherPack()
    {
        using SkillsFixture fixture = new();

        foreach (SkillPack pack in fixture.BuiltIns.Packs)
        {
            foreach (string child in pack.Children)
            {
                Assert.NotNull(fixture.BuiltIns.Find(child));
            }
        }
    }

    [Fact]
    public void KeysAreAsciiAndUniqueAndOrdered()
    {
        using SkillsFixture fixture = new();

        string[] keys = [.. fixture.BuiltIns.Packs.Select(pack => pack.Key)];

        Assert.Equal(keys.Length, keys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(keys, key => Assert.All(key, character => Assert.True(char.IsAscii(character))));

        int[] orders = [.. fixture.BuiltIns.Packs.Select(pack => pack.Order)];

        Assert.Equal(orders.OrderBy(order => order), orders);
    }

    [Fact]
    public void OrchestrationsThatNeedChildrenDeclareThem()
    {
        using SkillsFixture fixture = new();

        foreach (SkillPack pack in fixture.BuiltIns.Packs.Where(pack => pack.NeedsChildren))
        {
            Assert.NotEmpty(pack.Children);
        }
    }

    [Fact]
    public void StructuredPacksNameTheDomainTheyWriteBackInto()
    {
        using SkillsFixture fixture = new();

        foreach (SkillPack pack in fixture.BuiltIns.Packs
            .Where(pack => pack.Output == SkillOutput.Structured && !pack.NeedsChildren))
        {
            Assert.NotEqual(string.Empty, pack.Domain);
        }
    }
}
