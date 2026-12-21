using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.UI.Documents;
using global::TY.Framework.UI.Guides;
using global::TY.Framework.UI.Navigation;
using global::TY.Framework.UI.Shell;
using global::TY.Tests.Framework.UI.Guides;
using Xunit;

namespace TY.Tests.Framework.UI.Shell;

public class ShellViewModelTests : IDisposable
{
    private readonly string _root;

    private readonly StoragePathHelper _paths;

    public ShellViewModelTests()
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
    public void ItemsAreOrderedByOrder()
    {
        ShellViewModel viewModel = Create(NewStore());

        Assert.Equal(["我的作品", "设置"], viewModel.Items.Select(item => item.Title).ToArray());
    }

    [Fact]
    public void FirstItemIsSelectedWhenNothingWasSavedYet()
    {
        ShellViewModel viewModel = Create(NewStore());

        Assert.Equal("我的作品", viewModel.SelectedItem?.Title);
    }

    [Fact]
    public async Task TheEntrySelectedLastTimeComesBack()
    {
        await NewStore().SaveAsync(new ShellState { SelectedEntry = "设置" });

        ShellViewModel viewModel = Create(NewStore());

        Assert.Equal("设置", viewModel.SelectedItem?.Title);
    }

    [Fact]
    public async Task ASavedEntryThatNoLongerExistsFallsBackToTheFirstOne()
    {
        await NewStore().SaveAsync(new ShellState { SelectedEntry = "已经删掉的入口" });

        ShellViewModel viewModel = Create(NewStore());

        Assert.Equal("我的作品", viewModel.SelectedItem?.Title);
    }

    [Fact]
    public async Task TheLeftBarStateComesFromTheStoredShellState()
    {
        await NewStore().SaveAsync(new ShellState { IsLeftBarExpanded = false });

        ShellViewModel viewModel = Create(NewStore());

        Assert.False(viewModel.IsLeftBarExpanded);
    }

    [Fact]
    public void PageIsCreatedOnceOnDemand()
    {
        int created = 0;
        NavigationItem item = new("我的作品", "TestIcon", 100, () =>
        {
            created++;

            return new object();
        });

        Assert.Equal(0, created);

        object first = item.Page;
        object second = item.Page;

        Assert.Equal(1, created);
        Assert.Same(first, second);
    }

    private ShellStateStore NewStore()
    {
        return new ShellStateStore(_paths, new JsonStore());
    }

    [Fact]
    public void CloseGoesThroughTheGuard()
    {
        RecordingCloseGuard guard = new();
        ShellViewModel viewModel = Create(NewStore(), guard);

        Assert.True(viewModel.RequestClose());
        Assert.Equal(1, guard.Asked);

        guard.Allows = false;

        Assert.False(viewModel.RequestClose());
        Assert.Equal(2, guard.Asked);
    }

    [Fact]
    public void TheGuideButtonOnlyLightsUpForATabThatBroughtOneAlong()
    {
        RecordingGuide guide = new();
        DocumentTabHost documents = new(NullLogger<DocumentTabHost>.Instance, () => new object());
        ShellViewModel viewModel = Create(NewStore(), new RecordingCloseGuard(), guide, documents);

        Assert.False(viewModel.HasGuide);
        Assert.False(viewModel.ShowGuideCommand.CanExecute(null));

        documents.Open("没有介绍的页面", "没有介绍的页面", new object());

        Assert.False(viewModel.HasGuide);

        GuideTopic topic = new("模型配置", [new GuideNote("端点类型", "地址从哪来")]);

        documents.Open("带介绍的页面", "带介绍的页面", new object(), () => topic);

        Assert.True(viewModel.HasGuide);
        Assert.True(viewModel.ShowGuideCommand.CanExecute(null));

        viewModel.ShowGuideCommand.Execute(null);

        Assert.Same(topic, Assert.Single(guide.Shown));
    }

    [Fact]
    public void SwitchingBackToATabWithoutAGuideTurnsTheButtonOffAgain()
    {
        RecordingGuide guide = new();
        DocumentTabHost documents = new(NullLogger<DocumentTabHost>.Instance, () => new object());
        ShellViewModel viewModel = Create(NewStore(), new RecordingCloseGuard(), guide, documents);

        DocumentTab plain = documents.Open("没有介绍的页面", "没有介绍的页面", new object());

        documents.Open(
            "带介绍的页面",
            "带介绍的页面",
            new object(),
            () => new GuideTopic("模型参数", [new GuideNote("配置层级", "端点级还是模型级")]));

        Assert.True(viewModel.HasGuide);

        documents.Activate(plain);

        Assert.False(viewModel.HasGuide);
        Assert.False(viewModel.ShowGuideCommand.CanExecute(null));
    }

    [Fact]
    public void AnEmptyGuideCountsAsNoGuideSoNoDeadButtonShowsUp()
    {
        RecordingGuide guide = new();
        DocumentTabHost documents = new(NullLogger<DocumentTabHost>.Instance, () => new object());
        ShellViewModel viewModel = Create(NewStore(), new RecordingCloseGuard(), guide, documents);

        documents.Open("空介绍的页面", "空介绍的页面", new object(), () => new GuideTopic("空的", []));

        Assert.False(viewModel.HasGuide);
        Assert.Empty(guide.Shown);
    }

    private static ShellViewModel Create(ShellStateStore state)
    {
        return Create(state, new RecordingCloseGuard());
    }

    private static ShellViewModel Create(ShellStateStore state, ICloseGuard guard)
    {
        return Create(state, guard, new RecordingGuide(), new DocumentTabHost(
            NullLogger<DocumentTabHost>.Instance,
            () => new object()));
    }

    private static ShellViewModel Create(
        ShellStateStore state,
        ICloseGuard guard,
        IGuide guide,
        DocumentTabHost documents)
    {
        List<NavigationItem> items =
        [
            Item("设置", 900),
            Item("我的作品", 100)
        ];

        return new ShellViewModel(
            items,
            [],
            [],
            documents,
            state,
            guard,
            guide,
            NullLogger<ShellViewModel>.Instance);
    }

    private static NavigationItem Item(string title, int order)
    {
        return new NavigationItem(title, "TestIcon", order, () => new object());
    }
}
