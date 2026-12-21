using System.Linq;
using global::TY.Framework.Common.Helpers.Text;
using Xunit;

namespace TY.Tests.Framework.Common.Helpers.Text;

public class ReasoningMarkupTests
{
    [Fact]
    public void PlainTextPassesThroughUntouched()
    {
        ReasoningMarkup.Parts parts = ReasoningMarkup.Split("林东一剑破云，天地为之变色");

        Assert.Equal("林东一剑破云，天地为之变色", parts.Content);
        Assert.Equal(string.Empty, parts.Reasoning);
    }

    [Fact]
    public void ThinkBlockIsRoutedToReasoningAndKeptOutOfContent()
    {
        ReasoningMarkup.Parts parts = ReasoningMarkup.Split("<think>先定位书源，再抓章节</think>已经抓好了");

        Assert.Equal("已经抓好了", parts.Content);
        Assert.Equal("先定位书源，再抓章节", parts.Reasoning);
    }

    [Fact]
    public void AThinkOnlyAnswerLeavesNoContent()
    {
        ReasoningMarkup.Parts parts = ReasoningMarkup.Split("<think>只是想了想，没说话</think>");

        Assert.Equal(string.Empty, parts.Content);
        Assert.Equal("只是想了想，没说话", parts.Reasoning);
    }

    [Fact]
    public void FullWidthSentinelsAreStripped()
    {
        ReasoningMarkup.Parts parts = ReasoningMarkup.Split("<\uFF5Cbegin_of_sentence\uFF5C>正文<\uFF5Cend_of_sentence\uFF5C>");

        Assert.Equal("正文", parts.Content);
        Assert.Equal(string.Empty, parts.Reasoning);
    }

    [Fact]
    public void AsciiSentinelsAreStripped()
    {
        ReasoningMarkup.Parts parts = ReasoningMarkup.Split("<|im_start|>正文<|im_end|>");

        Assert.Equal("正文", parts.Content);
    }

    [Fact]
    public void ALoneAngleBracketStaysInTheContent()
    {
        ReasoningMarkup.Parts parts = ReasoningMarkup.Split("当 a < b 且 c<d 时");

        Assert.Equal("当 a < b 且 c<d 时", parts.Content);
        Assert.Equal(string.Empty, parts.Reasoning);
    }

    [Fact]
    public void AThinkTagSplitAcrossChunksStillLandsInReasoning()
    {
        ReasoningMarkupReader reader = new();

        string content = string.Empty;
        string reasoning = string.Empty;

        void Take(string delta)
        {
            foreach (ReasoningMarkupReader.ReasoningSegment segment in reader.Read(delta))
            {
                if (segment.IsReasoning)
                {
                    reasoning += segment.Text;
                }
                else
                {
                    content += segment.Text;
                }
            }
        }

        Take("开场<thi");
        Take("nk>推演");
        Take("过程</thi");
        Take("nk>收尾");

        foreach (ReasoningMarkupReader.ReasoningSegment segment in reader.Flush())
        {
            if (segment.IsReasoning)
            {
                reasoning += segment.Text;
            }
            else
            {
                content += segment.Text;
            }
        }

        Assert.Equal("开场收尾", content);
        Assert.Equal("推演过程", reasoning);
    }

    [Fact]
    public void ASentinelSplitAcrossChunksIsStillStripped()
    {
        ReasoningMarkupReader reader = new();

        string content = string.Join(
            string.Empty,
            reader.Read("答<\uFF5Cend_of_sen")
                .Concat(reader.Read("tence\uFF5C>案"))
                .Concat(reader.Flush())
                .Where(segment => !segment.IsReasoning)
                .Select(segment => segment.Text));

        Assert.Equal("答案", content);
    }

    [Fact]
    public void ContainsOnlyFlagsRealMarkup()
    {
        Assert.True(ReasoningMarkup.Contains("<think>x</think>"));
        Assert.True(ReasoningMarkup.Contains("<\uFF5Cend\uFF5C>"));
        Assert.False(ReasoningMarkup.Contains("普通正文，没有标记"));
        Assert.False(ReasoningMarkup.Contains(null));
    }
}
