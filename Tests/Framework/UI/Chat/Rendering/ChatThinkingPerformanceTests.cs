using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using global::TY.Framework.UI.Chat;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ChatThinkingPerformanceTests(ITestOutputHelper output)
{
    [Theory(Explicit = true)]
    [InlineData(8_000)]
    [InlineData(64_000)]
    [InlineData(256_000)]
    public void ExpandedThinkingReportsOpeningAndStreamingCosts(int characters)
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            string initial = Body(characters);
            FixedClock clock = new();
            ChatStep thought = new(ChatStepKind.Note, header: "拆书的思考", body: initial, clock: clock, iconKey: "ThinkIcon")
            {
                IsExpanded = true
            };
            ChatBubble panel = new(ChatBubbleKind.Reasoning, clock, ChatText.StatusThinking, busy: true) { IsExpanded = true };
            panel.Steps.Add(thought);
            ListBox messages = ChatMessageLayoutTests.CreateList([panel]);
            Window window = ChatMessageLayoutTests.Offscreen(messages, 520);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch opening = Stopwatch.StartNew();

            try
            {
                window.Show();
                window.UpdateLayout();
                opening.Stop();
                List<double> updates = [];
                long beforeUpdates = GC.GetAllocatedBytesForCurrentThread();

                for (int index = 0; index < 24; index++)
                {
                    clock.Advance(TimeSpan.FromMilliseconds(60));
                    Stopwatch timer = Stopwatch.StartNew();
                    thought.Append("继续核对人物动机和前后关系，保留所有已经写下的内容。\n");
                    window.UpdateLayout();
                    timer.Stop();
                    updates.Add(timer.Elapsed.TotalMilliseconds);
                }

                updates.Sort();
                output.WriteLine(JsonSerializer.Serialize(new
                {
                    Scenario = "ExpandedThinking",
                    Characters = characters,
                    OpeningMilliseconds = opening.Elapsed.TotalMilliseconds,
                    OpeningAndUpdatesBytes = GC.GetAllocatedBytesForCurrentThread() - allocated,
                    UpdateBytes = GC.GetAllocatedBytesForCurrentThread() - beforeUpdates,
                    MedianUpdateMilliseconds = updates[updates.Count / 2],
                    P95UpdateMilliseconds = updates[(int)(updates.Count * 0.95)],
                    MaximumUpdateMilliseconds = updates[^1],
                    TextBlocks = ChatMessageLayoutTests.All<TextBlock>(messages).Count(),
                    Headers = ChatMessageLayoutTests.All<ToggleButton>(messages).Count(),
                    Height = ChatMessageLayoutTests.All<ScrollViewer>(messages).First(view => view.MaxHeight == 240).ActualHeight
                }));

                Assert.StartsWith(initial, thought.Text);
                Assert.True(updates[(int)(updates.Count * 0.95)] < 16,
                    $"{characters} 字符思考的 P95 刷新耗时 {updates[(int)(updates.Count * 0.95)]:F2} 毫秒超过单帧预算");
                Assert.True(GC.GetAllocatedBytesForCurrentThread() - beforeUpdates < 20_000_000,
                    "24 次思考刷新分配超过 20 MB，疑似退回全文排版");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Theory(Explicit = true)]
    [InlineData(false, 1000)]
    [InlineData(true, 1000)]
    public void ManyThinkingRowsReportRealizedControlsAndOpeningCosts(bool expanded, int count)
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            FixedClock clock = new();
            ChatBubble panel = new(ChatBubbleKind.Reasoning, clock, ChatText.Reasoning) { IsExpanded = expanded };
            string body = Body(2000);

            for (int index = 0; index < count; index++)
            {
                panel.Steps.Add(new ChatStep(ChatStepKind.Note, header: "思考 " + index, body: body, iconKey: "ThinkIcon"));
            }

            ListBox messages = ChatMessageLayoutTests.CreateList([panel]);
            Window window = ChatMessageLayoutTests.Offscreen(messages, 520);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch timer = Stopwatch.StartNew();

            try
            {
                window.Show();
                window.UpdateLayout();
                timer.Stop();
                output.WriteLine(JsonSerializer.Serialize(new
                {
                    Scenario = "ManyThinkingRows",
                    Expanded = expanded,
                    Count = count,
                    OpeningMilliseconds = timer.Elapsed.TotalMilliseconds,
                    AllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before,
                    TextBlocks = ChatMessageLayoutTests.All<TextBlock>(messages).Count(),
                    Headers = ChatMessageLayoutTests.All<ToggleButton>(messages).Count()
                }));

                Assert.InRange(ChatMessageLayoutTests.All<ToggleButton>(messages).Count(), 1, 50);
                Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 10_000_000);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact(Explicit = true)]
    public void RepeatedCallsReportTheirCumulativeProjectionCost()
    {
        FixedClock clock = new();
        ChatBubble panel = new(ChatBubbleKind.Reasoning, clock, ChatText.Reasoning);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Stopwatch timer = Stopwatch.StartNew();

        for (int index = 0; index < 1000; index++)
        {
            panel.Call("读取条目", "找到条目 " + index + Body(200), busy: false, asked: "条目 " + index);
        }

        timer.Stop();
        ChatStep merged = Assert.Single(panel.Steps);
        output.WriteLine(JsonSerializer.Serialize(new
        {
            Scenario = "MergedCalls",
            Calls = merged.Calls,
            Milliseconds = timer.Elapsed.TotalMilliseconds,
            AllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before
        }));
        Assert.Equal(1000, merged.Calls);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 10_000_000,
            "千次调用的合并投影仍在重复创建全部正文或明细");
    }

    [Theory(Explicit = true)]
    [InlineData(256_000, false)]
    [InlineData(1_000_000, true)]
    public void VeryLongThinkingReportsViewportAndNoNewlineCosts(int characters, bool lineBreaks)
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            string initial = lineBreaks ? Body(characters) : new string('想', characters);
            ChatStep step = new(ChatStepKind.Note, body: initial, clock: new FixedClock()) { IsExpanded = true };
            ChatThinkingText view = new() { Source = step.Buffer, FontSize = 12, Width = 450 };
            Window window = ChatMessageLayoutTests.Offscreen(view, 520);
            Stopwatch timer = Stopwatch.StartNew();

            try
            {
                window.Show();
                window.UpdateLayout();
                timer.Stop();
                double opening = timer.Elapsed.TotalMilliseconds;
                long before = GC.GetAllocatedBytesForCurrentThread();
                List<double> frames = [];
                timer.Restart();

                for (int index = 0; index < 10; index++)
                {
                    Stopwatch frame = Stopwatch.StartNew();
                    step.Buffer.Append("再想一小段。");
                    step.Buffer.Publish();
                    window.UpdateLayout();
                    frame.Stop();
                    frames.Add(frame.Elapsed.TotalMilliseconds);
                }

                timer.Stop();
                frames.Sort();
                output.WriteLine(JsonSerializer.Serialize(new
                {
                    Scenario = "VeryLongThinking",
                    Characters = characters,
                    LineBreaks = lineBreaks,
                    OpeningMilliseconds = opening,
                    TenUpdatesMilliseconds = timer.Elapsed.TotalMilliseconds,
                    MedianUpdateMilliseconds = frames[5],
                    P95UpdateMilliseconds = frames[9],
                    UpdateBytes = GC.GetAllocatedBytesForCurrentThread() - before,
                    VisibleLogicalLines = view.TextArea.TextView.VisualLines.Count,
                    TotalLogicalLines = view.Document.LineCount
                }));

                Assert.Equal(characters + 10 * "再想一小段。".Length, view.PlainText.Length);
                Assert.True(frames[9] < 16, $"极长思考刷新 P95 为 {frames[9]:F2} 毫秒");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact(Explicit = true)]
    public void SustainedStreamingReportsEarlyAndLateFrameCostsWithoutRetainingUndoHistory()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            FixedClock clock = new();
            ChatStep step = new(ChatStepKind.Note, clock: clock) { IsExpanded = true };
            ChatThinkingText view = new() { Source = step.Buffer, FontSize = 12, Width = 450 };
            Window window = ChatMessageLayoutTests.Offscreen(view, 520);
            string delta = Body(2000) + "\n";

            try
            {
                window.Show();
                window.UpdateLayout();

                for (int phase = 0; phase < 4; phase++)
                {
                    List<double> elapsed = [];
                    long before = GC.GetAllocatedBytesForCurrentThread();

                    for (int index = 0; index < 200; index++)
                    {
                        clock.Advance(TimeSpan.FromMilliseconds(60));
                        Stopwatch frame = Stopwatch.StartNew();
                        step.Append(delta);
                        window.UpdateLayout();
                        frame.Stop();
                        elapsed.Add(frame.Elapsed.TotalMilliseconds);
                    }

                    elapsed.Sort();
                    output.WriteLine(JsonSerializer.Serialize(new
                    {
                        Scenario = "SustainedThinking",
                        Phase = phase + 1,
                        Characters = view.AppliedCharacters,
                        MedianMilliseconds = elapsed[100],
                        P95Milliseconds = elapsed[190],
                        AllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before,
                        VisibleLines = view.TextArea.TextView.VisualLines.Count,
                        TotalLines = view.Document.LineCount
                    }));
                    Assert.False(view.Document.UndoStack.CanUndo);
                    Assert.InRange(view.TextArea.TextView.VisualLines.Count, 1, 30);
                    Assert.True(elapsed[190] < 16, $"持续流式第 {phase + 1} 阶段 P95 为 {elapsed[190]:F2} 毫秒");
                }

                step.Done();
                Assert.Equal(ChatProseText.Normalize(step.Body), view.PlainText);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact(Explicit = true)]
    public void IdleWarmupReportsTheFirstVisibleThinkingViewportCost()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble panel = new(ChatBubbleKind.Reasoning, new FixedClock(), ChatText.Reasoning) { IsExpanded = true };
            panel.Steps.Add(new ChatStep(ChatStepKind.Note, body: Body(64_000)) { IsExpanded = true });
            ListBox messages = ChatMessageLayoutTests.CreateList([panel]);
            Window window = ChatMessageLayoutTests.Offscreen(messages, 520);
            ChatDocuments.Warm(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Stopwatch timer = Stopwatch.StartNew();

            try
            {
                window.Show();
                window.UpdateLayout();
                timer.Stop();
                output.WriteLine(JsonSerializer.Serialize(new
                {
                    Scenario = "IdleWarmedThinking",
                    OpeningMilliseconds = timer.Elapsed.TotalMilliseconds,
                    Characters = Assert.Single(ChatMessageLayoutTests.All<ChatThinkingText>(messages)).AppliedCharacters
                }));
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static string Body(int characters)
    {
        const string line = "先核对已有设定，再分析角色的动机与故事因果。保留中文、English、数字 123 和必要的换行。\n";
        return string.Concat(Enumerable.Repeat(line, characters / line.Length + 1))[..characters];
    }
}
