using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using global::TY.Framework.UI.Chat;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public sealed class ChatStreamingProbeTests(ITestOutputHelper output)
{
    private static readonly int[] Steps = [3, 5, 8, 13];

    [Fact(Explicit = true)]
    public void ReportWhatALongStreamedAnswerCostsTheUiThread()
    {
        ProbeReport report = new("流式渲染");

        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            for (int round = 0; round <= report.Repeat; round++)
            {
                report.Warming = round == 0;

                Stream(report, "D1 带格式的长回答", Markdown(60), false);
                Stream(report, "D3 只有单换行的长回答", Plain(12000), false);
                Stream(report, "D4 流式中途选中第一段", Markdown(30), true);
            }
        });

        report.Write(output);
    }

    private static void Stream(ProbeReport report, string name, string answer, bool select)
    {
        FixedClock clock = new();
        ChatBubble bubble = new(ChatBubbleKind.Assistant, clock, busy: true);
        ListBox list = ChatMessageLayoutTests.CreateList([bubble]);
        Window window = ChatMessageLayoutTests.Offscreen(list);
        MessageScroller scroller = new();

        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        Dictionary<DispatcherOperation, long> loading = [];
        double loaded = 0;
        int loads = 0;

        void OnStarted(object? sender, DispatcherHookEventArgs args)
        {
            if (args.Operation.Priority == DispatcherPriority.Loaded)
            {
                loading[args.Operation] = Stopwatch.GetTimestamp();
            }
        }

        void OnCompleted(object? sender, DispatcherHookEventArgs args)
        {
            if (loading.Remove(args.Operation, out long at))
            {
                loaded += Stopwatch.GetElapsedTime(at).TotalMilliseconds;
                loads++;
            }
        }

        dispatcher.Hooks.OperationStarted += OnStarted;
        dispatcher.Hooks.OperationCompleted += OnCompleted;

        try
        {
            window.Height = 720;
            window.Show();
            window.UpdateLayout();
            scroller.Attach(list);

            ChatMessageBody body = ChatMessageLayoutTests.All<ChatMessageBody>(list).Single();
            List<double> chunks = [];
            string selected = string.Empty;
            int fed = 0;
            int step = 0;

            report.Measure(name + " 全程", () =>
            {
                while (fed < answer.Length)
                {
                    int next = Math.Min(answer.Length, fed + Steps[step++ % Steps.Length]);
                    long started = Stopwatch.GetTimestamp();

                    clock.Advance(TimeSpan.FromMilliseconds(ChatBubble.MergeWindowMilliseconds + 1));
                    bubble.Append(answer[fed..next]);
                    window.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

                    chunks.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                    fed = next;

                    if (select
                        && selected.Length == 0
                        && body.Document.Blocks.Count > 6
                        && body.Document.Blocks.FirstBlock is Paragraph first)
                    {
                        body.IsSelectionEnabled = true;
                        body.Selection.Select(first.ContentStart.GetPositionAtOffset(1)!, first.ContentStart.GetPositionAtOffset(4)!);
                        selected = body.SelectedText;
                    }
                }

                bubble.Finish();
                window.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

                return chunks.Count;
            });

            double[] sorted = [.. chunks.Order()];

            report.Count(name + " 单块中位毫秒", sorted[sorted.Length / 2]);
            report.Count(name + " 单块 P95 毫秒", sorted[(int)Math.Ceiling(sorted.Length * 0.95) - 1]);
            report.Count(name + " 单块最长毫秒", sorted[^1]);
            report.Count(name + " Markdown 转换次数", Read(body, "RenderPasses"));
            report.Count(name + " 跟随滚动次数", scroller.Flushes);
            report.Count(name + " 跟随滚动所在的 Loaded 操作共计毫秒", loaded);
            report.Count(name + " 跟随滚动所在的 Loaded 操作个数", loads);

            ScrollViewer viewer = scroller.Viewer!;

            report.Output(name + " 收尾", string.Join(
                "|",
                bubble.Body.Length,
                bubble.Markdown.Length,
                bubble.Tail.Length,
                body.Document.Blocks.Count,
                Math.Abs(viewer.ScrollableHeight - viewer.VerticalOffset) < 1,
                selected,
                select ? body.SelectedText : string.Empty));
        }
        finally
        {
            dispatcher.Hooks.OperationStarted -= OnStarted;
            dispatcher.Hooks.OperationCompleted -= OnCompleted;
            scroller.Detach();
            window.Close();
        }
    }

    private static double Read(ChatMessageBody body, string property)
    {
        return body.GetType().GetProperty(property)?.GetValue(body) is int value ? value : -1;
    }

    private static string Markdown(int sections)
    {
        StringBuilder text = new();

        for (int section = 1; section <= sections; section++)
        {
            text.Append("## 第").Append(section).Append("节\n\n");
            text.Append("这一节先交代背景，山门前的雪停了，石阶上只剩几行脚印，风从松林里穿过去。\n\n");
            text.Append("- 人物：林昭\n- 地点：御剑宗\n- 事件：旧年的约定\n\n");
            text.Append("然后写对话，两个人在客栈里坐了很久，谁也没有先开口，桌上的茶已经凉透。\n\n");

            if (section % 4 == 0)
            {
                text.Append("```text\n伏笔：第").Append(section).Append("节埋下\n\n回收：待定\n```\n\n");
            }

            if (section % 5 == 0)
            {
                text.Append("> 旁白：码头的风裹着咸味。\n\n");
            }
        }

        return text.ToString();
    }

    private static string Plain(int length)
    {
        StringBuilder text = new();

        while (text.Length < length)
        {
            text.Append("一行只用单换行分开的正文，没有空行，所以一直留在尾巴里。\n");
        }

        return text.ToString();
    }
}
