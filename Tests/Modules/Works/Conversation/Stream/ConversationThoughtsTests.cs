using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Tokens;
using global::TY.Framework.UI.Chat;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationThoughtsTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(10)]
    [InlineData(50)]
    public void DirectChapterThinkingKeepsTheExistingMergeAndAllTextThroughRestore(int chapters)
    {
        using WorksFixture fixture = new();
        FixedClock clock = new();
        ObservableCollection<ChatBubble> messages = [];
        ConversationTranscript transcript = CreateTranscript(messages);
        transcript.Await();
        transcript.Begin(new GenerationTurn.Message("合成逐章计划"));
        string[] thoughts = Enumerable.Range(1, chapters).Select(index => $"第{index}章完整思考：" + new string('想', 2000) + "。\n").ToArray();

        for (int chapter = 0; chapter < chapters; chapter++)
        {
            transcript.Absorb("Work-0001", new GenerationUpdate.Progress(chapter, chapters, $"第{chapter + 1}章"));
            transcript.Absorb("Work-0001", new GenerationUpdate.Working(WorkDomains.ManuscriptKey, string.Empty, thoughts[chapter][..1000]));
            clock.Advance(TimeSpan.FromSeconds(2));
            transcript.Absorb("Work-0001", new GenerationUpdate.Working(WorkDomains.ManuscriptKey, string.Empty, thoughts[chapter][1000..]));
            transcript.Absorb("Work-0001", new GenerationUpdate.Usage(30, 40, 1000));
            clock.Advance(TimeSpan.FromSeconds(30));
        }

        transcript.Settle();
        ConversationRecord record = transcript.Capture();
        ConversationNoteStep step = Assert.Single(record.Notes.SelectMany(note => note.Steps), step => step.Name == WorkDomains.ManuscriptKey);
        Assert.Equal(string.Concat(thoughts), step.Body);
        Assert.Equal(chapters * 2, step.Seconds);
        ObservableCollection<ChatBubble> restored = [];
        CreateTranscript(restored).Restore("Work-0001", record);
        Assert.Equal(step.Body, Assert.Single(restored.SelectMany(bubble => bubble.Steps), item => item.Header == ConversationBubbles.Pondered(WorkDomains.ManuscriptKey)).Body);
        transcript.Await();
        transcript.Begin(new GenerationTurn.Message("下一次运行"));
        transcript.Absorb("Work-0001", new GenerationUpdate.Working(WorkDomains.ManuscriptKey, string.Empty, "下一轮独立思考"));
        transcript.Settle();
        Assert.Equal(new[] { step.Body, "下一轮独立思考" }, transcript.Capture().Notes.SelectMany(note => note.Steps).Where(item => item.Name == WorkDomains.ManuscriptKey).Select(item => item.Body));
        output.WriteLine($"C26 {chapters}章：本轮一个同域思考步骤，完整保留 {step.Body.Length} 字符；恢复逐字相同，下一轮独立。");

        ConversationTranscript CreateTranscript(ObservableCollection<ChatBubble> target)
        {
            return new(target, new UsageMeter(new TokenCounter(), clock), new ConversationCards(fixture.Navigator), clock,
                NullLogger.Instance, _ => { }, (_, _, _, _) => Task.CompletedTask, _ => true);
        }
    }

    [Fact]
    public void DirectThinkingCountsOnlyTheReasoningAndNotTheWritingBetweenRounds()
    {
        FixedClock clock = new();
        ChatBubble panel = new(ChatBubbleKind.Reasoning, clock);
        ConversationNote activity = new() { Kind = ConversationNoteKinds.Activity };

        ConversationThoughts thoughts = new(clock, () => (panel, activity));

        thoughts.Think(string.Empty, WorkDomains.PolishKey, "第一章收一收，");
        clock.Advance(TimeSpan.FromSeconds(3));
        thoughts.Think(string.Empty, WorkDomains.PolishKey, "长句断开；");

        clock.Advance(TimeSpan.FromSeconds(40));
        thoughts.Rest();

        clock.Advance(TimeSpan.FromSeconds(5));
        thoughts.Think(string.Empty, WorkDomains.PolishKey, "第二章把对白提亮，");
        clock.Advance(TimeSpan.FromSeconds(2));
        thoughts.Think(string.Empty, WorkDomains.PolishKey, "换掉重复的词");

        clock.Advance(TimeSpan.FromSeconds(30));
        thoughts.Clear();

        ChatStep step = Assert.Single(panel.Steps);
        ConversationNoteStep noted = Assert.Single(activity.Steps);

        Assert.Equal(5, step.Seconds);
        Assert.Equal(5, noted.Seconds);
        Assert.Equal("第一章收一收，长句断开；第二章把对白提亮，换掉重复的词", noted.Body);
        Assert.Equal(WorkDomains.PolishKey, noted.Name);
        Assert.True(panel.HadThinking);
        Assert.True(activity.Thought);
    }

    [Fact]
    public void WhenTheStagePutsUpAFreshPanelTheNextThinkingLandsThereInsteadOfInTheClosedOne()
    {
        FixedClock clock = new();
        ChatBubble first = new(ChatBubbleKind.Reasoning, clock);
        ConversationNote firstNote = new() { Kind = ConversationNoteKinds.Activity };
        ChatBubble second = new(ChatBubbleKind.Reasoning, clock);
        ConversationNote secondNote = new() { Kind = ConversationNoteKinds.Activity };

        (ChatBubble Panel, ConversationNote Note) standing = (first, firstNote);

        ConversationThoughts thoughts = new(clock, () => standing);

        thoughts.Think(string.Empty, WorkDomains.PolishKey, "第一章的想法");

        standing = (second, secondNote);

        thoughts.Think(string.Empty, WorkDomains.PolishKey, "第三章的想法");

        thoughts.Clear();

        Assert.Equal("第一章的想法", Assert.Single(firstNote.Steps).Body);
        Assert.Equal("第三章的想法", Assert.Single(secondNote.Steps).Body);
        Assert.Single(first.Steps);
        Assert.Single(second.Steps);
    }

    [Fact]
    public void ThinkingUnderAToolCallStaysWhereTheToolPutItAndLeavesThePanelsFlagsAlone()
    {
        FixedClock clock = new();
        ChatBubble panel = new(ChatBubbleKind.Reasoning, clock);
        ConversationNote activity = new() { Kind = ConversationNoteKinds.Activity };

        ConversationThoughts thoughts = new(
            clock,
            () => throw new InvalidOperationException("带调用的思考不该自己开面板"));

        thoughts.Track("call-1", panel, activity);

        thoughts.Think("call-1", WorkDomains.ManuscriptKey, "先定开场，");
        clock.Advance(TimeSpan.FromSeconds(9));
        thoughts.Think("call-1", WorkDomains.ManuscriptKey, "再写回声");

        thoughts.Seal("call-1");
        thoughts.Clear();

        ConversationNoteStep noted = Assert.Single(activity.Steps);

        Assert.Equal("先定开场，再写回声", noted.Body);
        Assert.Equal(0, noted.Seconds);
        Assert.Equal(0, Assert.Single(panel.Steps).Seconds);
        Assert.False(panel.HadThinking);
        Assert.False(activity.Thought);
    }

    [Fact]
    public void ThinkingWithNoDomainOrNoTrackedCallIsDropped()
    {
        FixedClock clock = new();
        int opened = 0;
        ChatBubble panel = new(ChatBubbleKind.Reasoning, clock);
        ConversationNote activity = new() { Kind = ConversationNoteKinds.Activity };

        ConversationThoughts thoughts = new(
            clock,
            () =>
            {
                opened++;

                return (panel, activity);
            });

        thoughts.Think(string.Empty, string.Empty, "没有域");
        thoughts.Think("call-unknown", WorkDomains.PolishKey, "没登记过的调用");

        Assert.Equal(0, opened);
        Assert.Empty(panel.Steps);
        Assert.Empty(activity.Steps);
    }
}
