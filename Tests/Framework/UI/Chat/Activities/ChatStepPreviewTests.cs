using System;
using System.Linq;
using global::TY.Framework.UI.Chat;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ChatStepPreviewTests
{
    [Fact]
    public void ALineStillBeingWrittenIsNotShownYet()
    {
        ChatStepPreview preview = new();

        Assert.False(preview.Feed("先确认这本书在不在"));
        Assert.Equal(string.Empty, preview.Latest);

        Assert.True(preview.Feed("库里\n"));
        Assert.Equal("先确认这本书在不在库里", preview.Latest);
    }

    [Fact]
    public void ThePreviewMovesOnOnlyWhenTheNextParagraphsFirstLineIsDone()
    {
        ChatStepPreview preview = new();

        preview.Feed("第一段首行\n第一段第二行\n\n第二段首");

        Assert.Equal("第一段首行", preview.Latest);

        preview.Feed("行\n还在写第二段");

        Assert.Equal("第二段首行", preview.Latest);
    }

    [Fact]
    public void ALineBreakInsideAParagraphDoesNotMoveThePreview()
    {
        ChatStepPreview preview = new();

        preview.Feed("首行\n");

        Assert.False(preview.Feed("同一段第二行\n同一段第三行\n"));
        Assert.Equal("首行", preview.Latest);
    }

    [Fact]
    public void BlankLinesMadeOfSpacesStillSeparateParagraphs()
    {
        ChatStepPreview preview = new();

        preview.Feed("甲\r\n  \r\n\t\r\n乙\r\n");

        Assert.Equal("乙", preview.Latest);
    }

    [Fact]
    public void BoldMarkersAreDroppedFromThePreview()
    {
        ChatStepPreview preview = new();

        preview.Feed("**核对链接**\n");

        Assert.Equal("核对链接", preview.Latest);
        Assert.Equal("核对书名", ChatStepText.FirstLine("\n\n  **核对书名**  \n其余"));
    }

    [Fact]
    public void ACollapsedThoughtAdvancesItsSummaryWithoutPublishingItsBody()
    {
        FixedClock clock = new();
        ChatStep note = new(ChatStepKind.Note, header: ChatText.Thought, clock: clock);

        note.Append("先想第一件\n后面");

        Assert.Equal(string.Empty, note.Body);
        Assert.Equal("先想第一件", note.Summary);
        Assert.True(note.ShowsSummary);
    }

    [Fact]
    public void ASealedThoughtShowsItsVeryFirstLineAndResumesWhenMoreArrives()
    {
        FixedClock clock = new();
        ChatStep note = new(ChatStepKind.Note, header: ChatText.Thought, clock: clock);

        note.Append("开头\n\n中段首行\n中段");
        note.Done();

        Assert.Equal("开头", note.Summary);

        note.Append("\n\n续上的首行\n");

        Assert.Equal("续上的首行", note.Summary);
    }

    [Fact]
    public void AnExpandedThoughtHidesTheSummaryBecauseTheBodyAlreadyShowsIt()
    {
        ChatStep note = new(ChatStepKind.Note, header: ChatText.Thought, body: "一行");

        Assert.True(note.ShowsSummary);

        note.IsExpanded = true;

        Assert.False(note.ShowsSummary);
    }

    [Fact]
    public void ANarrationNeverShowsASummary()
    {
        ChatStep plain = new(ChatStepKind.Note, body: "模型说的话") { Plain = true };

        Assert.False(plain.ShowsSummary);
    }

    [Fact]
    public void AToolRowKeepsWhatWasAskedAfterTheResultComesBack()
    {
        ChatBubble bubble = new(ChatBubbleKind.Reasoning, new FixedClock());

        ChatStepSlot slot = bubble.Call("定位书籍", "定位书籍：恐怖复苏", busy: true, asked: "恐怖复苏");
        ChatStep step = slot.Step;

        Assert.Equal("恐怖复苏", step.Summary);
        Assert.Equal("定位书籍：恐怖复苏", step.Body);
        Assert.True(step.IsBusy);

        slot.Settle("找到 1 本");

        Assert.Equal("恐怖复苏", step.Summary);
        Assert.Equal("找到 1 本", step.Body);
        Assert.False(step.IsBusy);
        Assert.True(step.ShowsSummary);

        step.IsExpanded = true;

        Assert.True(step.ShowsSummary);
    }

    [Fact]
    public void MergedCallsCountInTheSuffixAndKeepEachAskAsItsCaption()
    {
        ChatBubble bubble = new(ChatBubbleKind.Reasoning, new FixedClock());

        bubble.Call("读取条目", "一", busy: false, asked: "角色");
        bubble.Call("读取条目", "二", busy: false, asked: "地点");

        ChatStep step = Assert.Single(bubble.Steps);

        Assert.Equal(ChatText.SummaryTimes(2), step.Suffix);
        Assert.Equal("地点", step.Summary);
        Assert.Equal(["角色", "地点"], [.. step.Parts.Select(part => part.Caption)]);
        Assert.Equal(["一", "二"], [.. step.Parts.Select(part => part.Body)]);
    }

    [Fact]
    public void ASearchRowShowsItsKeywordsAsTheSummary()
    {
        ChatBubble bubble = new(ChatBubbleKind.Reasoning, new FixedClock());

        bubble.Search(["宋代官制"], string.Empty, busy: true);

        ChatStep step = Assert.Single(bubble.Steps);

        Assert.Equal(ChatText.Searched, step.Header);
        Assert.Equal("宋代官制", step.Summary);

        step.Done();

        Assert.Equal("宋代官制", step.Summary);
    }

    [Fact]
    public void SecondsOnlyShowUpOnceThereIsSomethingToCount()
    {
        Assert.Equal(string.Empty, ChatText.SummarySeconds(0));
        Assert.NotEqual(string.Empty, ChatText.SummarySeconds(3));
    }
}
