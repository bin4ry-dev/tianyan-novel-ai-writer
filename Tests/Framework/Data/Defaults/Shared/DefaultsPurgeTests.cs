using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Data.Defaults;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using Xunit;

namespace TY.Tests.Framework.Data.Defaults;

public class DefaultsPurgeTests
{
    [Fact]
    public void 清理只列出作品以外的四个存储区域()
    {
        using CacheWorkspace workspace = new();
        DefaultsPurge purge = new(workspace.Paths, NullLogger<DefaultsPurge>.Instance);

        string[] keys = [.. purge.Areas().Select(area => area.Key)];

        Assert.Equal(
            [
                PurgeAreas.Framework,
                PurgeAreas.Modules,
                PurgeAreas.Services,
                PurgeAreas.Log
            ],
            keys);

        Assert.All(purge.Areas(), area => Assert.Equal(
            Path.Combine(workspace.Root, area.Key),
            area.Root));
    }

    [Fact]
    public async Task PurgingAnAreaEmptiesItButKeepsTheTopLevelFolder()
    {
        using CacheWorkspace workspace = new();
        DefaultsPurge purge = new(workspace.Paths, NullLogger<DefaultsPurge>.Instance);

        workspace.Write(workspace.Root, @"Framework\Appearance\Themes\Settings\主题.json", "{}");
        workspace.Write(workspace.Root, @"Modules\Assistant\Prompts\Settings\提示词.json", "{}");
        workspace.Write(workspace.Root, @"Projects\书\章.txt", "正文");
        workspace.Write(workspace.Root, @"Log\天衍.log", "日志");

        Assert.Empty(purge.Children("Projects"));
        Assert.Empty(purge.Children(@"Framework\..\Projects"));

        PurgeResult result = await purge.PurgeAsync(
            Keys(PurgeAreas.Framework, "Projects", @"Framework\..\Projects"),
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal(1, result.Areas);
        Assert.Equal(0, result.Skipped);

        Assert.True(Directory.Exists(Path.Combine(workspace.Root, PurgeAreas.Framework)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(workspace.Root, PurgeAreas.Framework)));
        Assert.Equal("正文", File.ReadAllText(Path.Combine(workspace.Root, @"Projects\书\章.txt")));

        Assert.True(File.Exists(Path.Combine(workspace.Root, @"Modules\Assistant\Prompts\Settings\提示词.json")));
        Assert.True(File.Exists(Path.Combine(workspace.Root, @"Log\天衍.log")));
    }

    [Fact]
    public void ChildrenListsTheImmediateEntriesOfAnArea()
    {
        using CacheWorkspace workspace = new();
        DefaultsPurge purge = new(workspace.Paths, NullLogger<DefaultsPurge>.Instance);

        workspace.Write(workspace.Root, @"Framework\Appearance\keep.txt", "x");
        workspace.Write(workspace.Root, @"Framework\General\keep.txt", "x");
        workspace.Write(workspace.Root, @"Framework\顶层.txt", "x");

        IReadOnlyList<string> children = purge.Children(PurgeAreas.Framework);

        Assert.Equal(["Appearance", "General", "顶层.txt"], children);
    }

    [Fact]
    public void ChildrenOfAMissingAreaIsEmpty()
    {
        using CacheWorkspace workspace = new();
        DefaultsPurge purge = new(workspace.Paths, NullLogger<DefaultsPurge>.Instance);

        Assert.Empty(purge.Children(PurgeAreas.Services));
    }

    [Fact]
    public async Task PurgingAMissingAreaIsANoOp()
    {
        using CacheWorkspace workspace = new();
        DefaultsPurge purge = new(workspace.Paths, NullLogger<DefaultsPurge>.Instance);

        PurgeResult result = await purge.PurgeAsync(
            Keys(PurgeAreas.Services),
            null,
            CancellationToken.None);

        Assert.Equal(0, result.Areas);
        Assert.Equal(0, result.Skipped);
    }

    private static IReadOnlySet<string> Keys(params string[] keys)
    {
        return keys.ToHashSet();
    }
}
