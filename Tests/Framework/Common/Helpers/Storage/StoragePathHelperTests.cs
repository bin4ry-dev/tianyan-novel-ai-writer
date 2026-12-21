using System;
using System.IO;
using global::TY.Framework.Common.Helpers.Storage;
using Xunit;

namespace TY.Tests.Framework.Common.Helpers.Storage;

public class StoragePathHelperTests : IDisposable
{
    private readonly string _root;

    private readonly StoragePathHelper _helper;

    public StoragePathHelperTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _helper = new StoragePathHelper(_root, true);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void FeaturePathMirrorsCodePathAndIsCreated()
    {
        string path = _helper.GetFeaturePath(StorageLayer.Framework, @"UI\Shell", StorageZone.Settings);

        Assert.Equal(Path.Combine(_root, "Framework", "UI", "Shell", "Settings"), path);
        Assert.True(Directory.Exists(path));
    }

    [Fact]
    public void ModulesLayerUsesItsOwnPartition()
    {
        string path = _helper.GetFeaturePath(StorageLayer.Modules, "Works", StorageZone.Data);

        Assert.Equal(Path.Combine(_root, "Modules", "Works", "Data"), path);
    }

    [Fact]
    public void EveryLayerRootHangsDirectlyOffTheStorageRoot()
    {
        foreach (StorageLayer layer in Enum.GetValues<StorageLayer>())
        {
            string path = _helper.GetLayerRoot(layer);

            Assert.Equal(Path.Combine(_root, layer.ToString()), path);
            Assert.True(Directory.Exists(path));
            Assert.Same(path, _helper.GetLayerRoot(layer));
        }
    }

    [Fact]
    public void ProjectsAndLogSitAtTopLevel()
    {
        Assert.Equal(Path.Combine(_root, "Projects"), _helper.ProjectsRoot);
        Assert.Equal(Path.Combine(_root, "Log"), _helper.LogRoot);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"..\越界")]
    [InlineData(@"UI\..\..\越界")]
    [InlineData(@"C:\绝对路径")]
    [InlineData(@"UI\\")]
    public void InvalidFeaturePathIsRejected(string featurePath)
    {
        Assert.Throws<ArgumentException>(() =>
            _helper.GetFeaturePath(StorageLayer.Framework, featurePath, StorageZone.Settings));
    }

    [Fact]
    public void RepeatedFeaturePathLookupsReuseTheSameResolvedPath()
    {
        string first = _helper.GetFeaturePath(StorageLayer.Framework, @"UI\Shell", StorageZone.Settings);
        string second = _helper.GetFeaturePath(StorageLayer.Framework, @"UI\Shell", StorageZone.Settings);

        Assert.Same(first, second);
        Assert.Same(_helper.LogRoot, _helper.LogRoot);
        Assert.Same(_helper.ProjectsRoot, _helper.ProjectsRoot);
    }

    [Fact]
    public void RootOverrideTakesPriority()
    {
        string overridden = Path.Combine(_root, "被覆盖");
        Environment.SetEnvironmentVariable(StoragePathHelper.RootOverrideVariable, overridden);

        try
        {
            StoragePathHelper helper = StoragePathHelper.CreateDefault();

            Assert.Equal(overridden, helper.Root);
            Assert.True(helper.IsPortable);
        }
        finally
        {
            Environment.SetEnvironmentVariable(StoragePathHelper.RootOverrideVariable, null);
        }
    }

    [Fact]
    public void InstalledMarkerPutsDataBesideTheProgramFolderEvenWhenTheProgramFolderIsWritable()
    {
        string install = Path.Combine(_root, "安装目录");
        string program = Directory.CreateDirectory(Path.Combine(install, "App")).FullName;
        string local = Path.Combine(_root, "本地数据");
        File.WriteAllText(Path.Combine(program, StoragePathHelper.InstalledMarkerName), string.Empty);

        StoragePathHelper helper = StoragePathHelper.Resolve(null, program + Path.DirectorySeparatorChar, local);

        Assert.False(helper.IsPortable);
        Assert.Equal(Path.Combine(install, "Storage"), helper.Root);
        Assert.True(Directory.Exists(helper.Root));
        Assert.False(Directory.Exists(local));
    }

    [Fact]
    public void InstalledModeFallsBackToLocalAppDataWhenTheInstallDirectoryCannotHoldData()
    {
        string install = Path.Combine(_root, "安装目录");
        string program = Directory.CreateDirectory(Path.Combine(install, "App")).FullName;
        string local = Path.Combine(_root, "本地数据");
        File.WriteAllText(Path.Combine(program, StoragePathHelper.InstalledMarkerName), string.Empty);
        File.WriteAllText(Path.Combine(install, "Storage"), string.Empty);

        StoragePathHelper helper = StoragePathHelper.Resolve(null, program, local);

        Assert.False(helper.IsPortable);
        Assert.Equal(Path.Combine(local, "天衍", "Storage"), helper.Root);
    }

    [Fact]
    public void WritableFolderWithoutMarkerStaysPortable()
    {
        string app = Directory.CreateDirectory(Path.Combine(_root, "便携目录")).FullName;

        StoragePathHelper helper = StoragePathHelper.Resolve(null, app, Path.Combine(_root, "本地数据"));

        Assert.True(helper.IsPortable);
        Assert.Equal(Path.Combine(app, "Storage"), helper.Root);
    }

    [Fact]
    public void RootOverrideBeatsTheInstalledMarker()
    {
        string app = Directory.CreateDirectory(Path.Combine(_root, "安装目录")).FullName;
        File.WriteAllText(Path.Combine(app, StoragePathHelper.InstalledMarkerName), string.Empty);
        string overridden = Path.Combine(_root, "被覆盖");

        StoragePathHelper helper = StoragePathHelper.Resolve(overridden, app, Path.Combine(_root, "本地数据"));

        Assert.True(helper.IsPortable);
        Assert.Equal(overridden, helper.Root);
    }
}
