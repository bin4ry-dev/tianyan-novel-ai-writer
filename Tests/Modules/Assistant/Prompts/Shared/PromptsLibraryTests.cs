using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Assistant.Prompts;
using Xunit;

namespace TY.Tests.Modules.Assistant.Prompts;

public class PromptsLibraryTests
{
    [Fact]
    public async Task TheListStartsAsTheBuiltInsWithTheirBodies()
    {
        using PromptsFixture fixture = new();

        var records = await fixture.Library.ListAsync();

        Assert.Equal(fixture.BuiltIns.Entries.Count, records.Count);
        Assert.All(records, record => Assert.True(record.IsBuiltIn));
        Assert.All(records, record => Assert.False(string.IsNullOrWhiteSpace(record.Body)));
    }

    [Fact]
    public async Task EditingABuiltInStoresAnOverrideThatWins()
    {
        using PromptsFixture fixture = new();

        var before = await fixture.Library.ListAsync();
        PromptRecord builtIn = before.First(record => record.Key == "Character");

        await fixture.Library.SaveAsync(builtIn with { Body = "我自己的写法" });

        var after = await fixture.Library.ListAsync();
        PromptRecord edited = after.First(record => record.Key == "Character");

        Assert.True(edited.IsBuiltIn);
        Assert.True(edited.IsOverridden);
        Assert.Equal("我自己的写法", edited.Body);
        Assert.Equal(before.Count, after.Count);
    }

    [Fact]
    public async Task RestoringDeletesTheOverrideAndBringsTheShippedBodyBack()
    {
        using PromptsFixture fixture = new();

        var before = await fixture.Library.ListAsync();
        PromptRecord builtIn = before.First(record => record.Key == "Character");

        await fixture.Library.SaveAsync(builtIn with { Body = "我自己的写法" });

        Assert.True(await fixture.Library.TryDeleteAsync("Character"));

        var after = await fixture.Library.ListAsync();
        PromptRecord restored = after.First(record => record.Key == "Character");

        Assert.False(restored.IsOverridden);
        Assert.Equal(builtIn.Body, restored.Body);
    }

    [Fact]
    public async Task UserPromptsGetAsciiKeysInSequence()
    {
        using PromptsFixture fixture = new();

        PromptRecord first = await fixture.Library.CreateAsync("我的提示词");
        PromptRecord second = await fixture.Library.CreateAsync("另一条");

        Assert.Equal("User-0001", first.Key);
        Assert.Equal("User-0002", second.Key);

        var records = await fixture.Library.ListAsync();

        Assert.Equal(2, records.Count(record => !record.IsBuiltIn));
    }

    [Fact]
    public async Task DeletingAUserPromptRemovesItsFileAndItsBackup()
    {
        using PromptsFixture fixture = new();

        PromptRecord record = await fixture.Library.CreateAsync("我的提示词");

        await fixture.Library.SaveAsync(record with { Body = "第二版" });

        Assert.True(await fixture.Library.TryDeleteAsync(record.Key));

        Assert.Empty(Directory.GetFiles(fixture.Library.RootPath));
        Assert.DoesNotContain(
            await fixture.Library.ListAsync(),
            candidate => candidate.Key == record.Key);
    }

    [Fact]
    public async Task WritesGoThroughTheAtomicStore()
    {
        using PromptsFixture fixture = new();

        PromptRecord record = await fixture.Library.CreateAsync("我的提示词");

        Assert.Contains(fixture.Store.Writes, path => path.EndsWith(record.Key + ".json", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DisablingABuiltInIsRememberedWithoutTouchingTheBuiltInItself()
    {
        using PromptsFixture fixture = new();

        await fixture.Options.SaveAsync(new PromptsOptions
        {
            States = [new PromptState { Key = "World", IsEnabled = false }]
        });

        var records = await fixture.Library.ListAsync();

        Assert.False(records.First(record => record.Key == "World").IsEnabled);
        Assert.True(records.First(record => record.Key == "Character").IsEnabled);
        Assert.Empty(Directory.GetFiles(fixture.Library.RootPath));
    }

    [Fact]
    public async Task TheUserFolderSitsUnderTheDataZoneSoBackupCanTakeIt()
    {
        using PromptsFixture fixture = new();

        await fixture.Library.CreateAsync("我的提示词");

        string expected = Path.Combine(
            fixture.Paths.GetFeaturePath(StorageLayer.Modules, PromptLibrary.FeaturePath, StorageZone.Data),
            PromptLibrary.FolderName);

        Assert.Equal(expected, fixture.Library.RootPath);
        Assert.True(Directory.Exists(expected));
    }

    [Fact]
    public void TheCatalogReturnsTheEnabledDomainCraft()
    {
        using PromptsFixture fixture = new();

        PromptCatalog catalog = new(fixture.Library, fixture.Options);

        Assert.False(string.IsNullOrWhiteSpace(catalog.ForDomain("Character")));
        Assert.Equal(string.Empty, catalog.ForDomain("不存在的域"));
    }

    [Fact]
    public async Task TheCatalogRevisionMovesWhenPromptsChange()
    {
        using PromptsFixture fixture = new();

        PromptCatalog catalog = new(fixture.Library, fixture.Options);

        int before = catalog.Revision;

        await fixture.Library.CreateAsync("我的角色手法", "Character", "自己的写法");

        Assert.True(catalog.Revision > before);
    }
}
