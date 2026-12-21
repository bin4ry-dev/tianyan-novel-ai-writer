using System.Collections.Generic;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationTranscriptTests
{
    private static GenerationReference Reference(string title)
    {
        return new GenerationReference(WorkDomains.CharacterKey, "Character-0001", title);
    }

    [Fact]
    public void SpokenNoLongerRepeatsReferencesBecauseTheyAreInlineNow()
    {
        string spoken = ConversationOutbound.Spoken("@林东 改性格", [Reference("林东")], []);

        Assert.Equal("@林东 改性格", spoken);
    }

    [Fact]
    public void SpokenStillListsAttachmentsSinceTheyAreNotInline()
    {
        string spoken = ConversationOutbound.Spoken(
            "看看这个",
            [],
            [new GenerationAttachment("设定.txt", "正文")]);

        Assert.Contains("设定.txt", spoken);
        Assert.StartsWith("看看这个", spoken);
    }

    [Fact]
    public void MentionsAreJustTheReferenceTitlesInOrder()
    {
        IReadOnlyList<string> titles = ConversationOutbound.Mentions(
            [Reference("林东"), new GenerationReference(WorkDomains.PlaceKey, "Place-0001", "青石镇")]);

        Assert.Equal(["林东", "青石镇"], titles);
    }
}
