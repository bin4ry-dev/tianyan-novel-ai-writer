using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.AI;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsReasoningContentsTests
{
    [Fact]
    public void AThoughtWithNoWordsInItIsTheOneShapeTheServiceRefuses()
    {
        Assert.True(ReasoningContents.Hollow(new TextReasoningContent(string.Empty)));
        Assert.True(ReasoningContents.Hollow(new TextReasoningContent("   ")));
        Assert.True(ReasoningContents.Hollow(new TextReasoningContent("\r\n\t")));

        Assert.False(ReasoningContents.Hollow(new TextReasoningContent("想了想")));
        Assert.False(ReasoningContents.Hollow(new TextContent(string.Empty)));
        Assert.False(ReasoningContents.Hollow(new FunctionCallContent("call-1", "LocateBook")));
    }

    [Fact]
    public void AnEmptyThoughtIsDroppedEvenWhenItCarriesASignature()
    {
        ChatMessage message = new(
            ChatRole.Assistant,
            [new TextReasoningContent(string.Empty) { ProtectedData = "AQIDBA==" }]);

        Assert.True(ReasoningContents.Carries(message));
    }

    [Fact]
    public void TheToolCallSurvivesWhileTheEmptyThoughtBesideItIsDropped()
    {
        ChatMessage assistant = new(
            ChatRole.Assistant,
            [
                new TextReasoningContent(string.Empty),
                new FunctionCallContent("c1", "LocateBook", new Dictionary<string, object?>())
            ]);

        List<ChatMessage> sendable = [.. ReasoningContents.Sendable([assistant])];

        AIContent kept = Assert.Single(Assert.Single(sendable).Contents);

        Assert.IsType<FunctionCallContent>(kept);
    }

    [Fact]
    public void AMessageThatHeldNothingButAnEmptyThoughtIsLeftOutEntirely()
    {
        ChatMessage user = new(ChatRole.User, "写下一章");
        ChatMessage hollow = new(ChatRole.Assistant, [new TextReasoningContent(string.Empty)]);

        List<ChatMessage> sendable = [.. ReasoningContents.Sendable([user, hollow])];

        Assert.Equal([ChatRole.User], sendable.Select(message => message.Role));
    }

    [Fact]
    public void FilteringForTheWireLeavesTheStoredHistoryUntouched()
    {
        ChatMessage assistant = new(
            ChatRole.Assistant,
            [
                new TextReasoningContent(string.Empty),
                new FunctionCallContent("c1", "LocateBook", new Dictionary<string, object?>())
            ]);

        List<ChatMessage> history = [assistant];

        ReasoningContents.Sendable(history);

        Assert.Equal(2, assistant.Contents.Count);
    }

    [Fact]
    public void AHistoryWithNothingHollowInItIsHandedBackAsTheSameList()
    {
        List<ChatMessage> history =
        [
            new(ChatRole.User, "写下一章"),
            new(ChatRole.Assistant, [new TextReasoningContent("想了想"), new TextContent("好")])
        ];

        Assert.Same(history, ReasoningContents.Sendable(history));
    }

    [Fact]
    public void PruningReportsWhatItTookOutAndRewritesTheHistoryInPlace()
    {
        List<ChatMessage> history =
        [
            new(ChatRole.User, "写下一章"),
            new(
                ChatRole.Assistant,
                [
                    new TextReasoningContent(string.Empty),
                    new FunctionCallContent("c1", "LocateBook", new Dictionary<string, object?>())
                ]),
            new(ChatRole.Assistant, [new TextReasoningContent("  ")])
        ];

        Assert.Equal(2, ReasoningContents.Prune(history));

        Assert.Equal(2, history.Count);
        Assert.IsType<FunctionCallContent>(Assert.Single(history[1].Contents));
        Assert.Equal(0, ReasoningContents.Prune(history));
    }
}
