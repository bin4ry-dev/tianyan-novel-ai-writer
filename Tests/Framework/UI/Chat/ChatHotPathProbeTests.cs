using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public sealed class ChatHotPathProbeTests(ITestOutputHelper output)
{
    private const int Chunks = 4000;

    [Fact(Explicit = true)]
    public async Task ReportWhatAFinishedBubbleKeepsAndWhatEachKeystrokeCosts()
    {
        ProbeReport report = new("聊天控件热路径");

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;

            Bubble(report);
            Thoughts(report);
            await UIThread.RunAsync(() => TypingAsync(report));
        }

        report.Write(output);
    }

    private static void Bubble(ProbeReport report)
    {
        long before = Settled();

        ChatBubble bubble = report.Measure($"D7 助手气泡流式 {Chunks} 块后收尾", () =>
        {
            ChatBubble streaming = new(ChatBubbleKind.Assistant, TimeProvider.System, busy: true);

            for (int index = 0; index < Chunks; index++)
            {
                streaming.Append(Piece(index));
            }

            streaming.Finish();

            return streaming;
        });

        report.Count("D7 收尾后气泡留住的字节", Settled() - before);

        string finished = $"{bubble.Body.Length}|{Hash(bubble.Body)}|{bubble.Markdown.Length}|{bubble.Tail.Length}|{bubble.IsBusy}";

        bubble.Finish();

        string twice = $"{bubble.Body.Length}|{Hash(bubble.Body)}";

        bubble.Append("\n\n续写的一段。");
        bubble.Finish();

        string resumed = $"{bubble.Body.Length}|{Hash(bubble.Body)}|{bubble.Markdown.Length}|{bubble.Tail.Length}";

        ChatBubble notices = new(ChatBubbleKind.Issue, TimeProvider.System);

        notices.AddNotice(new ChatNotice("第一条", "第一条的正文", ChatBubbleTone.Notice));
        notices.AddNotice(new ChatNotice("第二条", "第二条的正文", ChatBubbleTone.Warning));
        notices.Append("追加的一句");
        notices.Finish();
        notices.AddNotice(new ChatNotice("第三条", "第三条的正文", ChatBubbleTone.Danger));

        report.Output("D7 收尾后", finished);
        report.Output("D7 重复收尾", twice);
        report.Output("D7 收尾后续写", resumed);
        report.Output("D7 通知合并", notices.Body.Replace(Environment.NewLine, "⏎", StringComparison.Ordinal));

        GC.KeepAlive(bubble);
    }

    private static void Thoughts(ProbeReport report)
    {
        ChatBubble bubble = new(ChatBubbleKind.Reasoning, TimeProvider.System, busy: true);

        for (int index = 0; index < Chunks; index++)
        {
            bubble.Speak(Piece(index));
        }

        long before = Settled();

        string spoken = report.Measure("D7 旁白收声", bubble.Hush);

        report.Count("D7 收声后旁白缓冲变化的字节", Settled() - before);

        bubble.Speak("收声之后又说了一句");

        report.Output("D7 收声", $"{spoken.Length}|{Hash(spoken)}|{bubble.Speaking}|{bubble.Live}");

        GC.KeepAlive(bubble);
    }

    private static Task TypingAsync(ProbeReport report)
    {
        RecordingComposerHost host = new();
        ComposerBar bar = new() { DataContext = host };
        Window window = new()
        {
            Width = 520,
            Height = 240,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Content = bar
        };

        try
        {
            window.Show();
            window.UpdateLayout();

            GenerationReference[] pills =
            [
                new("Character", "Character-0001", "林昭"),
                new("Place", "Place-0001", "御剑宗"),
                new("Plot", "Plot-0001", "旧年的约定")
            ];

            foreach (GenerationReference pill in pills)
            {
                host.References.Add(pill);
            }

            StringBuilder draft = new();

            for (int line = 0; line < 40; line++)
            {
                draft.Append("第").Append(line).Append("行：@").Append(pills[line % pills.Length].Title).Append(" 在山门前站了很久，风很冷，雪没有停。");

                if (line < 39)
                {
                    draft.Append('\n');
                }
            }

            host.Draft = draft.ToString();

            RichTextBox input = Assert.IsType<RichTextBox>(bar.FindName("InputBox"));
            UIElement placeholder = Assert.IsAssignableFrom<UIElement>(bar.FindName("InputPlaceholder"));

            report.Measure("D11 在 40 行带胶囊的草稿后打 300 个字", () =>
            {
                for (int index = 0; index < 300; index++)
                {
                    input.Document.ContentEnd.InsertTextInRun(index % 10 == 0 ? "。" : "字");
                }

                return host.Draft.Length;
            });

            string typed = $"{host.Draft.Length}|{Hash(host.Draft)}|{placeholder.Visibility}|{host.References.Count}";

            report.Measure("D11 删掉一个胶囊", () => host.References.Remove(pills[1]));

            string removed = $"{host.Draft.Length}|{Hash(host.Draft)}|{placeholder.Visibility}|{host.References.Count}";

            report.Output("D11 打字后", typed);
            report.Output("D11 删胶囊后", removed);
        }
        finally
        {
            window.Close();
        }

        return Task.CompletedTask;
    }

    private static string Piece(int index)
    {
        return (index % 25) switch
        {
            0 => "\n\n",
            12 => "\n- 列表项",
            _ => "山门前的雪停了，"
        };
    }

    private static long Settled()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        return GC.GetTotalMemory(true);
    }

    private static string Hash(string text)
    {
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }
}
