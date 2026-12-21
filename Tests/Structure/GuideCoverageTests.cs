using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using global::TY.Framework.UI.Controls;
using global::TY.Framework.UI.Guides;
using global::TY.Framework.UI.Navigation;
using global::TY.Framework.UI.Text;
using Xunit;

namespace TY.Tests.Structure;

public class GuideCoverageTests
{
    private const string NotePrefix = "Hint";

    private static readonly string[] Areas = ["Framework", "Modules"];

    [Fact]
    public void NoPageCarriesAStaticNoteAnyMore()
    {
        List<string> offenders = [];

        foreach (string page in Pages())
        {
            foreach (Match block in Regex.Matches(File.ReadAllText(page), @"<TextBlock\b[^>]*?/>", RegexOptions.Singleline))
            {
                if (!block.Value.Contains("PageHintTextStyle", StringComparison.Ordinal))
                {
                    continue;
                }

                Match text = Regex.Match(block.Value, @"Text=""\{x:Static\s+[\w]+:[\w]+Text\.(\w+)\}""");

                if (text.Success && text.Groups[1].Value.StartsWith(NotePrefix, StringComparison.Ordinal))
                {
                    offenders.Add($"{Path.GetFileName(page)} :: {text.Groups[1].Value} 还写在页面上");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void AFieldCannotCarryANoteBecauseThePropertyIsGone()
    {
        Assert.Null(typeof(FormField).GetProperty("Hint"));

        List<string> offenders = [];

        foreach (string markup in Markup())
        {
            if (Regex.IsMatch(File.ReadAllText(markup), @"\sHint\s*="))
            {
                offenders.Add($"{Path.GetFileName(markup)} :: 还给字段挂了注释");
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void EverySentenceATextTableCallsANoteLivesInSomeGuide()
    {
        string[] bodies = [.. Guides().SelectMany(topic => topic.Notes).Select(note => note.Body)];

        List<string> missing = [];
        int counted = 0;

        foreach (Type table in Tables())
        {
            foreach (PropertyInfo property in table
                .GetProperties(BindingFlags.Public | BindingFlags.Static)
                .Where(property => property.PropertyType == typeof(string))
                .Where(property => property.Name.StartsWith(NotePrefix, StringComparison.Ordinal)))
            {
                counted++;

                if (property.GetValue(null) is string note && !bodies.Contains(note))
                {
                    missing.Add($"{table.Name}.{property.Name} 不在任何功能介绍里");
                }
            }
        }

        Assert.True(counted > 40, $"只找到 {counted} 条注释，扫描范围可能坏了");
        Assert.Empty(missing);
    }

    [Fact]
    public void EveryGuideNamesItsOwnPageAndNeverRepeatsANoteTitle()
    {
        IReadOnlyList<GuideTopic> topics = Guides();

        Assert.True(topics.Count >= 17, $"只找到 {topics.Count} 份功能介绍");

        foreach (GuideTopic topic in topics)
        {
            Assert.NotEqual(string.Empty, topic.Title);
            Assert.False(topic.IsEmpty);

            string[] titles = [.. topic.Notes.Select(note => note.Title)];

            Assert.Equal(titles.Length, titles.Distinct(StringComparer.Ordinal).Count());
            Assert.All(topic.Notes, note => Assert.NotEqual(string.Empty, note.Body));
        }
    }

    [Fact]
    public void NoGuideIsBuiltUntilSomebodyAsksForIt()
    {
        List<string> eager = [];
        int counted = 0;

        foreach (Type holder in typeof(GuideTopic).Assembly
            .GetTypes()
            .Where(type => type.Name.EndsWith("Guides", StringComparison.Ordinal))
            .OrderBy(type => type.FullName, StringComparer.Ordinal))
        {
            foreach (PropertyInfo property in holder
                .GetProperties(BindingFlags.Public | BindingFlags.Static)
                .Where(property => property.PropertyType == typeof(GuideTopic)))
            {
                counted++;

                if (ReferenceEquals(property.GetValue(null), property.GetValue(null)))
                {
                    eager.Add($"{holder.Name}.{property.Name} 是静态字段初始化，注册时就把文案定死了");
                }
            }
        }

        Assert.True(counted >= 17, $"只找到 {counted} 份功能介绍");
        Assert.Empty(eager);
    }

    private static IReadOnlyList<GuideTopic> Guides()
    {
        List<GuideTopic> topics = [.. Leaves().Select(leaf => leaf.Guide()).OfType<GuideTopic>()];

        foreach (GuideTopic topic in Holders())
        {
            if (!topics.Any(kept => string.Equals(kept.Title, topic.Title, StringComparison.Ordinal)))
            {
                topics.Add(topic);
            }
        }

        return topics;
    }

    private static IEnumerable<GuideTopic> Holders()
    {
        foreach (Type holder in typeof(GuideTopic).Assembly
            .GetTypes()
            .Where(type => type.Name.EndsWith("Guides", StringComparison.Ordinal))
            .OrderBy(type => type.FullName, StringComparer.Ordinal))
        {
            foreach (PropertyInfo property in holder
                .GetProperties(BindingFlags.Public | BindingFlags.Static)
                .Where(property => property.PropertyType == typeof(GuideTopic)))
            {
                if (property.GetValue(null) is GuideTopic topic)
                {
                    yield return topic;
                }
            }
        }
    }

    private static IReadOnlyList<NavigationLeaf> Leaves()
    {
        IServiceProvider provider = global::TY.Bootstrap.DependencyInjection.Build();

        return
        [
            .. provider.GetServices<NavigationLeaf>(),
            .. provider.GetServices<NavigationGroup>().SelectMany(business => business.Pages)
        ];
    }

    private static IReadOnlyList<Type> Tables()
    {
        return
        [
            .. typeof(FormText).Assembly
                .GetTypes()
                .Where(type => type is { IsAbstract: true, IsSealed: true })
                .Where(type => type.Name.EndsWith("Text", StringComparison.Ordinal))
                .Where(type => type != typeof(GuidesText))
                .Where(type => type.GetField("Manager", BindingFlags.NonPublic | BindingFlags.Static)
                    ?.GetValue(null) is ResourceManager)
                .OrderBy(type => type.FullName, StringComparer.Ordinal)
        ];
    }

    private static IReadOnlyList<string> Pages()
    {
        return [.. Files("*Page.xaml")];
    }

    private static IReadOnlyList<string> Markup()
    {
        return [.. Files("*.xaml")];
    }

    private static IEnumerable<string> Files(string pattern)
    {
        foreach (string area in Areas)
        {
            foreach (string file in Directory.GetFiles(
                Path.Combine(SourceRoot(), area),
                pattern,
                SearchOption.AllDirectories))
            {
                yield return file;
            }
        }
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
