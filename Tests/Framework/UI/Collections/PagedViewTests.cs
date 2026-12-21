using System;
using System.Collections.Generic;
using System.Linq;
using global::TY.Framework.UI.Collections;
using Xunit;

namespace TY.Tests.Framework.UI.Collections;

public class PagedViewTests
{
    [Fact]
    public void AFreshViewUsesTwoColumnsAndTenItemsPerPage()
    {
        PagedView<Row> view = View(25);

        Assert.True(view.IsTwoColumns);
        Assert.Equal(2, view.Columns);
        Assert.Equal(PagedView<Row>.DefaultPageSize, view.PageSize);
        Assert.Equal(10, view.Page.Count);
        Assert.Equal(25, view.Total);
        Assert.Equal(3, view.PageCount);
        Assert.Equal(1, view.PageNumber);
        Assert.Equal("第 1 项", view.Page[0].Name);
        Assert.False(view.HasPrevious);
        Assert.True(view.HasNext);
    }

    [Fact]
    public void TurningPagesWalksTheWindowAndStopsAtBothEnds()
    {
        PagedView<Row> view = View(25);

        view.NextCommand.Execute(null);

        Assert.Equal("第 11 项", view.Page[0].Name);

        view.NextCommand.Execute(null);

        Assert.Equal(3, view.PageNumber);
        Assert.Equal(5, view.Page.Count);
        Assert.False(view.HasNext);
        Assert.False(view.NextCommand.CanExecute(null));

        view.PreviousCommand.Execute(null);
        view.PreviousCommand.Execute(null);

        Assert.Equal(1, view.PageNumber);
        Assert.False(view.PreviousCommand.CanExecute(null));
    }

    [Fact]
    public void FilteringIsCaseInsensitiveAndCountsOnlyWhatMatched()
    {
        PagedView<Row> view = View(25);

        view.Filter = "第 2";

        Assert.Equal(7, view.Total);
        Assert.All(view.Matched, row => Assert.Contains("第 2", row.Name, StringComparison.Ordinal));

        view.Filter = "ITEM-13";

        Assert.Equal("第 13 项", Assert.Single(view.Matched).Name);
    }

    [Fact]
    public void FilteringGoesBackToTheFirstPageSoTheResultIsNeverOffScreen()
    {
        PagedView<Row> view = View(25);

        view.NextCommand.Execute(null);
        view.NextCommand.Execute(null);

        Assert.Equal(3, view.PageNumber);

        view.Filter = "item-1";

        Assert.Equal(1, view.PageNumber);
        Assert.NotEmpty(view.Page);
    }

    [Fact]
    public void SwitchingToOneColumnShowsFiveItemsAndKeepsTheFirstVisibleItem()
    {
        PagedView<Row> view = View(25);

        view.NextCommand.Execute(null);
        view.ToggleLayoutCommand.Execute(null);

        Assert.False(view.IsTwoColumns);
        Assert.Equal(1, view.Columns);
        Assert.Equal(PagedView<Row>.SingleColumnPageSize, view.PageSize);
        Assert.Equal(5, view.Page.Count);
        Assert.Equal(3, view.PageNumber);
        Assert.Equal("第 11 项", view.Page[0].Name);
        Assert.Equal(5, view.PageCount);
    }

    [Fact]
    public void SwitchingBackToTwoColumnsShowsTenItemsAndKeepsTheFirstVisibleItem()
    {
        PagedView<Row> view = View(25);

        view.IsTwoColumns = false;
        view.NextCommand.Execute(null);
        view.NextCommand.Execute(null);
        view.ToggleLayoutCommand.Execute(null);

        Assert.True(view.IsTwoColumns);
        Assert.Equal(2, view.Columns);
        Assert.Equal(PagedView<Row>.DefaultPageSize, view.PageSize);
        Assert.Equal(10, view.Page.Count);
        Assert.Equal(2, view.PageNumber);
        Assert.Equal("第 11 项", view.Page[0].Name);
        Assert.Equal(3, view.PageCount);
    }

    [Fact]
    public void AFilterThatMatchesNothingLeavesOnePageAndSaysItIsEmpty()
    {
        PagedView<Row> view = View(25);

        view.Filter = "没有这一项";

        Assert.True(view.IsEmpty);
        Assert.Empty(view.Page);
        Assert.Equal(0, view.Total);
        Assert.Equal(1, view.PageCount);
        Assert.False(view.HasNext);
    }

    [Fact]
    public void ResettingKeepsTheFilterButGoesBackToTheFirstPage()
    {
        PagedView<Row> view = View(25);

        view.Filter = "item";
        view.NextCommand.Execute(null);

        view.Reset(Rows(3));

        Assert.Equal(1, view.PageNumber);
        Assert.Equal(3, view.Total);
        Assert.Equal(3, view.All.Count);
    }

    [Fact]
    public void AnEmptySourceStillReportsOnePageSoTheStripNeverReadsZero()
    {
        PagedView<Row> view = View(0);

        Assert.Equal(1, view.PageCount);
        Assert.Equal(1, view.PageNumber);
        Assert.True(view.IsEmpty);
        Assert.Contains("0", view.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSummaryNamesThePageTheCountAndTheTotal()
    {
        PagedView<Row> view = View(25);

        Assert.Equal("第 1 / 3 页，共 25 条", view.Summary);
    }

    [Fact]
    public void ColumnsAndPageSizeAnnounceTheLayoutChange()
    {
        PagedView<Row> view = View(25);
        List<string> changed = [];

        view.PropertyChanged += (_, args) => changed.Add(args.PropertyName ?? string.Empty);

        view.IsTwoColumns = false;

        Assert.Contains(nameof(PagedView<Row>.Columns), changed);
        Assert.Contains(nameof(PagedView<Row>.PageSize), changed);
        Assert.Equal(1, view.Columns);
        Assert.Equal(5, view.PageSize);
    }

    private static PagedView<Row> View(int count)
    {
        PagedView<Row> view = new(row => row.Name + " " + row.Key);

        view.Reset(Rows(count));

        return view;
    }

    private static Row[] Rows(int count)
    {
        return [.. Enumerable.Range(1, count).Select(index => new Row($"第 {index} 项", $"item-{index}"))];
    }

    private sealed record Row(string Name, string Key);
}
