using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Assistant.Models;
using global::TY.Modules.Assistant.Skills;
using Xunit;

namespace TY.Tests.Modules.Assistant.Skills;

public class SkillsLibraryTests
{
    [Fact]
    public async Task TheListStartsEmptyBecauseNoPackShipsWithTheVersionAnyMore()
    {
        using SkillsFixture fixture = new();

        var packs = await fixture.Library.ListAsync();

        Assert.Empty(packs);
    }

    [Fact]
    public async Task EditingAPackOfYourOwnRewritesThatOneAndNothingElse()
    {
        using SkillsFixture fixture = new();

        SkillPack first = await fixture.Library.CreateAsync("我的技能包");

        await fixture.Library.CreateAsync("另一个");

        await fixture.Library.SaveAsync(first with
        {
            Purpose = ModelPurpose.Structured,
            Output = SkillOutput.Structured
        });

        var after = await fixture.Library.ListAsync();
        SkillPack edited = after.First(pack => pack.Key == first.Key);

        Assert.Equal(2, after.Count);
        Assert.False(edited.IsBuiltIn);
        Assert.Equal(ModelPurpose.Structured, edited.Purpose);
        Assert.Equal(SkillOutput.Structured, edited.Output);
        Assert.Equal("另一个", after.First(pack => pack.Key != first.Key).Title);
    }

    [Fact]
    public async Task UserPacksGetAsciiKeysInSequenceAndCanBeDeleted()
    {
        using SkillsFixture fixture = new();

        SkillPack first = await fixture.Library.CreateAsync("我的技能包");
        SkillPack second = await fixture.Library.CreateAsync("另一个");

        Assert.Equal("User-0001", first.Key);
        Assert.Equal("User-0002", second.Key);

        Assert.True(await fixture.Library.TryDeleteAsync(first.Key));

        var packs = await fixture.Library.ListAsync();

        Assert.Single(packs, pack => !pack.IsBuiltIn);
    }

    [Fact]
    public async Task TheUserFolderSitsUnderTheDataZoneSoBackupCanTakeIt()
    {
        using SkillsFixture fixture = new();

        await fixture.Library.CreateAsync("我的技能包");

        string expected = Path.Combine(
            fixture.Paths.GetFeaturePath(StorageLayer.Modules, SkillLibrary.FeaturePath, StorageZone.Data),
            SkillLibrary.FolderName);

        Assert.Equal(expected, fixture.Library.RootPath);
        Assert.True(Directory.Exists(expected));
    }

    [Fact]
    public async Task WritesGoThroughTheAtomicStore()
    {
        using SkillsFixture fixture = new();

        SkillPack pack = await fixture.Library.CreateAsync("我的技能包");

        Assert.Contains(fixture.Store.Writes, path => path.EndsWith(pack.Key + ".json", StringComparison.Ordinal));
    }
}
