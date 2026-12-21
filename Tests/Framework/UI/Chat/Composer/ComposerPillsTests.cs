using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ComposerPillsTests
{
    [Fact]
    public void AnEmptyDocumentFlattensToEmpty()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            FlowDocument document = new(new Paragraph());

            Assert.Equal(string.Empty, ComposerPills.Flatten(document));
            Assert.Empty(ComposerPills.References(document));
        });
    }

    [Fact]
    public void FlattenTurnsPillsIntoAtTitleAndKeepsTheRunsAround()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            GenerationReference reference = new(WorkKeys.Character, "Character-0001", "林东");

            Paragraph paragraph = new();
            paragraph.Inlines.Add(new Run("改 "));
            paragraph.Inlines.Add(ComposerPills.Pill(reference));
            paragraph.Inlines.Add(new Run(" 的性格"));

            FlowDocument document = new(paragraph);

            Assert.Equal("改 @林东 的性格", ComposerPills.Flatten(document));

            GenerationReference carried = Assert.Single(ComposerPills.References(document));

            Assert.Equal("Character-0001", carried.EntryId);
            Assert.Equal("林东", carried.Title);
        });
    }

    [Fact]
    public void RebuildingADraftTurnsItsMatchingMentionsIntoPills()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Harness harness = Harness.Open();

            try
            {
                harness.Host.References.Add(new GenerationReference(WorkKeys.Character, "Character-0001", "林东"));
                harness.Host.Draft = "@林东 改性格";
                harness.Bar.UpdateLayout();

                GenerationReference pilled = Assert.Single(ComposerPills.References(harness.Input.Document));

                Assert.Equal("Character-0001", pilled.EntryId);
            }
            finally
            {
                harness.Close();
            }
        });
    }

    [Fact]
    public void RemovingTheReferenceOnTheHostTakesThePillOut()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Harness harness = Harness.Open();

            try
            {
                GenerationReference reference = new(WorkKeys.Character, "Character-0001", "林东");

                harness.Host.References.Add(reference);
                harness.Host.Draft = "@林东 改性格";
                harness.Bar.UpdateLayout();

                Assert.Single(ComposerPills.References(harness.Input.Document));

                harness.Host.References.Remove(reference);
                harness.Bar.UpdateLayout();

                Assert.Empty(ComposerPills.References(harness.Input.Document));
            }
            finally
            {
                harness.Close();
            }
        });
    }

    [Theory]
    [InlineData("@", "")]
    [InlineData("改 @林", "林")]
    [InlineData("@林东", "林东")]
    public void MentionKeywordReadsWhatWasTypedAfterTheLastAt(string before, string expected)
    {
        Assert.Equal(expected, ComposerPills.MentionKeyword(before));
    }

    [Theory]
    [InlineData("普通文字")]
    [InlineData("改 @林 后面")]
    public void MentionKeywordIsNullWhenThereIsNoLiveMention(string before)
    {
        Assert.Null(ComposerPills.MentionKeyword(before));
    }

    private static class WorkKeys
    {
        public const string Character = "Character";
    }

    private sealed class Harness
    {
        private Window _window = null!;

        public ComposerBar Bar { get; private set; } = null!;

        public RichTextBox Input { get; private set; } = null!;

        public RecordingComposerHost Host { get; } = new();

        public static Harness Open()
        {
            Harness harness = new();

            harness.Bar = new ComposerBar { DataContext = harness.Host };

            harness._window = new Window
            {
                Width = 520,
                Height = 240,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = harness.Bar
            };

            harness._window.Show();
            harness._window.UpdateLayout();

            harness.Input = Assert.IsType<RichTextBox>(harness.Bar.FindName("InputBox"));

            return harness;
        }

        public void Close()
        {
            _window.Close();
        }
    }
}
