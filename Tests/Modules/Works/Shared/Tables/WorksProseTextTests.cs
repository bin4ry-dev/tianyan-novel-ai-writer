using System;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksProseTextTests
{
    private const string Manuscript = WorkDomains.ManuscriptKey;

    private const string Polish = WorkDomains.PolishKey;

    [Fact]
    public void TheProseEnvelopeIsShownAsItsTextAndNothingElse()
    {
        string body = "{\"text\":\"那只手按在玻璃上。\\n\\n它敲门永远只敲三下。\",\"changes\":{\"PlotPoints\":[]}}";

        string shown = WorkProseText.Display(body, Manuscript);

        Assert.Equal("那只手按在玻璃上。\n\n它敲门永远只敲三下。", shown);
        Assert.DoesNotContain("\\n", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("changes", shown, StringComparison.Ordinal);
    }

    [Fact]
    public void AFencedEnvelopeIsUnwrappedJustTheSameSoTheMarkdownNeverReachesTheBubble()
    {
        string fenced = "```json\n{\"text\":\"第一句。\\n第二句。\",\"changes\":{}}\n```";

        Assert.Equal("第一句。\n第二句。", WorkProseText.Display(fenced, Manuscript));
    }

    [Fact]
    public void AnEnvelopeCutOffByTheOutputLimitStillShowsTheProseItGotThrough()
    {
        string cut = "```json\n{\"text\":\"第一段写完了。\\n\\n第二段写到一半";

        Assert.Equal("第一段写完了。\n\n第二段写到一半", WorkProseText.Display(cut, Manuscript));

        string escapeCut = "{\"text\":\"停在转义中间\\";

        Assert.Equal("停在转义中间", WorkProseText.Display(escapeCut, Manuscript));

        string unicodeCut = "{\"text\":\"停在码点中间\\u4e";

        Assert.Equal("停在码点中间", WorkProseText.Display(unicodeCut, Manuscript));

        string afterText = "{\"text\":\"正文已经收尾。\",\"changes\":{\"PlotPoints\":[{\"Plot\":\"Plot-0001\"";

        Assert.Equal("正文已经收尾。", WorkProseText.Display(afterText, Manuscript));
    }

    [Fact]
    public void TheBlankLinesAModelPutsBetweenPartitionsNeverSurviveIntoTheBubble()
    {
        string spaced = "{\"text\":\"\", \"changes\":{\n\n\n  \"PlotPoints\":[],\n\n\n  \"Props\":[]\n}}";

        Assert.Equal(string.Empty, WorkProseText.Display(spaced, Manuscript));
    }

    [Fact]
    public void APolishReplyInAFenceOrWithAChangesTailComesOutAsBareProse()
    {
        Assert.Equal("润好的一段。", WorkProseText.Display("```\n润好的一段。\n```", Polish));
        Assert.Equal("润好的一段。", WorkProseText.Display("润好的一段。\nchanges：{}", Polish));
        Assert.Equal("润好的一段。", WorkProseText.Display("{\"text\":\"润好的一段。\"}", Polish));
    }

    [Fact]
    public void ADoublyEscapedNewlineIsUnfoldedTheSameWayTheStoredProseIs()
    {
        string doubled = "{\"text\":\"上一段。\\\\n下一段。\",\"changes\":{}}";

        Assert.Equal("上一段。\n下一段。", WorkProseText.Display(doubled, Manuscript));
    }

    [Fact]
    public void AsciiIndentationIsDroppedSoTheMarkdownViewNeverDrawsACodeBlockButFullWidthIndentationStays()
    {
        string indented = "{\"text\":\"    这一行被缩进了四格。\\n\\t这一行是制表符。\\n\u3000\u3000这一行是全角缩进。\",\"changes\":{}}";

        Assert.Equal(
            "这一行被缩进了四格。\n这一行是制表符。\n\u3000\u3000这一行是全角缩进。",
            WorkProseText.Display(indented, Manuscript));

        string opening = "{\"text\":\"\u3000\u3000第一段。\\n\u3000\u3000第二段。\",\"changes\":{}}";

        Assert.Equal(
            "\u3000\u3000第一段。\n\u3000\u3000第二段。",
            WorkProseText.Display(opening, Manuscript));
    }

    [Fact]
    public void OnlyTheTwoProseDomainsAreTouchedAndEveryOtherReplyIsLeftExactlyAsItWas()
    {
        string envelope = "{\"text\":\"正文\",\"changes\":{}}";
        string fenced = "```csharp\nvar x = 1;\n```";

        foreach (string? domain in new[] { null, string.Empty, WorkDomains.CharacterKey, WorkDomains.ConversationKey })
        {
            Assert.Equal(envelope, WorkProseText.Display(envelope, domain));
            Assert.Equal(fenced, WorkProseText.Display(fenced, domain));
        }
    }

    [Fact]
    public void AnOrdinaryProseReplyIsLeftAsItWas()
    {
        foreach (string plain in new[]
        {
            "这一章我先写开头。",
            "好的，我把 text 这个词写进了句子里。",
            string.Empty,
            "   "
        })
        {
            Assert.Equal(plain, WorkProseText.Display(plain, Manuscript));
        }
    }
}
