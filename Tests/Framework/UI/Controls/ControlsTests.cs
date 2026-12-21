using System;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Appearance.Themes;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.Platform.Logging;
using global::TY.Framework.UI.Controls;
using global::TY.Framework.UI.Documents;
using global::TY.Framework.UI.Navigation;
using Xunit;

namespace TY.Tests.Framework.UI.Controls;

public class ControlsTests : IDisposable
{
    private readonly string _root;

    private readonly StoragePathHelper _paths;

    private readonly JsonStore _store;

    public ControlsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _paths = new StoragePathHelper(_root, true);
        _store = new JsonStore();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void ChoiceRendersItsDisplayName()
    {
        Assert.Equal("信息（Information）", new Choice<string>("信息（Information）", "Information").ToString());
    }

    [Fact]
    public void ListMarkerStartsAsAnAnimatedSelectionBarAndGoesQuietAsAnExtent()
    {
        RunOnUIThread(() =>
        {
            ListMarker fresh = new();

            Assert.Equal(ListMarkerKind.Selection, fresh.Kind);
            Assert.False(fresh.IsActive);
            Assert.True(fresh.IsAnimated);

            ListMarker extent = new() { Kind = ListMarkerKind.Extent };

            Assert.Equal(ListMarkerKind.Extent, extent.Kind);
            Assert.True(ListMarker.ExtentThickness < ListMarker.SelectionThickness);
            Assert.True(ListMarker.CompactHeight < ListMarker.SelectionHeight);
        });
    }

    [Fact]
    public void FormFieldRendersAsPlainUntilItIsToldTheValueIsAnArticle()
    {
        RunOnUIThread(() =>
        {
            Assert.False(new FormField().IsArticle);
            Assert.True(new FormField { IsArticle = true }.IsArticle);
        });
    }

    [Fact]
    public void FormFieldCarriesAHeaderAndNothingElseBecauseNotesLiveInTheGuide()
    {
        RunOnUIThread(() =>
        {
            FormField row = new() { Header = "记录级别" };

            Assert.Equal("记录级别", row.Header);
            Assert.Null(new FormField().Header);
            Assert.Null(typeof(FormField).GetProperty("Hint"));
        });
    }

    [Fact]
    public void FormSectionHidesIconAndCountWhenUnset()
    {
        RunOnUIThread(() =>
        {
            FormSection bare = new();

            Assert.Null(bare.IconKey);
            Assert.Null(bare.Count);

            FormSection filled = new()
            {
                Header = "日志文件",
                IconKey = global::TY.Framework.UI.Icons.IconKeys.File,
                Count = 3
            };

            Assert.Equal("FileIcon", filled.IconKey);
            Assert.Equal(3, filled.Count);
        });
    }

    [Fact]
    public void ThemesPageLoads()
    {
        RunOnUIThread(() =>
        {
            ThemeOptionsStore options = new(_paths, _store);
            ThemesPage page = new(new ThemesViewModel(
                new ThemeService(options, NullLogger<ThemeService>.Instance),
                options,
                new global::TY.Tests.Framework.Common.Helpers.Storage.RecordingStorageShell(),
                new global::TY.Tests.Framework.Common.Contracts.RecordingNotifier()));

            Assert.NotNull(page.Content);
        });
    }

    [Fact]
    public void LoggingPageLoads()
    {
        RunOnUIThread(() =>
        {
            LogOptionsStore options = new(_paths, _store);
            LoggingPage page = new(new LoggingViewModel(
                options,
                new LogFileManager(_paths),
                new global::TY.Tests.Framework.Platform.Logging.RecordingCrashReports(),
                new Serilog.Core.LoggingLevelSwitch(),
                new global::TY.Tests.Framework.Common.Helpers.Storage.RecordingStorageShell(),
                new global::TY.Tests.Framework.Common.Contracts.RecordingClipboard(),
                new global::TY.Tests.Framework.Common.Contracts.RecordingNotifier()));

            Assert.NotNull(page.Content);
        });
    }

    [Fact]
    public void AppIconResolvesNothingWithoutAnApplication()
    {
        RunOnUIThread(() =>
        {
            AppIcon icon = new() { IconKey = global::TY.Framework.UI.Icons.IconKeys.Library };

            Assert.Equal(global::TY.Framework.UI.Icons.IconKeys.Library, icon.IconKey);
            Assert.Equal(System.Windows.Media.Stretch.Uniform, icon.Stretch);
            Assert.Equal(AppIcon.DefaultSize, icon.Width);
            Assert.Equal(AppIcon.DefaultSize, icon.Height);
        });
    }

    [Fact]
    public void AppIconCollapsesWhenTheKeyIsMissing()
    {
        RunOnUIThread(() =>
        {
            AppIcon icon = new();

            Assert.Null(icon.IconKey);

            icon.IconKey = "根本不存在的图标键";

            Assert.Null(icon.Source);
            Assert.Equal(System.Windows.Visibility.Collapsed, icon.Visibility);
        });
    }

    [Fact]
    public void NavigationPanelLoads()
    {
        RunOnUIThread(() =>
        {
            NavigationPanel page = new(new NavigationPanelViewModel(
                "设置",
                [
                    new NavigationLeaf(NavigationGroups.Platform, "日志", global::TY.Framework.UI.Icons.IconKeys.File, 100, () => new object()),
                    new NavigationLeaf(NavigationGroups.Appearance, "主题", global::TY.Framework.UI.Icons.IconKeys.Appearance, 200, () => new object())
                ],
                new DocumentTabHost(
                    NullLogger<DocumentTabHost>.Instance,
                    () => new object()),
                NullLogger<NavigationPanelViewModel>.Instance));

            Assert.NotNull(page.Content);
        });
    }

    private static void RunOnUIThread(Action action)
    {
        global::TY.Tests.Framework.UI.UIThread.Run(action);
    }
}
