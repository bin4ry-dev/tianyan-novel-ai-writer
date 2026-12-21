using System;
using System.Collections.Generic;
using System.ComponentModel;
using global::TY.Framework.UI.Chat;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ChatStreamingTests
{
    private const string Break = "\n\n";

    [Fact]
    public void MarkdownTakesShapeWhileTheAnswerIsStillArriving()
    {
        FixedClock clock = new();
        ChatBubble bubble = new(ChatBubbleKind.Assistant, clock);

        Feed(bubble, clock, "# 第一章" + Break);

        Assert.Contains("# 第一章", bubble.Markdown, StringComparison.Ordinal);

        Feed(bubble, clock, "正文第一段。");

        Assert.Contains("# 第一章", bubble.Markdown, StringComparison.Ordinal);
        Assert.Equal("正文第一段。", bubble.Tail);
    }

    [Fact]
    public void TheUnfinishedParagraphStaysOutOfTheRenderedPartSoHalfWrittenSyntaxNeverFlashes()
    {
        FixedClock clock = new();
        ChatBubble bubble = new(ChatBubbleKind.Assistant, clock);

        Feed(bubble, clock, "写好的一段。" + Break);
        Feed(bubble, clock, "**还没写完的粗");

        Assert.DoesNotContain("**", bubble.Markdown, StringComparison.Ordinal);
        Assert.Equal("**还没写完的粗", bubble.Tail);
        Assert.Equal("写好的一段。" + Break + "**还没写完的粗", bubble.Body);
    }

    [Fact]
    public void FinishingHandsTheWholeAnswerToTheRendererAndEmptiesTheTail()
    {
        FixedClock clock = new();
        ChatBubble bubble = new(ChatBubbleKind.Assistant, clock);

        Feed(bubble, clock, "第一段。" + Break);
        Feed(bubble, clock, "第二段。");

        Assert.NotEqual(string.Empty, bubble.Tail);

        bubble.Finish();

        Assert.Equal(bubble.Body, bubble.Markdown);
        Assert.Equal(string.Empty, bubble.Tail);
    }

    [Fact]
    public void AThousandDeltasRenderOncePerParagraphInsteadOfOncePerDelta()
    {
        FixedClock clock = new();
        ChatBubble bubble = new(ChatBubbleKind.Assistant, clock);

        List<string> renders = Watch(bubble, nameof(ChatBubble.Markdown));

        for (int index = 1; index <= 1000; index++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(ChatBubble.MergeWindowMilliseconds + 1));

            bubble.Append(index % 100 == 0 ? "段尾" + Break : "字");
        }

        Assert.Equal(1000 + (10 * (Break.Length + 1)), bubble.Body.Length);
        Assert.True(renders.Count <= 10, $"渲染了 {renders.Count} 次，流式期间退化成逐增量重建");
        Assert.True(renders.Count > 0, "一次都没渲染，这条断言就是空的");
    }

    [Fact]
    public void AnAnswerWithoutAnyParagraphBreakNeverRendersUntilItFinishes()
    {
        FixedClock clock = new();
        ChatBubble bubble = new(ChatBubbleKind.Assistant, clock);

        List<string> renders = Watch(bubble, nameof(ChatBubble.Markdown));

        for (int index = 0; index < 200; index++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(ChatBubble.MergeWindowMilliseconds + 1));

            bubble.Append("字");
        }

        Assert.Empty(renders);
        Assert.Equal(200, bubble.Tail.Length);

        bubble.Finish();

        Assert.Single(renders);
    }

    [Fact]
    public void ACarriageReturnParagraphBreakCountsJustLikeABareNewlineOne()
    {
        FixedClock clock = new();
        ChatBubble bubble = new(ChatBubbleKind.Assistant, clock);

        Feed(bubble, clock, "第一段。\r\n\r\n");
        Feed(bubble, clock, "第二段");

        Assert.Equal("第一段。\r\n\r\n", bubble.Markdown);
        Assert.Equal("第二段", bubble.Tail);
    }

    [Fact]
    public void OnlyTheAnswerBubbleSplitsItsTextBecauseNobodyElseRendersMarkdown()
    {
        FixedClock clock = new();
        ChatBubble reasoning = new(ChatBubbleKind.Reasoning, clock);

        Feed(reasoning, clock, "先想一下。" + Break + "再想一下。");

        Assert.Equal(string.Empty, reasoning.Markdown);
        Assert.Equal(string.Empty, reasoning.Tail);
        Assert.Equal("先想一下。" + Break + "再想一下。", reasoning.Body);
    }

    [Fact]
    public void TheClosedHeaderAddsUpTheSecondsFromEachThinkingRound()
    {
        FixedClock clock = new();
        ChatBubble bubble = new(ChatBubbleKind.Reasoning, clock, ChatText.Reasoning)
        {
            IsExpanded = true
        };

        bubble.MarkThinking();
        bubble.Steps.Add(new ChatStep(ChatStepKind.Note, body: "先想") { Seconds = 4 });
        bubble.Steps.Add(new ChatStep(ChatStepKind.Note, body: "再想") { Seconds = 3 });

        bubble.Reasoned();

        Assert.Equal(ChatText.SummaryReasoned(7), bubble.Header);
        Assert.False(bubble.IsExpanded);
    }

    [Fact]
    public void ClosingTheThinkingBubbleKeepsWhatWasAlreadyThoughtInsteadOfDroppingIt()
    {
        FixedClock clock = new();
        ChatBubble bubble = new(ChatBubbleKind.Reasoning, clock, ChatText.Reasoning);

        bubble.MarkThinking();

        ChatStep note = new(ChatStepKind.Note) { Seconds = 3 };
        note.Append("刚想到的这一段");
        bubble.Steps.Add(note);

        bubble.Reasoned();

        Assert.Equal("刚想到的这一段", Assert.Single(bubble.Steps).Body);
        Assert.Equal(ChatText.SummaryReasoned(3), bubble.Header);
    }

    [Fact]
    public void OneRoundOfThinkingKeepsItsOwnRowSoItFoldsExactlyLikeATurnWithCalls()
    {
        FixedClock clock = new();
        ChatBubble alone = new(ChatBubbleKind.Reasoning, clock, ChatText.Reasoning);

        alone.MarkThinking();
        alone.Steps.Add(new ChatStep(
            ChatStepKind.Note,
            header: ChatText.Thought,
            body: "只想了这一轮",
            clock: clock)
        {
            Seconds = 5
        });

        alone.Reasoned();

        ChatBubble acted = new(ChatBubbleKind.Reasoning, clock, ChatText.Reasoning);

        acted.MarkThinking();
        acted.Steps.Add(new ChatStep(
            ChatStepKind.Note,
            header: ChatText.Thought,
            body: "想了这一轮",
            clock: clock)
        {
            Seconds = 5
        });
        acted.Call("读取", "一条", busy: false);

        acted.Reasoned();

        ChatStep single = Assert.Single(alone.Steps);

        Assert.Equal(ChatText.Thought, single.Header);
        Assert.Equal(acted.Steps[0].Header, single.Header);
        Assert.Equal("只想了这一轮", single.Body);
        Assert.Equal(string.Empty, alone.Body);
        Assert.False(single.IsExpanded);
        Assert.Equal(ChatText.SummaryReasoned(5), alone.Header);
    }

    [Fact]
    public void AThousandReasoningDeltasIntoAClosedStepRaiseNoBodyChangeUntilItIsFlushed()
    {
        FixedClock clock = new();
        ChatStep note = new(ChatStepKind.Note, clock: clock);

        int changed = 0;

        note.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ChatStep.Body))
            {
                changed++;
            }
        };

        for (int index = 0; index < 1000; index++)
        {
            note.Append("想");
        }

        Assert.Equal(0, changed);
        Assert.Equal(1000, note.Text.Length);
        Assert.Equal(string.Empty, note.Body);

        note.Flush();

        Assert.Equal(1, changed);
        Assert.Equal(1000, note.Body.Length);
    }

    [Fact]
    public void AnOpenReasoningStepRepaintsAtMostOncePerMergeWindow()
    {
        FixedClock clock = new();
        ChatStep note = new(ChatStepKind.Note, clock: clock) { IsExpanded = true };

        int changed = 0;

        note.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ChatStep.Body))
            {
                changed++;
            }
        };

        for (int index = 0; index < 1000; index++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(1));

            note.Append("想");
        }

        note.Flush();

        Assert.Equal(1000, note.Body.Length);
        Assert.True(changed <= 1000 / ChatBubble.MergeWindowMilliseconds + 2, $"刷新了 {changed} 次");
        Assert.True(changed > 1, "展开着却一次都没刷新，流式过程看不见");
    }

    [Fact]
    public void OpeningAStepMidStreamShowsEverythingThoughtSoFar()
    {
        FixedClock clock = new();
        ChatStep note = new(ChatStepKind.Note, clock: clock);

        note.Append("先想");
        note.Append("再想");

        Assert.Equal(string.Empty, note.Body);

        note.IsExpanded = true;

        Assert.Equal("先想再想", note.Body);
    }

    [Fact]
    public void ClosingTheBubbleFlushesAStepThatWasStillBuffering()
    {
        FixedClock clock = new();
        ChatBubble bubble = new(ChatBubbleKind.Reasoning, clock, ChatText.Reasoning);

        bubble.MarkThinking();

        ChatStep note = new(ChatStepKind.Note, clock: clock) { Seconds = 2 };

        bubble.Steps.Add(note);
        note.Append("缓冲里");
        note.Append("还没刷");

        bubble.Reasoned();

        Assert.Equal("缓冲里还没刷", Assert.Single(bubble.Steps).Body);
    }

    [Fact]
    public void ACallAfterANoteStartsItsOwnRowEvenWhenTheToolMatchesTheRowBeforeTheNote()
    {
        ChatBubble bubble = new(ChatBubbleKind.Reasoning, new FixedClock());

        bubble.Call("读取", "一", busy: false);
        bubble.Steps.Add(new ChatStep(ChatStepKind.Note, body: "想一下"));
        bubble.Call("读取", "二", busy: false);

        Assert.Equal(3, bubble.Steps.Count);
        Assert.False(bubble.Steps[0].IsMerged);
        Assert.False(bubble.Steps[2].IsMerged);
    }

    [Fact]
    public void ASkeletonCarriesTheNeutralRunningLineBecauseNotEveryModelThinksOutLoud()
    {
        ChatBubble bubble = new(ChatBubbleKind.Skeleton, new FixedClock(), ChatText.StatusRunning);

        Assert.Equal(ChatText.StatusRunning, bubble.Header);
        Assert.False(bubble.Folds);
        Assert.Equal(string.Empty, bubble.Body);
    }

    [Fact]
    public void AFinishedAnswerCanStillBeResumedAndFinishedAgainWithNothingLost()
    {
        FixedClock clock = new();
        ChatBubble bubble = new(ChatBubbleKind.Assistant, clock);

        Feed(bubble, clock, "第一段。" + Break);
        Feed(bubble, clock, "第二段");

        bubble.Finish();
        bubble.Finish();

        Assert.Equal("第一段。" + Break + "第二段", bubble.Body);

        bubble.Append("接着写。");
        bubble.Finish();

        Assert.Equal("第一段。" + Break + "第二段接着写。", bubble.Body);
        Assert.Equal(bubble.Body, bubble.Markdown);
        Assert.Equal(string.Empty, bubble.Tail);
    }

    [Fact]
    public void NoticesKeepJoiningAfterTheBubbleFinishedAndAfterTextWasAppended()
    {
        ChatBubble bubble = new(ChatBubbleKind.Issue, new FixedClock());

        bubble.AddNotice(new ChatNotice("一", "第一条", ChatBubbleTone.Notice));
        bubble.Append("追加");
        bubble.Finish();
        bubble.AddNotice(new ChatNotice("二", "第二条", ChatBubbleTone.Warning));

        Assert.Equal("第一条" + Environment.NewLine + "第二条", bubble.Body);
    }

    [Fact]
    public void HushingHandsBackEverythingSaidAndTheNextAsideStartsFromNothing()
    {
        FixedClock clock = new();
        ChatBubble bubble = new(ChatBubbleKind.Reasoning, clock);

        bubble.Speak("先想甲，");
        clock.Advance(TimeSpan.FromMilliseconds(ChatBubble.MergeWindowMilliseconds + 1));
        bubble.Speak("再想乙");

        Assert.Equal("先想甲，再想乙", bubble.Hush());
        Assert.False(bubble.Speaking);
        Assert.Equal(string.Empty, bubble.Live);
        Assert.Equal(string.Empty, bubble.Hush());

        bubble.Speak("另起一句");

        Assert.True(bubble.Speaking);
        Assert.Equal("另起一句", bubble.Live);
    }

    private static void Feed(ChatBubble bubble, FixedClock clock, string delta)
    {
        clock.Advance(TimeSpan.FromMilliseconds(ChatBubble.MergeWindowMilliseconds + 1));

        bubble.Append(delta);
    }

    private static List<string> Watch(ChatBubble bubble, string property)
    {
        List<string> seen = [];

        ((INotifyPropertyChanged)bubble).PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == property)
            {
                seen.Add(bubble.Markdown);
            }
        };

        return seen;
    }
}
