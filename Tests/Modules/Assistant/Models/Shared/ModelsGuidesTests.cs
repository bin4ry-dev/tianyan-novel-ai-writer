using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using global::TY.Framework.UI.Guides;
using global::TY.Framework.UI.Navigation;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsGuidesTests
{
    [Fact]
    public void BothPagesOfTheBusinessCarryTheirOwnGuide()
    {
        Assert.Equal(ModelsText.PageConfig, ModelsGuides.Endpoints.Title);
        Assert.Equal(ModelsText.PageParameters, ModelsGuides.Parameters.Title);

        Assert.False(ModelsGuides.Endpoints.IsEmpty);
        Assert.False(ModelsGuides.Parameters.IsEmpty);
    }

    [Fact]
    public void EveryNoteHasATitleAndABodyAndNoTitleRepeatsInsideATopic()
    {
        foreach (GuideTopic topic in Topics())
        {
            Assert.All(topic.Notes, note => Assert.NotEqual(string.Empty, note.Title));
            Assert.All(topic.Notes, note => Assert.NotEqual(string.Empty, note.Body));

            string[] titles = [.. topic.Notes.Select(note => note.Title)];

            Assert.Equal(titles.Length, titles.Distinct(StringComparer.Ordinal).Count());
        }
    }

    [Fact]
    public void TheRegisteredPagesHandTheirGuideToTheTabTheyOpen()
    {
        IServiceProvider provider = global::TY.Bootstrap.DependencyInjection.Build();

        NavigationGroup models = provider
            .GetServices<NavigationGroup>()
            .Single(business => business.Title == ModelsText.NavigationTitle);

        Assert.Equal(
            ModelsGuides.Endpoints.Notes.Count,
            models.Pages.Single(page => page.Title == ModelsText.PageConfig).Guide()?.Notes.Count);
        Assert.Equal(
            ModelsGuides.Parameters.Notes.Count,
            models.Pages.Single(page => page.Title == ModelsText.PageParameters).Guide()?.Notes.Count);
        Assert.All(
            models.Pages,
            page => Assert.True(page.HasGuide));
    }

    private static IReadOnlyList<GuideTopic> Topics()
    {
        return [ModelsGuides.Endpoints, ModelsGuides.Parameters];
    }

    private static IReadOnlyList<string> Pages()
    {
        string business = Path.Combine(SourceRoot(), "Modules", "Assistant", "Models");

        string[] pages = Directory.GetFiles(business, "*Page.xaml", SearchOption.AllDirectories);

        Assert.Equal(2, pages.Length);

        return pages;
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
