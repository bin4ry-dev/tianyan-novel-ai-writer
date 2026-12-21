using System.Globalization;
using System.Windows;
using global::TY.Framework.UI.Chat;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ChatConvertersTests
{
    [Fact]
    public void ANarrowConversationDropsTheWideRightInsetSoTheBubbleKeepsItsWidth()
    {
        ChatInsetConverter right = new() { Left = false };

        Thickness wide = (Thickness)right.Convert(800.0, typeof(Thickness), null!, CultureInfo.InvariantCulture);
        Thickness narrow = (Thickness)right.Convert(300.0, typeof(Thickness), null!, CultureInfo.InvariantCulture);

        Assert.Equal(40, wide.Right);
        Assert.Equal(8, narrow.Right);
        Assert.True(narrow.Right < wide.Right);
    }

    [Fact]
    public void TheUserBubbleInsetSitsOnTheLeftAndAlsoGivesWayWhenNarrow()
    {
        ChatInsetConverter left = new() { Left = true };

        Thickness wide = (Thickness)left.Convert(800.0, typeof(Thickness), null!, CultureInfo.InvariantCulture);
        Thickness narrow = (Thickness)left.Convert(300.0, typeof(Thickness), null!, CultureInfo.InvariantCulture);

        Assert.Equal(40, wide.Left);
        Assert.Equal(0, wide.Right);
        Assert.Equal(8, narrow.Left);
    }

    [Fact]
    public void AReasoningSummaryWithoutADurationFallsBackToTheNeutralLabel()
    {
        Assert.Equal(ChatText.Reasoning, ChatText.SummaryReasoned(0));
        Assert.NotEqual(ChatText.Reasoning, ChatText.SummaryReasoned(5));
    }

    [Fact]
    public void TheFoldNameSpeaksADifferentSentenceForEachState()
    {
        ChatExpandNameConverter converter = new();

        object expanded = converter.Convert(true, typeof(string), null!, CultureInfo.InvariantCulture);
        object collapsed = converter.Convert(false, typeof(string), null!, CultureInfo.InvariantCulture);

        Assert.Equal(ChatText.AccessExpanded, expanded);
        Assert.Equal(ChatText.AccessCollapsed, collapsed);
        Assert.NotEqual(expanded, collapsed);
    }

    [Fact]
    public void TheProseNormalizerTrimsEndsAndCollapsesBlankRunsSoThinkingHasNoBigGaps()
    {
        string result = ChatProseText.Normalize("\n\n先想一下。\n\n\n\n再想一下。\n\n");

        Assert.Equal("先想一下。\n再想一下。", result);
    }
}
