using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using global::TY.Framework.UI.Chat;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ChatMessageBodyTests
{
    private static string[] Texts(IReadOnlyList<Run> runs)
    {
        return [.. runs.Select(run => run.Text)];
    }

    [Fact]
    public void PlainBodyWithoutMentionsStaysOneRun()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IReadOnlyList<Run> runs = ChatDocuments.Mentions("写一段过场", []);

            Assert.Equal(["写一段过场"], Texts(runs));
        });
    }

    [Fact]
    public void AMentionBecomesItsOwnRunAndTheSurroundingTextIsKept()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IReadOnlyList<Run> runs = ChatDocuments.Mentions("改 @林东 的性格", ["林东"]);

            Assert.Equal(["改 ", "@林东", " 的性格"], Texts(runs));
        });
    }

    [Fact]
    public void TheLongestTitleWinsSoAShorterOneDoesNotSplitIt()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IReadOnlyList<Run> runs = ChatDocuments.Mentions("@林东", ["林", "林东"]);

            Assert.Equal(["@林东"], Texts(runs));
        });
    }

    [Fact]
    public void AnAtThatMatchesNoTitleStaysPlainText()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IReadOnlyList<Run> runs = ChatDocuments.Mentions("邮箱 a@b 结尾", ["林东"]);

            Assert.Equal("邮箱 a@b 结尾", string.Concat(Texts(runs)));
            Assert.DoesNotContain("@林东", Texts(runs));
        });
    }

    [Fact]
    public void OnlyTheMentionCarriesTheAccentSoPlainTextKeepsTheBodyColour()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IReadOnlyList<Run> runs = ChatDocuments.Mentions("改 @林东 的性格", ["林东"]);

            foreach (Run run in runs)
            {
                object local = run.ReadLocalValue(TextElement.ForegroundProperty);

                Assert.Equal(run.Text == "@林东", local != DependencyProperty.UnsetValue);
            }
        });
    }

    [Fact]
    public void TheBodyEndsUpInTheInlinesSoTheBubbleActuallyShowsIt()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody text = new() { Mentions = ["林东"], Text = "改 @林东 的性格" };
            text.Measure(new Size(400, double.PositiveInfinity));

            Assert.Equal("改 @林东 的性格", new TextRange(text.Document.ContentStart, text.Document.ContentEnd).Text.TrimEnd('\r', '\n'));
        });
    }

    [Fact]
    public void RebindingTheBodyReplacesTheOldRunsInsteadOfAppendingToThem()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody text = new() { Text = "第一句" };
            text.Text = "第二句";
            text.Measure(new Size(400, double.PositiveInfinity));

            Assert.Equal("第二句", new TextRange(text.Document.ContentStart, text.Document.ContentEnd).Text.TrimEnd('\r', '\n'));
        });
    }

    [Fact]
    public void AShortBodyMeasuresToItsContentInsteadOfClaimingTheWholeRow()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody text = new() { Text = "1+2+3", FontSize = 14 };
            text.Measure(new Size(900, double.PositiveInfinity));

            Assert.True(text.DesiredSize.Width > 0, "一个字都没量出来，这条断言就是空的");
            Assert.True(text.DesiredSize.Width < 300, $"五个字符量出 {text.DesiredSize.Width:F0}px，气泡又在按可用宽度铺满整行");
        });
    }

    [Fact]
    public void ALongBodyStillWrapsInsideTheWidthItIsGivenSoItNeverOverflows()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody text = new()
            {
                Text = string.Concat(Enumerable.Repeat("很长的一段正文，", 40)),
                FontSize = 14
            };
            text.Measure(new Size(400, double.PositiveInfinity));

            Assert.True(text.DesiredSize.Width <= 400);
            Assert.True(text.DesiredSize.Height > 20, "没有换行，长正文会横着冲出气泡");
        });
    }
}
