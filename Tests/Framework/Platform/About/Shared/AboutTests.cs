using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.Platform.About;
using Xunit;

namespace TY.Tests.Framework.Platform.About;

public class AboutInfoTests : IDisposable
{
    private readonly string _root;

    private readonly StoragePathHelper _paths;

    public AboutInfoTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _paths = new StoragePathHelper(_root, true);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void EveryEntryCarriesALabelAndAValue()
    {
        foreach (AboutEntry entry in new AboutInfo(_paths).Describe())
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Label));
            Assert.False(string.IsNullOrWhiteSpace(entry.Value));
        }
    }

    [Fact]
    public void PortableAndInstalledModesAreNamedDifferently()
    {
        Assert.Equal(AboutText.ModePortable, new AboutInfo(_paths).Mode);
        Assert.Equal(AboutText.ModeInstalled, new AboutInfo(new StoragePathHelper(_root, false)).Mode);
    }

    [Fact]
    public void DirectoriesComeFromThePathHelperInsteadOfBeingHardCoded()
    {
        AboutInfo info = new(_paths);

        Assert.Equal(_root, info.DataRoot);
        Assert.Equal(Path.Combine(_root, "Log"), info.LogRoot);
    }

    [Fact]
    public void VersionMatchesWhatTheAssemblyReports()
    {
        AboutInfo info = new(_paths);

        Assert.Equal(global::TY.Framework.Common.Helpers.Versioning.AppVersion.Current.ToString(), info.Version);
        Assert.True(global::TY.Framework.Common.Helpers.Versioning.AppVersion.TryParse(info.Version, out _));
    }

    [Fact]
    public void FormatRepeatsEveryEntryOnItsOwnLineWithoutTouchingDisk()
    {
        AboutInfo info = new(_paths);

        string[] lines = AboutInfo.Format(info.Describe()).Split(Environment.NewLine);

        Assert.Equal(info.Describe().Count, lines.Length);
        Assert.All(lines, line => Assert.Contains("：", line));
    }
}

public class AboutPackagesTests
{
    [Fact]
    public void TheTableListsExactlyWhatDependenciesPropsReferences()
    {
        Dictionary<string, string> referenced = ReadDependencies();
        Dictionary<string, string> listed = AboutPackages.All.ToDictionary(
            package => package.Name,
            package => package.Version);

        foreach ((string name, string version) in referenced)
        {
            Assert.True(listed.ContainsKey(name), $"{name} 在 Dependencies.props 里引用了，但没有列进关于页的第三方组件表");
            Assert.Equal(version, listed[name]);
        }

        foreach (string name in listed.Keys)
        {
            Assert.True(referenced.ContainsKey(name), $"{name} 列在关于页里，但 Dependencies.props 已经不引用它了");
        }
    }

    [Fact]
    public void EveryPackageDeclaresALicenseAndAPurpose()
    {
        foreach (AboutPackage package in AboutPackages.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(package.License));
            Assert.False(string.IsNullOrWhiteSpace(package.Purpose));
        }
    }

    private static Dictionary<string, string> ReadDependencies()
    {
        string file = Path.Combine(SourceRoot(), "Core", "Build", "Dependencies.props");

        return XDocument.Load(file)
            .Descendants("PackageReference")
            .ToDictionary(
                element => element.Attribute("Include")!.Value,
                element => element.Attribute("Version")!.Value);
    }

    private static string SourceRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Core", "App", "天衍.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("找不到仓库根目录");
    }
}
