using System.Linq;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using global::TY.Bootstrap;
using global::TY.Framework.UI.Collections;
using global::TY.Framework.UI.Icons;
using global::TY.Framework.UI.Navigation;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Works;

public class CatalogPageTests
{
    [Fact]
    public void ThePageLoadsWithAllItsResourcesResolved()
    {
        UIThread.Run(() =>
        {
            using WorksFixture fixture = new();

            CatalogPage page = new(fixture.ViewModel());

            page.Measure(new System.Windows.Size(300, 800));
            page.Arrange(new System.Windows.Rect(0, 0, 300, 800));
            page.UpdateLayout();

            Assert.NotNull(page.FindName("WorkTree"));

            ListBox modes = (ListBox)page.FindName("ModeList");

            Assert.Equal(WorkModes.Table.Count, modes.Items.Count);
            Assert.Same(WorkModes.Table[0], modes.SelectedItem);
        });
    }

    [Fact]
    public void TheShortcutEntryIsRegisteredOnceWithTheLibraryIcon()
    {
        UIThread.Run(() =>
        {
            NavigationItem[] items = [.. DependencyInjection.Build().GetServices<NavigationItem>()];

            NavigationItem works = Assert.Single(items, item => item.Title == WorksText.NavigationTitle);

            Assert.Equal(IconKeys.Library, works.IconKey);
            Assert.Equal(WorksRegistration.NavigationOrder, works.Order);
        });
    }

    [Fact]
    public void TheWorksPageComesOutOfTheContainerAsASingleton()
    {
        UIThread.Run(() =>
        {
            System.IServiceProvider provider = DependencyInjection.Build();

            CatalogPage first = provider.GetRequiredService<CatalogPage>();

            Assert.Same(first, provider.GetRequiredService<CatalogPage>());
            Assert.Same(
                provider.GetRequiredService<CatalogViewModel>(),
                provider.GetRequiredService<CatalogViewModel>());
        });
    }

    [Fact]
    public void TheWorksEntryPointRegistersTheWholeChain()
    {
        System.IServiceProvider provider = DependencyInjection.Build();

        Assert.NotNull(provider.GetRequiredService<WorkLayout>());
        Assert.NotNull(provider.GetRequiredService<WorkStorage>());
        Assert.NotNull(provider.GetRequiredService<WorkLibrary>());
        Assert.NotNull(provider.GetRequiredService<WorkStructure>());
        Assert.NotNull(provider.GetRequiredService<WorkTreeBuilder>());
    }

    [Fact]
    public void TheWorksLayoutPointsAtTheProjectsRootAndNotAtTheMirror()
    {
        System.IServiceProvider provider = DependencyInjection.Build();

        WorkLayout layout = provider.GetRequiredService<WorkLayout>();
        var paths = provider.GetRequiredService<global::TY.Framework.Common.Helpers.Storage.IStoragePathHelper>();

        Assert.Equal(paths.ProjectsRoot, layout.ProjectsRoot);
    }

    [Fact]
    public void TheTreeAreaCarriesTheMenuOnceThePageIsUp()
    {
        UIThread.Run(() =>
        {
            using WorksFixture fixture = new();

            CatalogPage page = new(fixture.ViewModel());

            page.Measure(new System.Windows.Size(300, 800));
            page.Arrange(new System.Windows.Rect(0, 0, 300, 800));
            page.UpdateLayout();

            System.Windows.Controls.Grid area = (System.Windows.Controls.Grid)page.FindName("TreeArea");

            Assert.NotNull(area.ContextMenu);
            Assert.Equal(12, area.ContextMenu.Items.Count);
        });
    }

    [Fact]
    public void TheActionsLiveOnlyInTheRightClickMenuNotOnButtons()
    {
        string xaml = System.IO.File.ReadAllText(PageXamlPath());

        Assert.DoesNotContain("<Button", xaml);
        Assert.Contains("ContextMenuHost.Entries=\"{Binding Menu}\"", xaml);
        Assert.Contains("ContextMenuHost.SelectsOnRightClick=\"True\"", xaml);
    }

    [Fact]
    public void ThePanelIsAHeaderASearchBoxAndTheTree()
    {
        string xaml = System.IO.File.ReadAllText(PageXamlPath());

        Assert.Contains("RowDefinitions=\"34,*\"", xaml);
        Assert.Contains("x:Name=\"ModeToggle\"", xaml);
        Assert.Contains("PlaceholderHelper.Placeholder", xaml);
        Assert.Contains("Filter=\"{Binding TreeFilter}\"", xaml);
        Assert.Contains("DropTarget=\"{Binding Drop}\"", xaml);
    }

    [Fact]
    public void TheHeaderCarriesTheSearchToggleAndActiveWork()
    {
        string xaml = System.IO.File.ReadAllText(PageXamlPath());

        Assert.Contains("x:Name=\"SearchToggle\"", xaml);
        Assert.Contains("IsChecked=\"{Binding IsSearching", xaml);
        Assert.Contains("Text=\"{Binding ActiveNotice}\"", xaml);
    }

    [Fact]
    public void ClosingTheSearchClearsTheFilter()
    {
        UIThread.Run(() =>
        {
            using WorksFixture fixture = new();

            CatalogViewModel model = fixture.ViewModel();

            model.IsSearching = true;
            model.Filter = "查询词";
            model.IsSearching = false;

            Assert.Empty(model.Filter);
        });
    }

    [Fact]
    public void TheSearchHintFlipsWithTheToggle()
    {
        UIThread.Run(() =>
        {
            using WorksFixture fixture = new();

            CatalogViewModel model = fixture.ViewModel();

            Assert.Equal(CollectionsText.Search, model.SearchHint);

            model.IsSearching = true;

            Assert.Equal(CollectionsText.SearchClose, model.SearchHint);
        });
    }

    private static string PageXamlPath()
    {
        System.IO.DirectoryInfo? directory = new(System.AppContext.BaseDirectory);

        while (directory is not null)
        {
            string candidate = System.IO.Path.Combine(
                directory.FullName,
                "Modules",
                "Works",
                "Pages",
                "Catalog",
                "CatalogPage.xaml");

            if (System.IO.File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new System.IO.FileNotFoundException("未找到 CatalogPage.xaml");
    }
}
