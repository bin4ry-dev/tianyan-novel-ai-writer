using System;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Icons;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationToolRowsTests
{
    public static TheoryData<string> Known =>
    [
        GenerationTools.List,
        GenerationTools.Read,
        GenerationTools.Search,
        GenerationTools.Brief,
        GenerationTools.Submit,
        GenerationTools.Compose,
        WorkLocateTool.ToolName,
        WorkFetchTool.ToolName,
        WorkRemoveTool.ToolName,
        WebTools.Search,
        WebTools.Fetch
    ];

    [Theory]
    [MemberData(nameof(Known))]
    public void EveryFixedToolHasAReadableNameAndAnIconOfItsOwnKind(string toolName)
    {
        Assert.NotEqual(toolName, ConversationBubbles.ToolName(toolName));
        Assert.NotNull(typeof(IconKeys).GetField(Field(ConversationBubbles.ToolIcon(toolName))));
    }

    [Fact]
    public void EveryDomainToolIsNamedAfterItsDomainAndDrawnAsWriting()
    {
        foreach (string domainKey in WorkAgentDomains.Keys)
        {
            Assert.Equal(WorkDomains.Find(domainKey)!.Name, ConversationBubbles.ToolName(domainKey));
            Assert.Equal(IconKeys.Pen, ConversationBubbles.ToolIcon(domainKey));
        }
    }

    [Fact]
    public void AnUnknownToolFallsBackToItsOwnName()
    {
        Assert.Equal("SomeSkill", ConversationBubbles.ToolName("SomeSkill"));
        Assert.Equal(IconKeys.Cards, ConversationBubbles.ToolIcon("SomeSkill"));
    }

    [Fact]
    public void TheAskDropsTheToolNameThePreviewRepeats()
    {
        string asked = ConversationBubbles.ToolAsk(
            WorkLocateTool.ToolName,
            string.Empty,
            WorksText.PreviewLocateBook("恐怖复苏"));

        Assert.Equal("恐怖复苏", asked);
    }

    [Fact]
    public void AnAskThatDoesNotRepeatTheToolNameIsKeptWhole()
    {
        Assert.Equal(
            "核对书名",
            ConversationBubbles.ToolAsk(WorkLocateTool.ToolName, string.Empty, "核对书名\n第二行"));
    }

    [Fact]
    public void ARawListOfArgumentNamesIsNeverShownAsTheAsk()
    {
        string asked = ConversationBubbles.ToolAsk(
            WorkDomains.CharacterKey,
            "{\"query\": \"反派\", \"scopeId\": \"Volume-0001\"}",
            "query, scopeId");

        Assert.Equal(string.Empty, asked);
    }

    [Fact]
    public void AReaderIsDescribedByTheDomainItReadsNotByItsArgumentNames()
    {
        string listed = ConversationBubbles.ToolAsk(
            GenerationTools.List,
            "{\"domainKey\": \"" + WorkDomains.CharacterKey + "\"}",
            "domainKey");

        Assert.Equal(WorksText.DomainCharacter, listed);

        string searched = ConversationBubbles.ToolAsk(
            GenerationTools.Search,
            "{\"domainKey\": \"" + WorkDomains.CharacterKey + "\", \"query\": \"反派\"}",
            "domainKey, query");

        Assert.Equal(WorksText.SummaryToolQuery(WorksText.DomainCharacter, "反派"), searched);
    }

    [Fact]
    public void AReaderWithoutArgumentsHasNoAsk()
    {
        Assert.Equal(string.Empty, ConversationBubbles.ToolAsk(GenerationTools.Brief, string.Empty, "limit"));
        Assert.Equal(string.Empty, ConversationBubbles.ToolAsk(GenerationTools.List, "not json", "domainKey"));
    }

    private static string Field(string iconKey)
    {
        foreach (System.Reflection.FieldInfo field in typeof(IconKeys).GetFields())
        {
            if (field.IsLiteral && string.Equals(field.GetRawConstantValue() as string, iconKey, StringComparison.Ordinal))
            {
                return field.Name;
            }
        }

        return iconKey;
    }
}
