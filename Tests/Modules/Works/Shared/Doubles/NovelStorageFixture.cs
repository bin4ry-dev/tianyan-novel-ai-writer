using System.IO;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public sealed class NovelStorageFixture
{
    public const string WorkId = "Work-0001";
    private readonly string _seed;
    private readonly SortedDictionary<string, string> _original;

    public NovelStorageFixture(string seed, string root)
    {
        _seed = Path.TrimEndingDirectorySeparator(Path.GetFullPath(seed));
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        Assert.False(Root.Equals(_seed, StringComparison.OrdinalIgnoreCase));
        Assert.False(Root.StartsWith(_seed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        Assert.False(_seed.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        Assert.False(Directory.Exists(Root));
        Assert.True(File.Exists(Path.Combine(_seed, "Projects", WorkId, "Work.json")));
        _original = Hashes(_seed);

        foreach (string relative in _original.Keys)
        {
            string target = Path.Combine(Root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(_seed, relative), target, false);
        }

        Assert.Equal(_original, Hashes(Root));
        Paths = new StoragePathHelper(Root, true);
        Layout = new WorkLayout(() => Paths.ProjectsRoot, () => Paths.GetFeaturePath(StorageLayer.Modules, WorkLayout.FeaturePath, StorageZone.Cache));
        Store = new JsonStore();
        Storage = new WorkStorage(Layout, Store);
        WorkScaleStore scale = new(Layout, Storage, Store, TimeProvider.System, NullLogger<WorkScaleStore>.Instance);
        WorkPositions positions = new(Storage, scale, Store, NullLogger<WorkPositions>.Instance);
        Manuscript = new WorkManuscript(Storage, TimeProvider.System, positions, NullLogger<WorkManuscript>.Instance, Store);
    }

    public string Root { get; }

    public StoragePathHelper Paths { get; }

    public WorkLayout Layout { get; }

    public JsonStore Store { get; }

    public WorkStorage Storage { get; }

    public WorkManuscript Manuscript { get; }

    public WorkIndexEntry[] Chapters => [.. Storage.Entries(WorkId, WorkDomains.ChapterKey).OrderBy(row => row.Number)];

    public void VerifySeed() => Assert.Equal(_original, Hashes(_seed));

    public static SortedDictionary<string, string> Hashes(string root)
    {
        SortedDictionary<string, string> result = new(StringComparer.Ordinal);

        foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            using FileStream stream = File.OpenRead(path);
            result.Add(Path.GetRelativePath(root, path), Convert.ToHexString(SHA256.HashData(stream)));
        }

        return result;
    }
}
