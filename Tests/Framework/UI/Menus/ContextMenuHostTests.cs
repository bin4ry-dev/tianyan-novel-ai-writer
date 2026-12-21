using System;
using System.Collections.Generic;
using System.Windows.Controls;
using System.Windows.Input;
using global::TY.Framework.UI.Menus;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Framework.UI.Menus;

public class ContextMenuHostTests
{
    [Fact]
    public void EntriesTurnIntoItemsAndDividersTurnIntoSeparators()
    {
        UIThread.Run(() =>
        {
            RecordingCommand first = new();
            RecordingCommand second = new();

            ContextMenu menu = ContextMenuHost.Build(
            [
                new MenuEntry("一", first),
                MenuEntry.Divider,
                new MenuEntry("二", second)
            ])!;

            Assert.Equal(3, menu.Items.Count);

            MenuItem one = Assert.IsType<MenuItem>(menu.Items[0]);

            Assert.Equal("一", one.Header);
            Assert.Same(first, one.Command);
            Assert.IsType<Separator>(menu.Items[1]);
            Assert.Equal("二", ((MenuItem)menu.Items[2]).Header);
        });
    }

    [Fact]
    public void AnEmptyOrMissingTableProducesNoMenuAtAll()
    {
        UIThread.Run(() =>
        {
            Assert.Null(ContextMenuHost.Build(null));
            Assert.Null(ContextMenuHost.Build([]));
        });
    }

    [Fact]
    public void TheParameterRidesAlongToTheCommand()
    {
        UIThread.Run(() =>
        {
            RecordingCommand command = new();

            ContextMenu menu = ContextMenuHost.Build([new MenuEntry("一", command, 42)])!;

            MenuItem item = (MenuItem)menu.Items[0];

            Assert.Equal(42, item.CommandParameter);
        });
    }

    [Fact]
    public void AnEntryWithoutAnIconKeyLeavesTheIconEmptySoTheRowsStayAligned()
    {
        UIThread.Run(() =>
        {
            ContextMenu menu = ContextMenuHost.Build([new MenuEntry("一", new RecordingCommand())])!;

            Assert.Null(((MenuItem)menu.Items[0]).Icon);
        });
    }

    [Fact]
    public void AttachingTheTableHangsAMenuOnTheElementAndClearingItTakesTheMenuBack()
    {
        UIThread.Run(() =>
        {
            ListBox host = new();

            ContextMenuHost.SetEntries(host, [new MenuEntry("一", new RecordingCommand())]);

            Assert.NotNull(host.ContextMenu);
            Assert.Single(host.ContextMenu.Items);

            ContextMenuHost.SetEntries(host, null);

            Assert.Null(host.ContextMenu);
        });
    }

    [Fact]
    public void RowWalksUpFromWhateverWasClickedToTheContainer()
    {
        UIThread.Run(() =>
        {
            ListBox host = new() { ItemsSource = new[] { "一", "二" } };

            host.Measure(new System.Windows.Size(200, 200));
            host.Arrange(new System.Windows.Rect(0, 0, 200, 200));
            host.UpdateLayout();

            ListBoxItem container = (ListBoxItem)host.ItemContainerGenerator.ContainerFromIndex(1);

            Assert.Same(container, ContextMenuHost.Row(container));
            Assert.Null(ContextMenuHost.Row(host));
            Assert.Null(ContextMenuHost.Row(null));
        });
    }

    [Fact]
    public void RightClickSelectionIsOptInAndCanBeTurnedBackOff()
    {
        UIThread.Run(() =>
        {
            ListBox host = new() { ItemsSource = new[] { "一", "二" } };

            ContextMenuHost.SetSelectsOnRightClick(host, true);

            Assert.True(ContextMenuHost.GetSelectsOnRightClick(host));

            ContextMenuHost.SetSelectsOnRightClick(host, false);

            Assert.False(ContextMenuHost.GetSelectsOnRightClick(host));
        });
    }

    [Fact]
    public void TheStandardTableIsCollapseAllThenRefresh()
    {
        RecordingCommand collapse = new();
        RecordingCommand refresh = new();

        IReadOnlyList<MenuEntry> standard = MenuEntries.Standard(collapse, refresh);

        Assert.Equal(2, standard.Count);
        Assert.Same(collapse, standard[0].Command);
        Assert.Same(refresh, standard[1].Command);
        Assert.Equal(MenuText.CollapseAll, standard[0].Title);
        Assert.Equal(MenuText.Refresh, standard[1].Title);
    }

    [Fact]
    public void ComposePutsADividerBetweenTheOwnEntriesAndTheStandardOnes()
    {
        RecordingCommand command = new();

        IReadOnlyList<MenuEntry> composed = MenuEntries.Compose(
            [new MenuEntry("一", command)],
            MenuEntries.Standard(command, command));

        Assert.Equal(4, composed.Count);
        Assert.True(composed[1].IsDivider);
        Assert.False(composed[0].IsDivider);
    }

    [Fact]
    public void ComposeSkipsTheDividerWhenThereIsNothingAboveIt()
    {
        RecordingCommand command = new();

        IReadOnlyList<MenuEntry> composed = MenuEntries.Compose([], MenuEntries.Standard(command, command));

        Assert.Equal(2, composed.Count);
        Assert.DoesNotContain(composed, entry => entry.IsDivider);
    }

    private sealed class RecordingCommand : ICommand
    {
        public event EventHandler? CanExecuteChanged;

        public int Invocations { get; private set; }

        public bool CanExecute(object? parameter)
        {
            return true;
        }

        public void Execute(object? parameter)
        {
            Invocations++;

            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
