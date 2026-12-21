using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using global::TY.Framework.UI.Chat;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public sealed class ChatSeamsTests(ITestOutputHelper output)
{
    internal static readonly (string Name, string Markdown)[] Samples =
    [
        ("段落", "第一段，讲的是山门。\n\n第二段，讲的是客栈。\n\n第三段，讲的是码头。\n\n"),
        ("标题与段落", "# 第一章\n\n正文第一段。\n\n## 小节\n\n正文第二段。\n\n"),
        ("紧凑列表后接段落", "要点：\n\n- 甲\n- 乙\n- 丙\n\n说完了。\n\n"),
        ("松散列表", "- 第一项\n\n- 第二项\n\n- 第三项\n\n收尾。\n\n"),
        ("有序列表断开", "1. 一\n2. 二\n\n中间一段。\n\n3. 三\n4. 四\n\n"),
        ("列表续段", "- 第一项\n\n  第一项的续段\n\n- 第二项\n\n"),
        ("引用多段", "> 引用第一段\n\n> 引用第二段\n\n正文。\n\n"),
        ("围栏代码含空行", "看代码：\n\n```csharp\nint a = 1;\n\nint b = 2;\n```\n\n完。\n\n"),
        ("缩进代码", "代码如下：\n\n    int a = 1;\n\n    int b = 2;\n\n完。\n\n"),
        ("表格", "| 列一 | 列二 |\n| --- | --- |\n| 甲 | 乙 |\n\n表后一段。\n\n"),
        ("分隔线", "上面。\n\n---\n\n下面。\n\n"),
        ("嵌套列表", "- 外层\n  - 内层一\n  - 内层二\n- 外层二\n\n结束。\n\n"),
        ("引用式链接", "见 [文档][1]。\n\n后面一段。\n\n[1]: https://example.com\n\n"),
        ("回车换行", "第一段。\r\n\r\n第二段。\r\n\r\n- 甲\r\n- 乙\r\n\r\n完。\r\n\r\n"),
        ("长回复", Long())
    ];

    [Fact(Explicit = true)]
    public void ReportWhereCuttingAtABlankLineChangesWhatMdXamlProduces()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            MdXaml.Markdown engine = new();

            foreach ((string name, string markdown) in Samples)
            {
                string whole = Describe(Joined(engine, [markdown]));
                List<int> cuts = Cuts(markdown);
                List<string> broken = [];

                foreach (int cut in cuts)
                {
                    string pieces = Describe(Joined(engine, [markdown[..cut], markdown[cut..]]));

                    if (!string.Equals(whole, pieces, StringComparison.Ordinal))
                    {
                        string before = markdown[..cut].TrimEnd().Split('\n')[^1];
                        string after = markdown[cut..].TrimStart().Split('\n')[0];

                        broken.Add($"「{before.Trim()}」|「{after.Trim()}」");
                    }
                }

                output.WriteLine($"{name}：{cuts.Count} 个切点，{broken.Count} 个不等价 {string.Join("；", broken)}");
            }
        });
    }

    [Fact]
    public void EveryStreamedAnswerLooksExactlyLikeOneRenderedFreshAtEverySettleAndAtTheEnd()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            foreach ((string name, string markdown) in Samples)
            {
                Streamed run = Streamed.Open();

                try
                {
                    string settled = string.Empty;
                    int checkpoints = 0;

                    for (int stop = 7; ; stop = Math.Min(markdown.Length, stop + 7))
                    {
                        run.Feed(markdown[..stop]);

                        if (!string.Equals(run.Bubble.Markdown, settled, StringComparison.Ordinal))
                        {
                            settled = run.Bubble.Markdown;
                            checkpoints++;

                            (string fresh, string freshMarkdown, string freshTail) = run.Fresh(markdown[..stop]);

                            Assert.Equal(freshMarkdown, run.Bubble.Markdown);
                            Assert.Equal(freshTail, run.Bubble.Tail);
                            Assert.True(
                                string.Equals(fresh, run.Describe(), StringComparison.Ordinal),
                                $"{name} 在第 {stop} 字处与整份渲染不一致：\n流式：\n{run.Describe()}\n整份：\n{fresh}");
                        }

                        if (stop == markdown.Length)
                        {
                            break;
                        }
                    }

                    run.Bubble.Finish();
                    run.Settle();

                    Assert.Equal(run.Fresh(markdown).Description, run.Describe());
                    Assert.True(checkpoints > 0, $"{name} 一次都没有定稿，这一项没测到东西");

                    if (name == "段落")
                    {
                        Assert.Equal(2, Counted(run.Body, "FullRenders"));
                    }

                    if (name == "长回复")
                    {
                        Assert.True(
                            Counted(run.Body, "FullRenders") * 3 < Counted(run.Body, "RenderPasses"),
                            $"长回复整份重转了 {Counted(run.Body, "FullRenders")} 次，共转换 {Counted(run.Body, "RenderPasses")} 次");
                    }
                }
                finally
                {
                    run.Close();
                }
            }
        });
    }

    [Fact]
    public void ASelectionInASettledParagraphSurvivesTheNextParagraphSettlingWithoutAFullRerender()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Streamed run = Streamed.Open();

            try
            {
                run.Feed("第一段，讲的是山门。\n\n第二段");

                run.Body.IsSelectionEnabled = true;

                Paragraph first = (Paragraph)run.Body.Document.Blocks.FirstBlock;

                run.Body.Selection.Select(first.ContentStart.GetPositionAtOffset(1)!, first.ContentStart.GetPositionAtOffset(5)!);

                string selected = run.Body.SelectedText;
                int full = Counted(run.Body, "FullRenders");

                run.Feed("第一段，讲的是山门。\n\n第二段，讲的是客栈。\n\n第三段");

                Assert.Equal("第一段，讲的是山门。\n\n第二段，讲的是客栈。\n\n", run.Bubble.Markdown);
                Assert.Equal(full, Counted(run.Body, "FullRenders"));
                Assert.False(string.IsNullOrEmpty(selected));
                Assert.Equal(selected, run.Body.SelectedText);
            }
            finally
            {
                run.Close();
            }
        });
    }

    [Fact]
    public void ASelectionInsideTheUnsettledTailIsKeptWhenThatTailSettles()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Streamed run = Streamed.Open();

            try
            {
                run.Feed("第一段，讲的是山门。\n\n第二段，讲的是客栈");

                run.Body.IsSelectionEnabled = true;

                Paragraph tail = (Paragraph)run.Body.Document.Blocks.LastBlock;

                run.Body.Selection.Select(tail.ContentStart.GetPositionAtOffset(1)!, tail.ContentStart.GetPositionAtOffset(4)!);

                string selected = run.Body.SelectedText;

                run.Feed("第一段，讲的是山门。\n\n第二段，讲的是客栈。\n\n第三段");

                Assert.False(string.IsNullOrEmpty(selected));
                Assert.Equal(selected, run.Body.SelectedText);
            }
            finally
            {
                run.Close();
            }
        });
    }

    [Fact]
    public void RepeatedLayoutOfTheSameUnsettledTextMeasuresItOnlyOnce()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Streamed run = Streamed.Open();

            try
            {
                run.Feed(string.Concat(Enumerable.Repeat("一行没有空行的长文字，\n", 30)));

                Assert.Equal(string.Empty, run.Bubble.Markdown);

                int measured = Counted(run.Body, "Measures");
                double width = run.Body.ActualWidth;

                for (int pass = 0; pass < 5; pass++)
                {
                    run.Body.InvalidateMeasure();
                    run.Settle();
                }

                Assert.Equal(measured, Counted(run.Body, "Measures"));
                Assert.Equal(width, run.Body.ActualWidth, 3);
            }
            finally
            {
                run.Close();
            }
        });
    }

    private sealed class Streamed
    {
        private readonly global::TY.Tests.Framework.Common.FixedClock _clock = new();

        private System.Windows.Controls.Grid _host = null!;

        private Window _window = null!;

        private string _fed = string.Empty;

        public ChatBubble Bubble { get; private set; } = null!;

        public ChatMessageBody Body { get; private set; } = null!;

        public static Streamed Open()
        {
            Streamed run = new();

            run.Bubble = new ChatBubble(ChatBubbleKind.Assistant, run._clock, busy: true);
            run._host = new System.Windows.Controls.Grid();
            run._host.RowDefinitions.Add(new System.Windows.Controls.RowDefinition());
            run._host.RowDefinitions.Add(new System.Windows.Controls.RowDefinition());

            System.Windows.Controls.ListBox streamed = ChatMessageLayoutTests.CreateList([run.Bubble]);

            run._host.Children.Add(streamed);
            run._window = ChatMessageLayoutTests.Offscreen(run._host);
            run._window.Height = 1600;
            run._window.Show();
            run.Settle();
            run.Body = ChatMessageLayoutTests.All<ChatMessageBody>(streamed).Single();

            return run;
        }

        public void Feed(string text)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(ChatBubble.MergeWindowMilliseconds + 1));
            Bubble.Append(text[_fed.Length..]);
            _fed = text;
            Settle();
        }

        public (string Description, string Markdown, string Tail) Fresh(string text)
        {
            ChatBubble bubble = new(ChatBubbleKind.Assistant, _clock, busy: true);

            _clock.Advance(TimeSpan.FromMilliseconds(ChatBubble.MergeWindowMilliseconds + 1));
            bubble.Append(text);

            if (!Bubble.IsBusy)
            {
                bubble.Finish();
            }

            System.Windows.Controls.ListBox list = ChatMessageLayoutTests.CreateList([bubble]);

            System.Windows.Controls.Grid.SetRow(list, 1);

            if (_host.Children.Count > 1)
            {
                _host.Children.RemoveAt(1);
            }

            _host.Children.Add(list);
            Settle();

            ChatMessageBody body = ChatMessageLayoutTests.All<ChatMessageBody>(list).Single();

            return (ChatSeamsTests.Describe(body.Document), bubble.Markdown, bubble.Tail);
        }

        public string Describe()
        {
            return ChatSeamsTests.Describe(Body.Document);
        }

        public void Settle()
        {
            _window.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            _window.UpdateLayout();
        }

        public void Close()
        {
            _window.Close();
        }
    }

    private static int Counted(ChatMessageBody body, string property)
    {
        return body.GetType().GetProperty(property)?.GetValue(body) is int value ? value : -1;
    }

    internal static List<int> Cuts(string text)
    {
        List<int> cuts = [];

        for (int index = 1; index < text.Length; index++)
        {
            if (text[index] != '\n')
            {
                continue;
            }

            int previous = index - 1;

            if (previous > 0 && text[previous] == '\r')
            {
                previous--;
            }

            if (text[previous] == '\n' && index + 1 < text.Length)
            {
                cuts.Add(index + 1);
            }
        }

        return cuts;
    }

    internal static FlowDocument Joined(MdXaml.Markdown engine, IReadOnlyList<string> parts)
    {
        FlowDocument joined = new();

        foreach (string part in parts)
        {
            if (string.IsNullOrWhiteSpace(part))
            {
                continue;
            }

            FlowDocument rendered = engine.Transform(part);

            joined.Style ??= rendered.Style;

            while (rendered.Blocks.FirstBlock is { } block)
            {
                rendered.Blocks.Remove(block);
                joined.Blocks.Add(block);
            }
        }

        return joined;
    }

    internal static string Describe(FlowDocument document)
    {
        StringBuilder text = new();

        foreach (Block block in document.Blocks)
        {
            Describe(block, text, 0);
        }

        return text.ToString();
    }

    private static void Describe(Block block, StringBuilder text, int depth)
    {
        text.Append(' ', depth * 2)
            .Append(block.GetType().Name)
            .Append(" m=").Append(block.Margin)
            .Append(" p=").Append(block.Padding)
            .Append(" s=").Append(block.FontSize)
            .Append(" w=").Append(block.FontWeight);

        switch (block)
        {
            case Paragraph paragraph:
                text.Append(" 「").Append(new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text).Append('」').Append('\n');

                break;

            case List list:
                text.Append(" marker=").Append(list.MarkerStyle).Append(" start=").Append(list.StartIndex).Append('\n');

                foreach (ListItem item in list.ListItems)
                {
                    text.Append(' ', (depth + 1) * 2).Append("ListItem m=").Append(item.Margin).Append('\n');

                    foreach (Block nested in item.Blocks)
                    {
                        Describe(nested, text, depth + 2);
                    }
                }

                break;

            case Section section:
                text.Append('\n');

                foreach (Block nested in section.Blocks)
                {
                    Describe(nested, text, depth + 1);
                }

                break;

            case Table table:
                text.Append(" columns=").Append(table.Columns.Count).Append('\n');

                foreach (TableRowGroup group in table.RowGroups)
                {
                    foreach (TableRow row in group.Rows)
                    {
                        text.Append(' ', (depth + 1) * 2).Append("Row");

                        foreach (TableCell cell in row.Cells)
                        {
                            text.Append(" 「").Append(new TextRange(cell.ContentStart, cell.ContentEnd).Text).Append('」');
                        }

                        text.Append('\n');
                    }
                }

                break;

            case BlockUIContainer container:
                text.Append(' ').Append(container.Child?.GetType().Name).Append(' ').Append(Code(container.Child)).Append('\n');

                break;

            default:
                text.Append('\n');

                break;
        }
    }

    private static string Code(UIElement? element)
    {
        return element is ICSharpCode.AvalonEdit.TextEditor editor ? "「" + editor.Text + "」" : string.Empty;
    }

    private static string Long()
    {
        StringBuilder text = new();

        for (int section = 1; section <= 6; section++)
        {
            text.Append("## 第").Append(section).Append("节\n\n");
            text.Append("这一节先交代背景，山门前的雪停了，石阶上只剩几行脚印。\n\n");
            text.Append("- 人物：林昭\n- 地点：御剑宗\n- 事件：旧年的约定\n\n");
            text.Append("然后写对话，两个人在客栈里坐了很久，谁也没有先开口。\n\n");

            if (section % 2 == 0)
            {
                text.Append("```text\n伏笔：第").Append(section).Append("节埋下\n\n回收：待定\n```\n\n");
            }

            if (section % 3 == 0)
            {
                text.Append("> 旁白：风从松林里穿过去。\n\n");
            }
        }

        return text.ToString();
    }
}
