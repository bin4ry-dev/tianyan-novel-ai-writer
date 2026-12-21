using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace TY.Tests.Structure;

public class BusinessShapeTests
{
    private const string SharedName = "Shared";

    private const string ResourcesName = "Resources";

    private const string PagesName = "Pages";

    private const int SharedRootLimit = 6;

    private const int FirstLevelLimit = 10;

    private const int SecondLevelLimit = 15;

    private const int FileLimit = 20;

    private static readonly string[] Areas = ["Framework", "Modules"];

    [Fact]
    public void AtLeastOneBusinessAlreadyCarriesTheBranchShapeSoTheseChecksAreNotVacuous()
    {
        Assert.NotEmpty(Converted());
        Assert.Contains(
            Path.Combine("Modules", "Assistant", "Models"),
            Converted().Select(Relative).ToArray());
    }

    [Fact]
    public void EveryBusinessOwnsExactlyOneEntryFileNamedAfterItself()
    {
        foreach (DirectoryInfo business in Businesses())
        {
            Assert.True(
                File.Exists(Path.Combine(business.FullName, business.Name + ".cs")),
                $"{Relative(business)} 缺业务入口 {business.Name}.cs");
        }
    }

    [Fact]
    public void ABranchShapedBusinessKeepsNothingButTheEntryFileAtItsRoot()
    {
        foreach (DirectoryInfo business in Converted())
        {
            string[] files = [.. business.GetFiles().Select(file => file.Name)];

            Assert.Equal([business.Name + ".cs"], files);
        }
    }

    [Fact]
    public void ABranchShapedBusinessHoldsSharedPlusAtLeastOneBranchAndNothingStrange()
    {
        foreach (DirectoryInfo business in Converted())
        {
            string[] directories = [.. business.GetDirectories().Select(directory => directory.Name)];

            Assert.Contains(SharedName, directories);
            Assert.NotEmpty(Branches(business));

            bool collected = directories.Contains(PagesName);

            int logic = 0;

            foreach (DirectoryInfo directory in business.GetDirectories())
            {
                string name = directory.Name;

                if (name == SharedName || name == ResourcesName || name == PagesName)
                {
                    continue;
                }

                if (Logic(directory))
                {
                    logic++;

                    continue;
                }

                Assert.True(
                    !collected && Branches(business).Any(branch => branch.Name == name),
                    $"{Relative(business)} 下的 {name} 既不是桶也不是分支目录");
            }

            Assert.True(logic <= 1, $"{Relative(business)} 有 {logic} 个业务专用逻辑桶，上限 1 个");
        }
    }

    [Fact]
    public void SharedFilesCarryTheBusinessNameAsTheirPrefixAndHoldNoPages()
    {
        foreach (DirectoryInfo business in Converted())
        {
            foreach (DirectoryInfo bucket in Buckets(business))
            {
                Assert.Empty(bucket.GetFiles("*.xaml", SearchOption.AllDirectories));

                foreach (FileInfo file in bucket.GetFiles("*.cs", SearchOption.AllDirectories))
                {
                    Assert.StartsWith(business.Name + ".", file.Name, StringComparison.Ordinal);
                }
            }
        }
    }

    [Fact]
    public void EveryBranchBringsItsOwnViewModelAndOnePagePair()
    {
        foreach (DirectoryInfo business in Converted())
        {
            foreach (DirectoryInfo branch in Branches(business))
            {
                string label = Relative(branch);

                FileInfo viewModel = Assert.Single(branch.GetFiles("*ViewModel.cs"));
                FileInfo page = Assert.Single(branch.GetFiles("*Page.xaml"));
                FileInfo behind = Assert.Single(branch.GetFiles("*Page.xaml.cs"));

                Assert.Equal(branch.Name + "ViewModel.cs", viewModel.Name);
                Assert.Equal(branch.Name + "Page.xaml", page.Name);
                Assert.Equal(page.Name + ".cs", behind.Name);

                foreach (DirectoryInfo bucket in branch.GetDirectories())
                {
                    Assert.True(
                        bucket.GetDirectories().Length == 0,
                        $"{Relative(bucket)} 下不该再开子目录");

                    Assert.Empty(bucket.GetFiles("*.xaml"));
                }

                _ = label;
            }
        }
    }

    [Fact]
    public void ABranchOwnResponsibilityFilesCarryTheBranchNameAsTheirPrefix()
    {
        foreach (DirectoryInfo business in Converted())
        {
            foreach (DirectoryInfo branch in Branches(business))
            {
                foreach (FileInfo file in branch.GetFiles("*.cs", SearchOption.AllDirectories))
                {
                    if (file.Name.EndsWith("ViewModel.cs", StringComparison.Ordinal)
                        || file.Name.EndsWith("Page.xaml.cs", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    Assert.StartsWith(branch.Name + ".", file.Name, StringComparison.Ordinal);
                }
            }
        }
    }

    [Fact]
    public void OnceABusinessHasASecondBranchNoBranchMayStillBeNamedAfterTheBusiness()
    {
        foreach (DirectoryInfo business in Converted())
        {
            IReadOnlyList<DirectoryInfo> branches = Branches(business);

            if (branches.Count < 2)
            {
                continue;
            }

            Assert.DoesNotContain(
                business.Name,
                branches.Select(branch => branch.Name).ToArray());
        }
    }

    [Fact]
    public void ResourcesStayAtTheBusinessRootBecauseManifestNamesFollowThePath()
    {
        foreach (DirectoryInfo business in Businesses())
        {
            foreach (DirectoryInfo nested in business.GetDirectories(ResourcesName, SearchOption.AllDirectories))
            {
                Assert.Equal(business.FullName, nested.Parent?.FullName);
            }
        }
    }

    [Fact]
    public void TestsMirrorEveryBranchShapedBusinessDownToItsBranches()
    {
        foreach (DirectoryInfo business in Converted())
        {
            string mirror = Path.Combine(SourceRoot(), "Tests", Relative(business));

            Assert.True(Directory.Exists(mirror), $"{Relative(business)} 缺测试镜像");
            Assert.True(
                Directory.Exists(Path.Combine(mirror, SharedName)),
                $"{Relative(business)} 的测试镜像缺 {SharedName}");

            foreach (DirectoryInfo branch in Branches(business))
            {
                Assert.True(
                    Directory.Exists(Path.Combine(mirror, branch.Name)),
                    $"{Relative(business)} 的测试镜像缺分支 {branch.Name}");
            }

            foreach (DirectoryInfo bucket in Buckets(business))
            {
                AssertResponsibilityDirectories(
                    bucket,
                    new DirectoryInfo(Path.Combine(mirror, RelativeTo(business, bucket))));
            }

            foreach (DirectoryInfo branch in Branches(business))
            {
                AssertResponsibilityDirectories(
                    branch,
                    new DirectoryInfo(Path.Combine(mirror, branch.Name)));
            }
        }
    }

    [Fact]
    public void AnyBucketThatOpenedSubBucketsKeepsAtMostSixFilesAtItsOwnRoot()
    {
        foreach (DirectoryInfo business in Converted())
        {
            foreach (DirectoryInfo bucket in Buckets(business))
            {
                foreach (DirectoryInfo level in new[] { bucket }.Concat(bucket.GetDirectories()))
                {
                    if (level.GetDirectories().Length == 0)
                    {
                        continue;
                    }

                    string[] files = [.. level.GetFiles("*.cs").Select(file => file.Name)];

                    Assert.True(
                        files.Length <= SharedRootLimit,
                        $"{Relative(level)} 已经开了子桶，自己根上还有 {files.Length} 份，上限 {SharedRootLimit}：{string.Join("、", files)}");
                }
            }
        }
    }

    [Fact]
    public void EveryBucketStaysUnderTheCountAndDepthCaps()
    {
        List<string> offenders = [];

        foreach (DirectoryInfo business in Converted())
        {
            foreach (DirectoryInfo bucket in Buckets(business))
            {
                DirectoryInfo[] subs = bucket.GetDirectories();

                if (subs.Length > FirstLevelLimit)
                {
                    offenders.Add($"{Relative(bucket)} 有 {subs.Length} 个子桶，上限 {FirstLevelLimit}");
                }

                Measure(bucket, offenders);

                foreach (DirectoryInfo sub in subs)
                {
                    if (sub.GetDirectories().Length > SecondLevelLimit)
                    {
                        offenders.Add($"{Relative(sub)} 有 {sub.GetDirectories().Length} 个子桶，上限 {SecondLevelLimit}");
                    }

                    Measure(sub, offenders);

                    foreach (DirectoryInfo deeper in sub.GetDirectories())
                    {
                        Measure(deeper, offenders);

                        foreach (DirectoryInfo beyond in deeper.GetDirectories())
                        {
                            offenders.Add($"{Relative(beyond)} 超过两层");
                        }
                    }
                }
            }
        }

        Assert.Empty(offenders);
    }

    private static void AssertResponsibilityDirectories(DirectoryInfo source, DirectoryInfo test)
    {
        if (!test.Exists)
        {
            return;
        }

        HashSet<string> sourceDirectories = [
            .. source.GetDirectories("*", SearchOption.AllDirectories)
                .Select(directory => Path.GetRelativePath(source.FullName, directory.FullName))
        ];

        foreach (DirectoryInfo directory in test.GetDirectories("*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(test.FullName, directory.FullName);

            if (relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0]
                .Equals("Doubles", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Assert.Contains(
                relative,
                sourceDirectories,
                StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string RelativeTo(DirectoryInfo root, DirectoryInfo directory)
    {
        return Path.GetRelativePath(root.FullName, directory.FullName);
    }

    private static void Measure(DirectoryInfo directory, List<string> offenders)
    {
        int files = directory.GetFiles("*.cs").Length;

        if (files > FileLimit)
        {
            offenders.Add($"{Relative(directory)} 有 {files} 份文件，上限 {FileLimit}");
        }
    }

    [Fact]
    public void BucketsUnderSharedDoNotRepeatTheBusinessNameInTheirOwnName()
    {
        foreach (DirectoryInfo business in Converted())
        {
            foreach (DirectoryInfo bucket in Buckets(business).SelectMany(
                bucket => bucket.GetDirectories("*", SearchOption.AllDirectories)))
            {
                Assert.False(
                    bucket.Name.StartsWith(business.Name, StringComparison.OrdinalIgnoreCase),
                    $"{Relative(bucket)} 的目录名重复了业务名");
            }
        }
    }

    private static IReadOnlyList<DirectoryInfo> Businesses()
    {
        List<DirectoryInfo> found = [];

        foreach (string area in Areas)
        {
            DirectoryInfo root = new(Path.Combine(SourceRoot(), area));

            foreach (DirectoryInfo directory in root.GetDirectories("*", SearchOption.AllDirectories))
            {
                if (File.Exists(Path.Combine(directory.FullName, directory.Name + ".cs")))
                {
                    found.Add(directory);
                }
            }
        }

        Assert.NotEmpty(found);

        return found;
    }

    private static IReadOnlyList<DirectoryInfo> Converted()
    {
        return [.. Businesses().Where(business => Directory.Exists(Path.Combine(business.FullName, SharedName)))];
    }

    private static IReadOnlyList<DirectoryInfo> Branches(DirectoryInfo business)
    {
        DirectoryInfo pages = new(Path.Combine(business.FullName, PagesName));

        if (pages.Exists)
        {
            return [.. pages.GetDirectories()];
        }

        return
        [
            .. business.GetDirectories()
                .Where(directory => directory.Name != SharedName && directory.Name != ResourcesName)
                .Where(directory => !Logic(directory))
        ];
    }

    private static bool Logic(DirectoryInfo directory)
    {
        return directory.GetFiles("*.xaml", SearchOption.AllDirectories).Length == 0
            && directory.GetDirectories().Length > 0;
    }

    private static IReadOnlyList<DirectoryInfo> Buckets(DirectoryInfo business)
    {
        return
        [
            new DirectoryInfo(Path.Combine(business.FullName, SharedName)),
            .. business.GetDirectories()
                .Where(directory => directory.Name != SharedName && directory.Name != ResourcesName)
                .Where(directory => directory.Name != PagesName)
                .Where(Logic)
        ];
    }

    private static string Relative(DirectoryInfo directory)
    {
        return directory.FullName.Replace(SourceRoot() + Path.DirectorySeparatorChar, string.Empty);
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
