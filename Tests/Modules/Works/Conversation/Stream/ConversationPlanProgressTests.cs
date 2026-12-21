using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI.Dialogs;
using global::TY.Tests.Framework.UI.Shell;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationPlanProgressTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task APlanCardCountsStepsAndOffersToStopAtTheCurrentStep()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(Step(1, 3, "角色 0/5"));
        runner.Script.Add(Step(1, 3, "角色 5/5"));
        runner.Script.Add(Step(2, 3, "地点 0/2"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "角色五个、地点两个、再出大纲";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(WorksPlanText.SummaryPlanStep(2, 3, "地点 0/2"), card.Header);
        Assert.Equal(WorksPlanText.MenuStopStep, card.Action);
        Assert.Equal(string.Empty, viewModel.Draft);
    }

    [Fact]
    public async Task StoppingAPlanThatAlreadyLandedSomethingLeavesTheInputBoxEmptyAndOffersToResume()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        await first.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Step(2, 3, "地点 1/2"));
        runner.Blocks = true;

        first.Draft = "角色五个、地点两个、再出大纲";

        Task sending = first.SendCommand.ExecuteAsync(null);

        while (first.Messages.All(bubble => bubble.Kind != ChatBubbleKind.Progress))
        {
            await Task.Delay(1, Token);
        }

        ChatBubble running = first.Messages.Single(bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(WorksPlanText.MenuStopStep, running.Action);

        runner.Blocks = false;

        await first.ActCommand.ExecuteAsync(running);

        await sending;

        Assert.Equal(string.Empty, first.Draft);
        Assert.Equal(ChatText.StatusCancelled, first.Status);
        Assert.Equal(WorksText.MenuResumeHere, running.Action);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(reopened.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(WorksPlanText.SummaryPlanStep(2, 3, "地点 1/2"), card.Header);
        Assert.Equal(WorksText.MenuResumeHere, card.Action);
    }

    [Fact]
    public async Task APlanThatRanToTheEndKeepsItsStepHeaderAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(Step(3, 3, "大纲"));
        runner.Script.Add(new GenerationUpdate.Text("三步都做完了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "角色五个、地点两个、再出大纲";

        await first.SendCommand.ExecuteAsync(null);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(reopened.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(WorksPlanText.SummaryPlanStep(3, 3, "大纲"), card.Header);
        Assert.Equal(string.Empty, card.Action);
    }

    private static GenerationUpdate.Progress Step(int completed, int total, string label)
    {
        return new GenerationUpdate.Progress(completed, total, label) { Unit = GenerationProgressUnit.Step };
    }

    private static async Task<WorkItem> StartedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        return work;
    }

    private static ConversationViewModel Reopen(WorksFixture fixture, WorkItem work)
    {
        fixture.Sessions.Forget();
        fixture.Scope.Activate(work.Id, work.Title);

        return Create(fixture, out _);
    }

    private static ConversationViewModel Create(WorksFixture fixture, out RecordingRunner runner)
    {
        runner = new RecordingRunner();

        return new ConversationViewModel(
            fixture.Scope,
            fixture.Sessions,
            fixture.Library,
            fixture.Builder,
            fixture.Removals,
            fixture.Deletion,
            runner,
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
            fixture.Clock,
            NullLogger<ConversationViewModel>.Instance);
    }
}
