using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Assistant.Prompts;

public class ManuscriptGenreLinkTests
{
    [Fact]
    public void GenreChoicesMirrorTheBuiltInManuscriptPrompts()
    {
        PromptBuiltIns builtIns = new(new RecordingLogger<PromptBuiltIns>());

        (string Key, string Name)[] prompts =
        [
            .. builtIns.Entries
                .Where(entry => PromptCategories.Of(entry.Scope) == PromptCategories.Manuscript)
                .Select(entry => (entry.Key, entry.Title))
        ];

        (string Key, string Name)[] genres =
        [
            .. WorkMaterialFields.Genres.Select(choice => (choice.Key, choice.Name))
        ];

        Assert.Equal(prompts, genres);
    }

    [Fact]
    public void EnablingAGenreTurnsOnOnlyThatManuscriptPrompt()
    {
        using PromptsFixture fixture = new();

        ManuscriptGenreLink link = new(
            fixture.Library,
            fixture.Options,
            new RecordingLogger<ManuscriptGenreLink>());

        link.Enable("Xianxia");

        Assert.True(fixture.Options.Current.IsEnabled("Xianxia"));
        Assert.False(fixture.Options.Current.IsEnabled("Manuscript"));
        Assert.False(fixture.Options.Current.IsEnabled("Dushi"));

        PromptCatalog catalog = new(fixture.Library, fixture.Options);

        Assert.Equal(fixture.BuiltIns.Body("Xianxia").Trim(), catalog.ForDomain("Manuscript"));
    }

    [Fact]
    public void TheTargetWordsComeFromTheSameGenreBodyTheModelReadsAndMoveWhenTheGenreDoes()
    {
        using PromptsFixture fixture = new();

        ManuscriptGenreLink link = new(
            fixture.Library,
            fixture.Options,
            new RecordingLogger<ManuscriptGenreLink>());

        PromptCatalog catalog = new(fixture.Library, fixture.Options);

        link.Enable("Xianxia");

        Assert.Equal(
            PromptSpecs.TargetWords(fixture.BuiltIns.Body("Xianxia")),
            catalog.TargetWords("Manuscript"));

        link.Enable("Duanpianshuangwen");

        Assert.Equal(
            PromptSpecs.TargetWords(fixture.BuiltIns.Body("Duanpianshuangwen")),
            catalog.TargetWords("Manuscript"));
        Assert.Equal(2000, catalog.TargetWords("Manuscript"));
    }

    [Fact]
    public void EveryOneOfTheTwentySixManuscriptKeysTurnsOnAloneAndTurnsTheOthersOff()
    {
        using PromptsFixture fixture = new();

        ManuscriptGenreLink link = new(
            fixture.Library,
            fixture.Options,
            new RecordingLogger<ManuscriptGenreLink>());

        PromptCatalog catalog = new(fixture.Library, fixture.Options);

        string[] keys = [.. Manuscripts(fixture).Select(entry => entry.Key)];

        Assert.Equal(26, keys.Length);
        Assert.Equal(
            [.. WorkMaterialFields.Genres.Select(choice => choice.Key)],
            keys);

        foreach (string key in keys)
        {
            link.Enable(key);

            string[] standing =
            [
                .. keys.Where(candidate => fixture.Options.Current.IsEnabled(candidate))
            ];

            Assert.Equal([key], standing);

            Assert.Equal(fixture.BuiltIns.Body(key).Trim(), catalog.ForDomain(WorkDomains.ManuscriptKey));
            Assert.Equal(
                PromptSpecs.TargetWords(fixture.BuiltIns.Body(key)),
                catalog.TargetWords(WorkDomains.ManuscriptKey));
        }
    }

    [Fact]
    public void TheGenericManuscriptPromptAndAGenreOneNeverHoldTheDomainAtTheSameTime()
    {
        using PromptsFixture fixture = new();

        ManuscriptGenreLink link = new(
            fixture.Library,
            fixture.Options,
            new RecordingLogger<ManuscriptGenreLink>());

        PromptCatalog catalog = new(fixture.Library, fixture.Options);

        string[] genres =
        [
            .. Manuscripts(fixture)
                .Select(entry => entry.Key)
                .Where(key => key != WorkDomains.ManuscriptKey)
        ];

        Assert.Equal(25, genres.Length);

        link.Enable(WorkDomains.ManuscriptKey);

        Assert.True(fixture.Options.Current.IsEnabled(WorkDomains.ManuscriptKey));
        Assert.All(genres, key => Assert.False(fixture.Options.Current.IsEnabled(key)));

        foreach (string key in genres)
        {
            link.Enable(key);

            Assert.False(fixture.Options.Current.IsEnabled(WorkDomains.ManuscriptKey));
            Assert.True(fixture.Options.Current.IsEnabled(key));

            Assert.Equal(fixture.BuiltIns.Body(key).Trim(), catalog.ForDomain(WorkDomains.ManuscriptKey));
            Assert.NotEqual(
                fixture.BuiltIns.Body(WorkDomains.ManuscriptKey).Trim(),
                catalog.ForDomain(WorkDomains.ManuscriptKey));
        }
    }

    [Fact]
    public void TheTargetTheCatalogReadsIsAlwaysTheLineInsideTheGenreThatIsCurrentlyOn()
    {
        using PromptsFixture fixture = new();

        ManuscriptGenreLink link = new(
            fixture.Library,
            fixture.Options,
            new RecordingLogger<ManuscriptGenreLink>());

        PromptCatalog catalog = new(fixture.Library, fixture.Options);

        List<int> seen = [];

        foreach (PromptEntry entry in Manuscripts(fixture))
        {
            link.Enable(entry.Key);

            string body = catalog.ForDomain(WorkDomains.ManuscriptKey);
            int target = catalog.TargetWords(WorkDomains.ManuscriptKey);

            string line = Assert.Single(
                body.Split('\n').Select(row => row.Trim()),
                row => row.StartsWith(PromptSpecs.TargetWordsMarker, StringComparison.Ordinal));

            Assert.Equal(
                line[PromptSpecs.TargetWordsMarker.Length..].Trim(),
                target.ToString(CultureInfo.InvariantCulture));

            Assert.True(target > 0, entry.Key);

            seen.Add(target);
        }

        Assert.Equal(26, seen.Count);
        Assert.True(seen.Distinct().Count() > 1, "26 份正文的目标字数全都一样，换题材那条链等于没动");
    }

    private static IReadOnlyList<PromptEntry> Manuscripts(PromptsFixture fixture)
    {
        return
        [
            .. fixture.BuiltIns.Entries.Where(entry =>
                PromptCategories.Of(entry.Scope) == PromptCategories.Manuscript)
        ];
    }

    [Fact]
    public async Task AnAuthorWhoDeletesTheTargetWordsLineLeavesTheCatalogWithNoTarget()
    {
        using PromptsFixture fixture = new();

        ManuscriptGenreLink link = new(
            fixture.Library,
            fixture.Options,
            new RecordingLogger<ManuscriptGenreLink>());

        PromptCatalog catalog = new(fixture.Library, fixture.Options);

        link.Enable("Xianxia");

        string stripped = string.Join(
            '\n',
            fixture.BuiltIns
                .Body("Xianxia")
                .Split('\n')
                .Where(line => !line.TrimStart().StartsWith(
                    PromptSpecs.TargetWordsMarker,
                    StringComparison.Ordinal)));

        await fixture.Library.SaveAsync(new PromptRecord
        {
            Key = "Xianxia",
            Title = "仙侠",
            Scope = "Manuscript",
            Body = stripped,
            IsBuiltIn = true
        });

        Assert.Equal(0, catalog.TargetWords("Manuscript"));
        Assert.NotEqual(string.Empty, catalog.ForDomain("Manuscript"));
    }

    [Fact]
    public void ADomainWithoutAnyEnabledPromptHasNoTarget()
    {
        using PromptsFixture fixture = new();

        PromptCatalog catalog = new(fixture.Library, fixture.Options);

        Assert.Equal(0, catalog.TargetWords("不存在的域"));
        Assert.Equal(0, catalog.TargetWords(string.Empty));
    }

    [Fact]
    public void AnUnknownGenreLeavesTheEnabledPromptAlone()
    {
        using PromptsFixture fixture = new();

        ManuscriptGenreLink link = new(
            fixture.Library,
            fixture.Options,
            new RecordingLogger<ManuscriptGenreLink>());

        link.Enable("Xianxia");
        link.Enable("NotAGenre");

        Assert.True(fixture.Options.Current.IsEnabled("Xianxia"));
    }
}
