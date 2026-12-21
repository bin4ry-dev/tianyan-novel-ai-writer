using System;
using System.Globalization;
using System.Linq;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Assistant.Prompts;

public class PromptsSpecsTests
{
    [Fact]
    public void EveryBuiltInManuscriptPromptCarriesExactlyOneTargetWordsLine()
    {
        PromptBuiltIns builtIns = new(new RecordingLogger<PromptBuiltIns>());

        PromptEntry[] manuscripts =
        [
            .. builtIns.Entries.Where(entry =>
                PromptCategories.Of(entry.Scope) == PromptCategories.Manuscript)
        ];

        Assert.Equal(26, manuscripts.Length);

        foreach (PromptEntry entry in manuscripts)
        {
            string body = builtIns.Body(entry.Key);
            string[] lines =
            [
                .. body
                    .Split('\n')
                    .Select(line => line.Trim())
                    .Where(line => line.StartsWith(PromptSpecs.TargetWordsMarker, StringComparison.Ordinal))
            ];

            string line = Assert.Single(lines);
            int parsed = PromptSpecs.TargetWords(body);

            Assert.True(parsed > 0, entry.Key);
            Assert.Equal(
                line[PromptSpecs.TargetWordsMarker.Length..].Trim(),
                parsed.ToString(CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public void ABodyWithoutTheMarkerOrWithoutANumberReadsAsNoTarget()
    {
        Assert.Equal(0, PromptSpecs.TargetWords(string.Empty));
        Assert.Equal(0, PromptSpecs.TargetWords("【写作风格】阴森诡谲"));
        Assert.Equal(0, PromptSpecs.TargetWords("【目标字数】三千"));
        Assert.Equal(0, PromptSpecs.TargetWords("【目标字数】"));
    }

    [Fact]
    public void TheNumberIsReadWhateverSpacingTheAuthorLeftBehind()
    {
        Assert.Equal(3500, PromptSpecs.TargetWords("【目标字数】3500"));
        Assert.Equal(3500, PromptSpecs.TargetWords("【目标字数】 3500"));
        Assert.Equal(3500, PromptSpecs.TargetWords("【目标字数】　3500"));
        Assert.Equal(2000, PromptSpecs.TargetWords("【段落长度】175\n【目标字数】2000\n【对话比例】25"));
    }
}
