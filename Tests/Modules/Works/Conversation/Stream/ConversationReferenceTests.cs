using System.Linq;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Framework.UI.Trees;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI.Dialogs;
using global::TY.Tests.Framework.UI.Shell;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public sealed class ConversationReferenceTests
{
    private static WorkEntryNode Leaf(string id, string title)
    {
        return new WorkEntryNode(
            "Work-0001",
            WorkDomains.CharacterKey,
            new WorkIndexEntry { Id = id, Title = title, Order = 0 });
    }

    private static WorkEntryNode Chapter(string id, int number, string title)
    {
        return new WorkEntryNode(
            "Work-0001",
            WorkDomains.ChapterKey,
            new WorkIndexEntry { Id = id, Title = title, Order = 0, Number = number });
    }

    [Fact]
    public void AChapterIsFoundByItsNumberOrItsNameAndPickedWithBoth()
    {
        using WorksFixture fixture = new();

        ConversationViewModel viewModel = Create(fixture);

        WorkEntryNode first = Chapter("Chapter-0001", 1, "贴吧残页与消防通道");
        WorkEntryNode tenth = Chapter("Chapter-0010", 10, "门里那半截名字");

        viewModel.FilterReferences("第1章");

        Assert.True(viewModel.ReferenceFilter!(first));
        Assert.False(viewModel.ReferenceFilter!(tenth));

        viewModel.FilterReferences("消防");

        Assert.True(viewModel.ReferenceFilter!(first));
        Assert.False(viewModel.ReferenceFilter!(tenth));

        viewModel.ActivateReferenceCommand.Execute(first);

        Assert.Equal("第1章 贴吧残页与消防通道", Assert.Single(viewModel.References).Title);
    }

    [Fact]
    public void ADraftThatStillCarriesTheBareChapterNameIsTakenOffByTheSameChapter()
    {
        using WorksFixture fixture = new();

        ConversationViewModel viewModel = Create(fixture);

        viewModel.References.Add(new GenerationReference(WorkDomains.ChapterKey, "Chapter-0001", "贴吧残页与消防通道"));

        viewModel.ActivateReferenceCommand.Execute(Chapter("Chapter-0001", 1, "贴吧残页与消防通道"));

        Assert.Empty(viewModel.References);
    }

    [Fact]
    public void ActivatingALeafAddsItAsAReference()
    {
        using WorksFixture fixture = new();

        ConversationViewModel viewModel = Create(fixture);

        viewModel.ActivateReferenceCommand.Execute(Leaf("Character-0001", "林东"));

        GenerationReference reference = Assert.Single(viewModel.References);

        Assert.Equal(WorkDomains.CharacterKey, reference.DomainKey);
        Assert.Equal("Character-0001", reference.EntryId);
        Assert.Equal("林东", reference.Title);
    }

    [Fact]
    public void ActivatingTheSameLeafAgainRemovesIt()
    {
        using WorksFixture fixture = new();

        ConversationViewModel viewModel = Create(fixture);

        viewModel.ActivateReferenceCommand.Execute(Leaf("Character-0001", "林东"));
        viewModel.ActivateReferenceCommand.Execute(Leaf("Character-0001", "林东"));

        Assert.Empty(viewModel.References);
    }

    [Fact]
    public void ActivatingANonLeafNodeAddsNothing()
    {
        using WorksFixture fixture = new();

        ConversationViewModel viewModel = Create(fixture);

        WorkDomainNode domain = new("Work-0001", WorkDomains.Find(WorkDomains.CharacterKey)!, []);

        viewModel.ActivateReferenceCommand.Execute(domain);

        Assert.Empty(viewModel.References);
    }

    [Fact]
    public void FilteringByKeywordKeepsMatchingEntriesAndDropsTheRest()
    {
        using WorksFixture fixture = new();

        ConversationViewModel viewModel = Create(fixture);

        viewModel.FilterReferences("林");

        Assert.NotNull(viewModel.ReferenceFilter);
        Assert.True(viewModel.ReferenceFilter!(Leaf("Character-0001", "林东")));
        Assert.False(viewModel.ReferenceFilter!(Leaf("Character-0002", "王五")));
        Assert.False(viewModel.ReferenceFilter!(new WorkDomainNode(
            "Work-0001",
            WorkDomains.Find(WorkDomains.CharacterKey)!,
            [])));
    }

    [Fact]
    public void AnEmptyKeywordClearsTheFilter()
    {
        using WorksFixture fixture = new();

        ConversationViewModel viewModel = Create(fixture);

        viewModel.FilterReferences("林");
        viewModel.FilterReferences(string.Empty);

        Assert.Null(viewModel.ReferenceFilter);
    }

    [Fact]
    public void TheReferenceCountIsCappedAndSaysSoWhenFull()
    {
        using WorksFixture fixture = new();

        ConversationViewModel viewModel = Create(fixture);

        for (int number = 1; number <= ConversationComposer.ReferenceLimit + 1; number++)
        {
            viewModel.ActivateReferenceCommand.Execute(Leaf($"Character-{number:0000}", $"角色{number}"));
        }

        Assert.Equal(ConversationComposer.ReferenceLimit, viewModel.References.Count);
        Assert.Equal(ChatText.NoticeReferenceLimit(ConversationComposer.ReferenceLimit), viewModel.Status);
    }

    private static ConversationViewModel Create(WorksFixture fixture)
    {
        return new ConversationViewModel(
            fixture.Scope,
            fixture.Sessions,
            fixture.Library,
            fixture.Builder,
            fixture.Removals,
            fixture.Deletion,
            new RecordingRunner(),
            new RecordingModelChoices(),
            new ConversationCards(fixture.Navigator),
            fixture.Handoff(),
            new RecordingInput(),
            new RecordingConfirm(),
            new RecordingBusyRegistry(),
            new RecordingNotifier(),
            new RecordingClipboard(),
            new RecordingDocumentPicker(),
            fixture.Gates,
            fixture.Prompts,
            new global::TY.Framework.Common.Helpers.Tokens.TokenCounter(),
            fixture.Planning,
            new FixedClock(),
            NullLogger<ConversationViewModel>.Instance);
    }
}
