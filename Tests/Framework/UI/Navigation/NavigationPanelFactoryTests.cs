using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.UI.Documents;
using global::TY.Framework.UI.Icons;
using global::TY.Framework.UI.Navigation;
using global::TY.Framework.UI.Trees;
using Xunit;

namespace TY.Tests.Framework.UI.Navigation;

public class NavigationPanelFactoryTests
{
    [Fact]
    public void EachPanelOnlySeesTheCategoriesItOwns()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            NavigationPanelFactory factory = Create();

            NavigationPanelViewModel settings = factory.CreateViewModel(
                Settings,
                [NavigationGroups.Appearance, NavigationGroups.Platform],
                false);

            NavigationPanelViewModel assistant = factory.CreateViewModel(
                Assistant,
                [NavigationGroups.Assistant],
                true);

            Assert.Equal(
                [NavigationGroups.Appearance, NavigationGroups.Platform],
                settings.Groups.Select(group => group.Key).ToArray());

            Assert.Equal(
                [NavigationGroups.Assistant],
                assistant.Groups.Select(group => group.Key).ToArray());
        });
    }

    [Fact]
    public void OnlyThePanelThatAsksForItStartsExpanded()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            NavigationPanelFactory factory = Create();

            NavigationPanelViewModel collapsed = factory.CreateViewModel(
                Settings,
                [NavigationGroups.Appearance],
                false);

            NavigationPanelViewModel expanded = factory.CreateViewModel(
                Assistant,
                [NavigationGroups.Assistant],
                true);

            Assert.All(collapsed.Groups, group => Assert.False(group.IsExpanded));
            Assert.All(expanded.Roots.OfType<NavigationGroup>(), branch => Assert.True(branch.IsExpanded));
        });
    }

    [Fact]
    public void AGroupWithNoLeafOfItsOwnNeverShowsUp()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            NavigationPanelViewModel panel = Create().CreateViewModel(
                Settings,
                [NavigationGroups.Data],
                false);

            Assert.Empty(panel.Groups);
        });
    }

    [Fact]
    public void TheTitleComesFromTheCallerSoTwoPanelsCanDiffer()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            NavigationPanelFactory factory = Create();

            Assert.Equal(Settings, factory.CreateViewModel(Settings, [NavigationGroups.Appearance], false).Title);
            Assert.Equal(Assistant, factory.CreateViewModel(Assistant, [NavigationGroups.Assistant], true).Title);
        });
    }

    [Fact]
    public void APanelWithASingleCategoryDrawsEachBusinessAsItsOwnRoot()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            NavigationPanelViewModel assistant = Create().CreateViewModel(
                Assistant,
                [NavigationGroups.Assistant],
                true);

            Assert.Single(assistant.Groups);
            Assert.Equal(2, assistant.Roots.Count);
            Assert.All(assistant.Roots, node => Assert.IsType<NavigationGroup>(node));

            NavigationGroup models = (NavigationGroup)assistant.Roots[0];

            Assert.Equal("ModelManagement", models.Title);
            Assert.Equal(2, models.Pages.Count());
            Assert.True(models.HasChildren);
            Assert.True(models.IsExpanded);
        });
    }

    [Fact]
    public void ABusinessWithOnePageStillGetsItsOwnRoot()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            NavigationPanelViewModel assistant = Create().CreateViewModel(
                Assistant,
                [NavigationGroups.Assistant],
                true);

            NavigationGroup prompts = assistant.Roots
                .OfType<NavigationGroup>()
                .Single(business => business.Title == "PromptManagement");

            Assert.Single(prompts.Pages);
            Assert.Equal("PromptLibrary", prompts.Pages.Single().Title);
        });
    }

    [Fact]
    public void APanelWithSeveralCategoriesKeepsTheCategoryRows()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            NavigationPanelViewModel settings = Create().CreateViewModel(
                Settings,
                [NavigationGroups.Appearance, NavigationGroups.Platform],
                false);

            Assert.Equal(2, settings.Roots.Count);
            Assert.All(settings.Roots, node => Assert.IsType<NavigationGroup>(node));
        });
    }

    [Fact]
    public void ASinglePageBusinessRegisteredAsALeafStaysFlat()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            NavigationPanelViewModel appearance = Create().CreateViewModel(
                Settings,
                [NavigationGroups.Appearance],
                false);

            Assert.Single(appearance.Roots);
            Assert.IsType<NavigationLeaf>(appearance.Roots[0]);
        });
    }

    private const string Settings = "SettingsPanel";

    private const string Assistant = "AssistantPanel";

    private static NavigationPanelFactory Create()
    {
        NavigationLeaf[] leaves =
        [
            Leaf(NavigationGroups.Appearance, "Theme"),
            Leaf(NavigationGroups.Platform, "Logging")
        ];

        NavigationGroup[] businesses =
        [
            NavigationGroups.ForBusiness(
                "ModelManagement",
                "ModelManagement",
                IconKeys.Assistant,
                100,
                NavigationGroups.Assistant,
                [Leaf(NavigationGroups.Assistant, "ModelConfig"), Leaf(NavigationGroups.Assistant, "ModelAssignment")]),
            NavigationGroups.ForBusiness(
                "PromptManagement",
                "PromptManagement",
                IconKeys.Config,
                200,
                NavigationGroups.Assistant,
                [Leaf(NavigationGroups.Assistant, "PromptLibrary")])
        ];

        DocumentTabHost documents = new(
            NullLogger<DocumentTabHost>.Instance,
            () => new HomeDocument());

        return new NavigationPanelFactory(
            leaves,
            businesses,
            documents,
            NullLogger<NavigationPanelViewModel>.Instance);
    }

    private static NavigationLeaf Leaf(string group, string title)
    {
        return new NavigationLeaf(group, title, IconKeys.File, 100, () => new object());
    }
}
