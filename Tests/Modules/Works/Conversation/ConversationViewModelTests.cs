using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Framework.UI.Controls;
using global::TY.Framework.UI.Dialogs;
using global::TY.Framework.UI.Menus;
using global::TY.Framework.UI.Text;
using global::TY.Framework.UI.Trees;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI.Dialogs;
using global::TY.Tests.Framework.UI.Shell;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public sealed class RecordingRunner : IGenerationRunner
{
    public List<GenerationRequest> Requests { get; } = [];

    public List<GenerationRequest> Remembered { get; } = [];

    public List<GenerationUpdate> Script { get; } = [];

    public List<GenerationMessage> History { get; } = [];

    public List<string> Histories { get; } = [];

    public bool Ready { get; set; } = true;

    public string Mode { get; set; } = GenerationModes.Keep;

    public bool Blocks { get; set; }

    public List<GenerationUpdate> Trailing { get; } = [];

    public Func<Task>? During { get; set; }

    public async IAsyncEnumerable<GenerationUpdate> RunAsync(
        GenerationRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        Requests.Add(request);

        if (During is { } during)
        {
            await during();
        }

        foreach (GenerationUpdate update in Script)
        {
            token.ThrowIfCancellationRequested();

            yield return update;
        }

        if (Trailing.Count > 0)
        {
            while (Blocks && !token.IsCancellationRequested)
            {
                await Task.Delay(5, CancellationToken.None);
            }

            foreach (GenerationUpdate trailing in Trailing)
            {
                yield return trailing;
            }

            yield break;
        }

        while (Blocks)
        {
            await Task.Delay(5, token);
        }

        if (Fails)
        {
            throw new InvalidOperationException("模拟服务中途断开");
        }
    }

    public bool Fails { get; set; }

    public Dictionary<string, List<GenerationMessage>> Sessions { get; } = new(StringComparer.Ordinal);

    public ValueTask<GenerationHistory> HistoryAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        Histories.Add(sessionKey);

        List<GenerationMessage> messages = Sessions.TryGetValue(sessionKey, out List<GenerationMessage>? kept)
            ? kept
            : History;

        return ValueTask.FromResult(new GenerationHistory(Ready, [.. messages]) { ModeKey = Mode });
    }

    public ValueTask<GenerationRebuild> RebuildAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        IReadOnlyList<GenerationMessage> messages,
        CancellationToken token)
    {
        Rebuilt.Add((sessionKey, [.. messages]));

        if (RebuildFails)
        {
            return ValueTask.FromResult(GenerationRebuild.Failed);
        }

        if (Sessions.TryGetValue(sessionKey, out List<GenerationMessage>? kept))
        {
            kept.AddRange(messages);
        }
        else
        {
            History.AddRange(messages);
        }

        return ValueTask.FromResult(
            new GenerationRebuild(GenerationRebuildState.Rebuilt, messages.Count));
    }

    public ValueTask<GenerationRebuild> MendAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        IReadOnlyList<GenerationGap> gaps,
        CancellationToken token)
    {
        List<GenerationMessage> messages = [.. gaps.SelectMany(gap => gap.Messages)];

        Mended.Add((sessionKey, messages));
        Gaps.AddRange(gaps);

        if (MendFails)
        {
            return ValueTask.FromResult(GenerationRebuild.Failed);
        }

        List<GenerationMessage> kept = Sessions.TryGetValue(sessionKey, out List<GenerationMessage>? standing)
            ? standing
            : History;

        foreach (GenerationGap gap in gaps)
        {
            int slot = gap.BeforeId.Length == 0
                ? kept.Count
                : kept.FindIndex(message => message.Id == gap.BeforeId);

            kept.InsertRange(slot < 0 ? kept.Count : slot, gap.Messages);
        }

        return ValueTask.FromResult(
            new GenerationRebuild(GenerationRebuildState.Mended, messages.Count));
    }

    public List<GenerationGap> Gaps { get; } = [];

    public List<(string SessionKey, IReadOnlyList<GenerationMessage> Messages)> Rebuilt { get; } = [];

    public List<(string SessionKey, IReadOnlyList<GenerationMessage> Messages)> Mended { get; } = [];

    public bool RebuildFails { get; set; }

    public bool MendFails { get; set; }

    public ValueTask ConcludeAsync(GenerationRequest request, bool produced, CancellationToken token)
    {
        Concluded.Add((request, produced));

        return ValueTask.CompletedTask;
    }

    public List<(GenerationRequest Request, bool Produced)> Concluded { get; } = [];

    public ValueTask RememberAsync(GenerationRequest request, CancellationToken token)
    {
        Remembered.Add(request);

        Mode = request.ModeKey;

        return ValueTask.CompletedTask;
    }

    public ValueTask ClearAsync(string workId, CancellationToken token)
    {
        Cleared.Add(workId);

        return ValueTask.CompletedTask;
    }

    public int Forgotten { get; private set; }

    public void Forget()
    {
        Forgotten++;
    }

    public ValueTask<bool> RemoveAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        string messageId,
        bool includeReply,
        CancellationToken token)
    {
        Removed.Add((workId, sessionKey, scopeId, messageId, includeReply));

        return ValueTask.FromResult(Removes);
    }

    public bool Removes { get; set; } = true;

    public List<string> Cleared { get; } = [];

    public List<(string WorkId, string SessionKey, string? ScopeId, string MessageId, bool IncludeReply)> Removed { get; } = [];
}

public sealed class RecordingModelChoices : IModelChoices
{
    public List<ModelOption> Options { get; } = [new ModelOption("deepseek", "deepseek-v4-pro", "DeepSeek V4 Pro")];

    public List<int> Threads { get; } = [];

    public List<(ModelOption? Primary, ModelOption? Fallback)> Assigned { get; } = [];

    public List<(ModelOption Model, ModelTuneEdit Edit)> Tuned { get; } = [];

    public bool SupportsThinking { get; set; } = true;

    public bool CanTurnOffThinking { get; set; } = true;

    public bool CanEditThinking { get; set; } = true;

    public bool SupportsFast { get; set; }

    public List<string> Efforts { get; } = ["low", "medium", "high"];

    public List<int> Tiers { get; } = [];

    public int Context { get; set; } = 200_000;

    public bool? Thinking { get; set; }

    public string Effort { get; set; } = string.Empty;

    public int? ContextTier { get; set; }

    public bool? Fast { get; set; }

    public int QuickCalls { get; private set; }

    public string MissingProvider { get; set; } = string.Empty;

    public string MissingModel { get; set; } = string.Empty;

    public event Action? Changed;

    public IReadOnlyList<ModelOption> ForChat()
    {
        Threads.Add(Environment.CurrentManagedThreadId);

        return Options;
    }

    public List<ModelRole> AssignedRoles { get; } = [];

    public ModelQuickView Quick(ModelRole role, string providerKey, string modelId)
    {
        QuickCalls++;

        if (providerKey == MissingProvider && modelId == MissingModel)
        {
            return new ModelQuickView
            {
                Candidates = Options,
                Primary = Options.Count > 0 ? Options[0] : null,
                Fallback = Options.Count > 1 ? Options[1] : null
            };
        }

        return new ModelQuickView
        {
            Candidates = Options,
            Primary = Options.Count > 0 ? Options[0] : null,
            Fallback = Options.Count > 1 ? Options[1] : null,
            SupportsThinking = SupportsThinking,
            CanTurnOffThinking = CanTurnOffThinking,
            CanEditThinking = CanEditThinking,
            SupportsFast = SupportsFast,
            Efforts = Efforts,
            Tiers = Tiers,
            Context = Context,
            Thinking = Thinking,
            Effort = Effort,
            ContextTier = ContextTier,
            Fast = Fast
        };
    }

    public Task AssignAsync(ModelRole role, ModelOption? primary, ModelOption? fallback, CancellationToken token)
    {
        AssignedRoles.Add(role);
        Assigned.Add((primary, fallback));

        if (role == ModelRole.Chat && primary is not null)
        {
            Prefer(primary);
        }

        return Task.CompletedTask;
    }

    public void Prefer(ModelOption option)
    {
        int index = Options.FindIndex(candidate =>
            candidate.ProviderKey == option.ProviderKey && candidate.ModelId == option.ModelId);

        if (index < 0)
        {
            return;
        }

        ModelOption moved = Options[index];

        Options.RemoveAt(index);
        Options.Insert(0, moved);
    }

    public Task TuneAsync(ModelOption model, ModelTuneEdit edit, CancellationToken token)
    {
        Tuned.Add((model, edit));

        return Task.CompletedTask;
    }

    public void NotifyChanged()
    {
        Changed?.Invoke();
    }
}

public class ConversationViewModelTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfirmedScaleStartsOneTurnWithTheChosenModeAndKeepsTheDraft(bool planned)
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(TestContext.Current.CancellationToken);
        fixture.Scope.Activate(work.Id, work.Title);
        using ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.Draft = "未发送的草稿";
        runner.Script.Add(new GenerationUpdate.Text("收到"));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));
        fixture.Planner.Answer = new PlannerAnswer("Dushi", 50, planned);
        await viewModel.PlanScaleCommand.ExecuteAsync(null);
        GenerationRequest request = Assert.Single(runner.Requests);
        Assert.Equal(planned ? GenerationModes.Plan : GenerationModes.Step, request.ModeKey);
        Assert.Equal(WorksPlanText.RequestScaleGeneration, Assert.IsType<GenerationTurn.Message>(request.Turn).Body);
        Assert.Equal("未发送的草稿", viewModel.Draft);
        Assert.Equal(request.ModeKey, runner.Mode);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WithNoWorkOpenTheComposerStaysShut()
    {
        using WorksFixture fixture = new();

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.False(viewModel.HasWork);
        Assert.False(viewModel.CanCompose);
        Assert.False(viewModel.SendCommand.CanExecute(null));
        Assert.Empty(viewModel.Catalog.Roots);
        Assert.True(viewModel.Catalog.IsEmpty);
    }

    [Fact]
    public async Task TheEmptyNoticeGivesWayOnceThereIsAWork()
    {
        using WorksFixture fixture = new();

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.True(viewModel.Catalog.IsEmpty);

        await viewModel.Catalog.NewCommand.ExecuteAsync(null);

        Assert.NotNull(viewModel.ReloadCommand.ExecutionTask);

        await viewModel.ReloadCommand.ExecutionTask!;

        Assert.NotEmpty(viewModel.Catalog.Roots);
        Assert.False(viewModel.Catalog.IsEmpty);
    }

    [Fact]
    public async Task TheTreeCarriesEveryWorkAndSplitsItsThirteenDomainsIntoThreeReadOnlyBranches()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkNode root = Assert.IsType<WorkNode>(Assert.Single(viewModel.Catalog.Roots));

        Assert.Equal(work.Id, root.Id);
        Assert.Same(root, viewModel.Catalog.SelectedNode);

        await root.EnsureChildrenAsync(Token);

        WorkSessionNode session = Assert.Single(root.Children.OfType<WorkSessionNode>());

        Assert.Equal("甲", session.Title);

        IReadOnlyList<ITreeNode> branches = [.. root.Children.OfType<WorkBranchNode>()];

        Assert.Equal(3, branches.Count);
        Assert.Equal(WorksText.BranchReadOnly(WorksText.BranchDesign), ((WorkTreeNode)branches[0]).Title);
        Assert.Equal(WorksText.BranchReadOnly(WorksText.BranchWriting), ((WorkTreeNode)branches[1]).Title);
        Assert.Equal(WorksText.BranchReadOnly(WorksText.BranchProse), ((WorkTreeNode)branches[2]).Title);

        Assert.Equal(7, branches[0].Children.Count);
        Assert.Equal(4, branches[1].Children.Count);
        Assert.Equal(2, branches[2].Children.Count);

        Assert.All(branches, branch => Assert.All(branch.Children, node => Assert.IsType<WorkDomainNode>(node)));

        Assert.Contains(
            branches[2].Children.OfType<WorkDomainNode>(),
            domain => domain.Key == WorkDomains.PolishKey);
    }

    [Fact]
    public async Task ADomainConversationIsReadOnlyAndSaysWhy()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一个角色";

        Assert.True(viewModel.SendCommand.CanExecute(null));

        await OpenDomainAsync(viewModel, WorkDomains.CharacterKey);

        Assert.True(viewModel.IsDomainConversation);
        Assert.False(viewModel.CanCompose);
        Assert.False(viewModel.SendCommand.CanExecute(null));
    }

    [Fact]
    public async Task SendingCarriesTheSessionTheModeAndTheModelIntoTheRequest()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationRow row = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("好的"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一个反派法师";

        await viewModel.SendCommand.ExecuteAsync(null);

        GenerationRequest request = Assert.Single(runner.Requests);

        Assert.Equal(work.Id, request.WorkId);
        Assert.Equal(row.Id, request.SessionKey);
        Assert.Equal(GenerationModes.Step, request.ModeKey);
        Assert.Equal(string.Empty, request.TargetKey);
        Assert.Equal("deepseek", request.ProviderKey);
        Assert.Equal("deepseek-v4-pro", request.ModelId);
        Assert.Equal(string.Empty, viewModel.Draft);
    }

    [Fact]
    public async Task AskingFromADomainConversationNamesThatDomainAsThePlanTarget()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("好的"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        await OpenDomainAsync(viewModel, WorkDomains.ManuscriptKey);

        viewModel.Mode = viewModel.Modes.First(choice => choice.Key == GenerationModes.Plan);
        viewModel.Draft = "把这一卷的正文都写出来";

        await viewModel.SendCommand.ExecuteAsync(null);

        GenerationRequest request = Assert.Single(runner.Requests);

        Assert.Equal(WorkDomains.ManuscriptKey, request.TargetKey);
        Assert.Equal(WorkDomains.ManuscriptKey, request.SessionKey);
        Assert.Equal(GenerationModes.Plan, request.ModeKey);
    }

    [Fact]
    public async Task AThousandDeltasDoNotTurnIntoAThousandBindingNotifications()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        for (int index = 0; index < 1000; index++)
        {
            runner.Script.Add(new GenerationUpdate.Text("字"));
        }

        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble assistant = viewModel.Messages.Single(bubble => bubble.Kind == ChatBubbleKind.Assistant);

        Assert.Equal(1000, assistant.Body.Length);
        Assert.True(assistant.Notifications <= 30, $"通知了 {assistant.Notifications} 次");
        Assert.Equal(assistant.Body, assistant.Markdown);
    }

    [Fact]
    public async Task ADomainResultTurnsIntoACardWhoseEntryOpensInTheEditor()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            token: Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            entry.Id,
            Fields(("Identity", "\"御剑宗大师兄\"")),
            token: Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.CharacterKey,
            [new AgentEntryRef(WorkDomains.CharacterKey, entry.Id, "叶重霄")]));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "生成一个角色";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble card = viewModel.Messages.Single(bubble => bubble.Kind == ChatBubbleKind.Domain);

        Assert.True(card.IsExpanded);
        Assert.True(card.Folds);
        Assert.Contains("叶重霄", Assert.Single(card.Entries).Title, StringComparison.Ordinal);

        WorkLocation? located = null;

        using IDisposable ticket = fixture.Navigator.OnLocated(location => located = location);

        string tabId = SheetPages.TabId(work.Id, WorkDomains.CharacterKey, entry.Id);

        Assert.DoesNotContain(fixture.Documents.Tabs, tab => tab.Id == tabId);

        await global::TY.Tests.Framework.UI.UIThread.RunAsync(
            () => card.Entries[0].OpenCommand.ExecuteAsync(null));

        Assert.Contains(fixture.Documents.Tabs, tab => tab.Id == tabId);
        Assert.NotNull(located);
        Assert.Equal(WorkTreeMode.Concept, located!.Mode);
        Assert.Equal(WorkDomains.CharacterKey, located.DomainKey);
        Assert.Equal(entry.Id, located.EntryId);
    }

    [Fact]
    public async Task ADomainResultNudgesTheCatalogToRefreshAfterTheTurn()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            token: Token))!;

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        List<string> touched = [];

        using IDisposable subscription = fixture.Scope.OnTouched(touched.Add);

        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.CharacterKey,
            [new AgentEntryRef(WorkDomains.CharacterKey, entry.Id, "叶重霄")]));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "生成一个角色";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Contains(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Domain);
        Assert.Contains(work.Id, touched);
    }

    [Fact]
    public async Task TheHistoryComesFromTheRunnerAndIsNotStoredTwice()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "第一问"));
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "第一答"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(
            [ChatBubbleKind.User, ChatBubbleKind.Reasoning, ChatBubbleKind.Assistant],
            viewModel.Messages.Select(bubble => bubble.Kind));
        Assert.Equal("第一答", viewModel.Messages[^1].Markdown);
    }

    [Fact]
    public async Task ReopeningMergesOneTurnBackIntoOnePanelAndOneAnswerNotManyBubbles()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "查一下神秘复苏"));
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, string.Empty) { Reasoning = "先查一下" });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "默认书源没搜到，我联网搜一下") { Reasoning = "没命中" });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "找到了这本书") { Reasoning = "命中了" });

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(
            [ChatBubbleKind.User, ChatBubbleKind.Reasoning, ChatBubbleKind.Assistant],
            viewModel.Messages.Select(bubble => bubble.Kind));

        ChatBubble panel = viewModel.Messages[1];

        Assert.All(panel.Steps, step => Assert.True(step.IsNote));
        Assert.Equal(4, panel.Steps.Count);

        ChatStep narration = Assert.Single(panel.Steps, step => step.Body == "默认书源没搜到，我联网搜一下");

        Assert.True(narration.Plain, "旁白是模型在说话，不该挂「思考了 N 秒」");
        Assert.Contains(panel.Steps, step => !step.Plain && step.Body == "先查一下");

        Assert.Equal("找到了这本书", viewModel.Messages[2].Markdown);
    }

    [Fact]
    public async Task ReopeningRestoresHowLongTheThinkingTookFromTheStoredDuration()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "问一句"));
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, string.Empty)
        {
            Reasoning = "先想",
            ThoughtSeconds = 5
        });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "答复")
        {
            Reasoning = "再想",
            ThoughtSeconds = 0
        });

        await viewModel.LoadCommand.ExecuteAsync(null);

        ChatBubble panel = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.Equal(ChatText.SummaryReasoned(5), panel.Header);
        Assert.NotEqual(ChatText.Reasoning, panel.Header);
    }

    [Fact]
    public async Task ReopeningRebuildsTheToolStepsInsideTheThinkingPanel()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "查一下神秘复苏"));
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, string.Empty)
        {
            Reasoning = "先定位",
            ThoughtSeconds = 2,
            Steps = [new GenerationStep(GenerationStepKind.Tool, "LocateBook", "神明复苏之时  ch-1")]
        });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "找到了这本书"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        ChatBubble panel = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        ChatStep tool = Assert.Single(panel.Steps, step => step.Kind == ChatStepKind.Tool);

        Assert.Equal(
            ChatText.SummaryTool(ConversationBubbles.ToolName(WorkLocateTool.ToolName)),
            tool.Header);
        Assert.Equal("神明复苏之时  ch-1", tool.Body);

        Assert.Contains(ChatText.SummaryActed(1), panel.Header, StringComparison.Ordinal);
        Assert.Contains(ChatText.SummaryReasoned(2), panel.Header, StringComparison.Ordinal);

        Assert.Equal("找到了这本书", viewModel.Messages.Single(bubble => bubble.Kind == ChatBubbleKind.Assistant).Markdown);
    }

    [Fact]
    public async Task ReopeningRebuildsTheDomainResultCardsSoTheyDoNotVanish()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "写两个角色"));
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, string.Empty)
        {
            Steps =
            [
                new GenerationStep(GenerationStepKind.Tool, WorkDomains.CharacterKey, "两个角色")
                {
                    Entries =
                    [
                        new AgentEntryRef(WorkDomains.CharacterKey, "Character-0001", "林东"),
                        new AgentEntryRef(WorkDomains.CharacterKey, "Character-0002", "苏眉")
                    ]
                }
            ]
        });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "两个角色都建好了"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Domain);

        Assert.Equal(2, card.Entries.Count);
        Assert.Contains(card.Entries, entry => entry.EntryId == "Character-0001");
        Assert.Contains(card.Entries, entry => entry.EntryId == "Character-0002");
    }

    [Fact]
    public async Task ReopeningSplitsThePanelAtACardTheSameWayTheLiveViewDoes()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "拆这本书"));
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, string.Empty)
        {
            Reasoning = "先拆",
            Steps =
            [
                new GenerationStep(GenerationStepKind.Tool, WorkDomains.AnalysisKey, "拆好了")
                {
                    Entries = [new AgentEntryRef(WorkDomains.AnalysisKey, "Analysis-0001", "拆书记录")]
                }
            ]
        });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "我再核对一下目录。")
        {
            Reasoning = "再查一处",
            Steps = [new GenerationStep(GenerationStepKind.Tool, GenerationTools.List, "核对过了")]
        });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "都拆好了"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(
            [
                ChatBubbleKind.User,
                ChatBubbleKind.Reasoning,
                ChatBubbleKind.Domain,
                ChatBubbleKind.Reasoning,
                ChatBubbleKind.Assistant
            ],
            viewModel.Messages.Select(bubble => bubble.Kind));

        Assert.Equal(
            [(ChatStepKind.Note, false), (ChatStepKind.Note, true), (ChatStepKind.Tool, false)],
            viewModel.Messages[3].Steps.Select(step => (step.Kind, step.Plain)));
        Assert.Equal("都拆好了", viewModel.Messages[^1].Markdown);
        Assert.False(viewModel.Messages[^1].ShowsName);
    }

    [Fact]
    public async Task ReopeningFoldsToolCallsIntoTheThinkingPanelNotStandaloneCards()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "拆这本书"));
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, string.Empty)
        {
            Steps =
            [
                new GenerationStep(GenerationStepKind.Tool, "FetchSource", "已抓取 12 章并落盘")
            ]
        });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "拆完了"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        ChatBubble panel = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.Contains(
            panel.Steps,
            step => step.Kind == ChatStepKind.Tool && step.Body.Contains("已抓取", StringComparison.Ordinal));

        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Approval);
    }

    [Fact]
    public async Task ReopeningExplainsAToolOnlyRunThatNeverProducedAnything()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "拆一下这本书"));
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, string.Empty)
        {
            Steps = [new GenerationStep(GenerationStepKind.Tool, "FetchSource", "query")]
        });

        await viewModel.LoadCommand.ExecuteAsync(null);

        ChatBubble notice = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Issue);

        Assert.Equal(WorkFeedback.Title, notice.Header);
        Assert.Equal(WorkFeedback.Body(new(GenerationCause.NoReply)), notice.Body);
        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Assistant);
    }

    [Fact]
    public async Task ReopeningStillExplainsAnEmptyDomainRunEvenWhenTheModelAlsoReplied()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "重新构建世界观"));
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, string.Empty)
        {
            Steps = [new GenerationStep(GenerationStepKind.Tool, WorkDomains.CharacterKey, "两条世界观")]
        });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "又试了一次，域里还是一条都没有"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        ChatBubble notice = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Issue);

        Assert.Equal(WorkFeedback.Title, notice.Header);
        Assert.Equal(WorkFeedback.Body(new(GenerationCause.NoResult)), notice.Body);
        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Domain);
        Assert.Contains(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Assistant);
    }

    [Fact]
    public async Task DeletingTheReplyOfAToolCallingTurnTargetsTheReplyNotTheToolMessage()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", "DraftAside", "query"));
        runner.Script.Add(new GenerationUpdate.Text("拆完了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "拆这本书") { Id = "u1" });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, string.Empty) { Id = "a-tool" });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "拆完了") { Id = "a-text" });

        viewModel.Draft = "拆这本书";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble reply = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Assistant);

        Assert.Equal("a-text", reply.Id);

        await viewModel.DeleteMessageCommand.ExecuteAsync(reply);

        Assert.Equal("a-text", Assert.Single(runner.Removed).MessageId);
    }

    [Fact]
    public async Task ASentMessageCarriesItsOwnIdentityFromTheMomentItLeavesTheBoxEvenIfTheTurnIsStopped()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("开始想了想"));
        runner.Script.Add(new GenerationUpdate.Completion(true, "cancel"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "主角1个，其他2个就够了，一共3个";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble said = Assert.Single(viewModel.Messages, bubble => bubble.IsUser);

        Assert.NotEmpty(said.Id);
        Assert.True(said.CanDelete);

        GenerationRequest sent = Assert.Single(runner.Requests);

        Assert.Equal(said.Id, Assert.IsType<GenerationTurn.Message>(sent.Turn).Id);

        await viewModel.DeleteMessageCommand.ExecuteAsync(said);

        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.IsUser);
        Assert.Equal(said.Id, Assert.Single(runner.Removed).MessageId);
    }

    [Fact]
    public async Task DeletingAQuestionTheModelNeverHeardStillTakesItOffThePageAndOffTheRecord()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Completion(true, "cancel"));
        runner.Removes = false;

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "没送到模型那边就停了";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble said = Assert.Single(viewModel.Messages, bubble => bubble.IsUser);

        await viewModel.DeleteMessageCommand.ExecuteAsync(said);

        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.IsUser);

        Assert.DoesNotContain(
            fixture.Sessions.Transcript(work.Id, sessionKey).Notes,
            note => note.Kind == ConversationNoteKinds.User);

        await viewModel.OpenCommand.ExecuteAsync(null);

        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.IsUser);
        Assert.Empty(runner.Gaps);
    }

    [Fact]
    public async Task ActivatingAWorkFillsTheDropDownWithoutReopeningThePage()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Single(viewModel.Catalog.Roots);
        Assert.Null(viewModel.Catalog.SelectedNode);
        Assert.Equal(WorksText.StatusNoWork, viewModel.Status);

        fixture.Scope.Activate(work.Id, work.Title);

        Assert.NotNull(viewModel.ReloadCommand.ExecutionTask);

        await viewModel.ReloadCommand.ExecutionTask!;

        Assert.Equal(work.Id, ((WorkNode)Assert.Single(viewModel.Catalog.Roots)).Id);
        Assert.Same(viewModel.Catalog.Roots[0], viewModel.Catalog.SelectedNode);
        Assert.NotNull(viewModel.Current);
        Assert.False(viewModel.Current!.IsDomain);
        Assert.True(viewModel.HasWork);
    }

    [Fact]
    public async Task SwitchingToAnotherWorkOpensThatWorksMainConversation()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);

        ConversationRow kept = await fixture.Sessions.CreateAsync(
            second.Id,
            "乙",
            string.Empty,
            string.Empty,
            Token);

        fixture.Scope.Activate(first.Id, first.Title);

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.Catalog.Roots.Count);
        Assert.Equal(first.Id, ((WorkNode)viewModel.Catalog.SelectedNode!).Id);

        fixture.Scope.Activate(second.Id, second.Title);

        Assert.NotNull(viewModel.ReloadCommand.ExecutionTask);

        await viewModel.ReloadCommand.ExecutionTask!;

        Assert.Equal(second.Id, ((WorkNode)viewModel.Catalog.SelectedNode!).Id);
        Assert.Equal(kept.Id, viewModel.Current?.SessionKey);
    }

    [Fact]
    public async Task ClearingTheActiveWorkEmptiesTheMessagesAndTheSelection()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(first.Id, first.Title);

        await fixture.Sessions.CreateAsync(first.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.NotNull(viewModel.Catalog.SelectedNode);

        fixture.Scope.Clear();

        Assert.Empty(viewModel.Messages);
        Assert.Null(viewModel.Current);
        Assert.Null(viewModel.Catalog.SelectedNode);
        Assert.False(viewModel.CanCompose);
    }

    [Fact]
    public async Task AnApprovalForAFixedToolIsTitledWithItsReadableName()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Approval(
            "call-fetch",
            WorkFetchTool.ToolName,
            WorksText.PreviewFetchSource("恐怖复苏")));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "抓一下原文";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble waiting = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Approval);

        Assert.Equal(ChatText.NoticeApproval(WorksText.ToolFetchName), waiting.Header);
        Assert.DoesNotContain(WorkFetchTool.ToolName, waiting.Header, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATurnThatMixesReadOnlyAndWritingToolsRaisesExactlyOneApprovalBubble()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool(
            "call-read",
            GenerationTools.List,
            WorkArguments.Entry));
        runner.Script.Add(new GenerationUpdate.Approval(
            "call-write",
            WorkDomains.CharacterKey,
            WorkArguments.Query));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "生成一个反派法师";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble waiting = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Approval);

        Assert.Equal("call-write", waiting.CallId);
        Assert.Contains(WorksText.DomainCharacter, waiting.Header, StringComparison.Ordinal);
        Assert.Equal(WorkArguments.Query, waiting.Body);
        Assert.False(waiting.IsAnswered);
        Assert.True(waiting.ApproveCommand.CanExecute(null));

        ChatBubble activity = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        ChatStep step = Assert.Single(activity.Steps, call => call.IsCall);

        Assert.Equal(
            ChatText.SummaryTool(ConversationBubbles.ToolName(GenerationTools.List)),
            step.Header);
    }

    [Fact]
    public async Task ADomainToolStepIsNamedInTheInterfaceLanguageNotByItsRawDomainKey()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", WorkDomains.PlotKey, "query"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "补一条剧情";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble activity = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        ChatStep step = Assert.Single(activity.Steps, candidate => candidate.Kind == ChatStepKind.Tool);

        Assert.Equal(ChatText.SummaryTool(WorksText.DomainPlot), step.Header);
        Assert.DoesNotContain(WorkDomains.PlotKey, step.Header, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AToolOnlyTurnThatNeverRepliesAutoContinuesThenShowsTheStalledNotice()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", "FetchSource", "query"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "拆这本书";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.True(runner.Requests.Count >= 2);
        Assert.Contains(runner.Requests, request => request.Turn is GenerationTurn.Resume);

        Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        ChatBubble notice = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Issue);

        Assert.Equal(WorkFeedback.Title, notice.Header);
        Assert.Equal(WorkFeedback.Body(new(GenerationCause.NoReply)), notice.Body);
        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Assistant);
    }

    [Fact]
    public async Task DeletingAnEntryDoesNotAutoContinueBecauseNothingFollowsIt()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", WorkRemoveTool.ToolName, "domainKey, entryId"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "删掉那个地点";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Single(runner.Requests);
        Assert.DoesNotContain(runner.Requests, request => request.Turn is GenerationTurn.Resume);
    }

    [Fact]
    public async Task 已经回复的工具轮次不凭文案猜测是否需要自动续跑()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", "FetchSource", "query"));
        runner.Script.Add(new GenerationUpdate.Text("原文已抓取落盘。现在开始拆书。"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "拆这本书";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Single(runner.Requests);
        Assert.DoesNotContain(runner.Requests, request => request.Turn is GenerationTurn.Resume);
    }

    [Fact]
    public async Task AToolRoundThatNeverRepliesIsResumedOnceNotOverAndOverAgain()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", "FetchSource", "query"));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "抓好了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "拆这本书";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(2, runner.Requests.Count);
        Assert.Single(runner.Requests, request => request.Turn is GenerationTurn.Resume);
    }

    [Fact]
    public async Task AWaitingConfirmationStopsTheRoundInsteadOfAutoContinuingOverIt()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", "FetchSource", "query"));
        runner.Script.Add(new GenerationUpdate.Approval("call-2", "FetchSource", "query"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "拆这本书";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Single(runner.Requests);
        Assert.DoesNotContain(runner.Requests, request => request.Turn is GenerationTurn.Resume);

        Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Approval);
        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Issue);
    }

    [Fact]
    public async Task 被保护机制叫停后不自动重启工具调用()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", "FetchSource", "query"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop") { Exhausted = true });

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "拆这本书";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Single(runner.Requests);
        Assert.DoesNotContain(runner.Requests, request => request.Turn is GenerationTurn.Resume);

        ChatBubble notice = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Issue);

        Assert.Equal(WorkFeedback.Title, notice.Header);
        Assert.Equal(WorkFeedback.Body(new(GenerationCause.Unknown)), notice.Body);
    }

    [Fact]
    public async Task 已有回复仍保留实际停止提示而不自动续跑()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", "FetchSource", "query"));
        runner.Script.Add(new GenerationUpdate.Text("这本书的来源站不是默认的，确认一下是这本吗？"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop") { Exhausted = true });

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "拆这本书";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Single(runner.Requests);
        ChatBubble notice = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Issue);
        Assert.Equal(WorkFeedback.Body(new(GenerationCause.Unknown)), notice.Body);
        Assert.Contains(viewModel.Messages, bubble => bubble.Body.Contains("确认一下是这本吗", StringComparison.Ordinal));
        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.IsBusy);
    }

    [Fact]
    public async Task AnEmptyDomainResultTellsTheUserInsteadOfWaitingOrLoopingOnContinue()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", WorkDomains.CharacterKey, "query"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "生成一个角色";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble notice = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Issue);

        Assert.Equal(WorkFeedback.Title, notice.Header);
        Assert.Equal(WorkFeedback.Body(new(GenerationCause.NoResult)), notice.Body);
        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Domain);
        Assert.Single(runner.Requests);
    }

    [Fact]
    public async Task ApprovingSendsTheCallIdBackAsTheNextTurn()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Approval("call-write", WorkDomains.CharacterKey, "query"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "生成一个反派法师";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble waiting = viewModel.Messages.First(bubble => bubble.Kind == ChatBubbleKind.Approval);

        await waiting.ApproveCommand.ExecuteAsync(null);

        GenerationTurn.Approval answered = Assert.IsType<GenerationTurn.Approval>(runner.Requests[^1].Turn);

        Assert.Equal("call-write", answered.CallId);
        Assert.True(answered.Approved);
        Assert.True(waiting.IsAnswered);
        Assert.Equal(ChatText.StatusApproved, waiting.Header);
        Assert.False(waiting.ApproveCommand.CanExecute(null));
        Assert.Equal(1, Assert.Single(fixture.Sessions.Rows(work.Id)).Turns);
    }

    [Fact]
    public async Task RefusingSendsTheRefusalAndTheConversationKeepsGoing()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Approval("call-write", WorkDomains.CharacterKey, "query"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "生成一个反派法师";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble waiting = viewModel.Messages.First(bubble => bubble.Kind == ChatBubbleKind.Approval);

        await waiting.RejectCommand.ExecuteAsync(null);

        GenerationTurn.Approval answered = Assert.IsType<GenerationTurn.Approval>(runner.Requests[^1].Turn);

        Assert.False(answered.Approved);
        Assert.Equal(2, runner.Requests.Count);
        Assert.Equal(ChatText.StatusRejected, waiting.Header);
        Assert.False(viewModel.IsRunning);
        Assert.True(viewModel.CanCompose);
    }

    [Fact]
    public async Task ThreeHundredChaptersUpdateOneProgressCardInsteadOfAddingThreeHundred()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        for (int index = 1; index <= 300; index++)
        {
            runner.Script.Add(new GenerationUpdate.Progress(index, 300, "第 " + index + " 章"));
        }

        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "按大纲把这一卷写完";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(2, viewModel.Messages.Count);
        Assert.Equal(WorksText.SummaryProgressStep(300, 300, "第 300 章"), card.Header);
        Assert.Equal(WorksText.MenuStopHere, card.Action);
        Assert.False(card.Folds);
    }

    [Fact]
    public async Task TheMeterTakesTheBudgetThatCameWithTheUsageAndTheRealCountWithIt()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Usage(4_096, 512, 128_000));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(128_000, viewModel.Usage.Budget);
        Assert.Equal(4_096, viewModel.Usage.Used);
        Assert.Equal("4.1K / 128K", viewModel.Usage.Display);
    }

    [Fact]
    public async Task CompactingSaysSoOnTheStatusLineAndSurvivesTheClosing()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Usage(128_000, 512, 128_000));
        runner.Script.Add(new GenerationUpdate.Usage(40_000, 512, 128_000));
        runner.Script.Add(new GenerationUpdate.Text("压缩之后接着答"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.True(viewModel.Usage.IsCompacted);
        Assert.Equal(ChatText.SummaryCompacted, viewModel.Status);
    }

    [Fact]
    public async Task ADomainCardCarriesWhatThatSubAgentSpent()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            token: Token))!;

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.CharacterKey,
            [new AgentEntryRef(WorkDomains.CharacterKey, entry.Id, "叶重霄")])
        {
            Tokens = 2_400
        });
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "生成一个角色";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Domain);

        Assert.Equal(
            ConversationBubbles.Headline(WorkDomains.CharacterKey, 1, 2_400),
            card.Header);
        Assert.Equal(string.Empty, card.Body);
        Assert.Single(card.VisibleEntries);
    }

    [Fact]
    public async Task FourCharactersWrittenOneAtATimeLandInOneCardNotFour()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        foreach (string name in new[] { "沈砚", "陆晚灯", "老周", "祁三", "余杭", "孟秋" })
        {
            WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.CharacterKey,
                token: Token))!;

            runner.Script.Add(new GenerationUpdate.Domain(
                WorkDomains.CharacterKey,
                [new AgentEntryRef(WorkDomains.CharacterKey, entry.Id, name)])
            {
                Tokens = 1_000
            });
        }

        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "构建一个主角，1 个配角，2 个任意";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Domain);

        Assert.Equal(6, card.Entries.Count);
        Assert.Equal(ConversationBubbles.Headline(WorkDomains.CharacterKey, 6, 6_000), card.Header);
        Assert.Equal(string.Empty, card.Body);
        Assert.Equal(2, card.EntryGroupCount);
        Assert.Equal(ChatText.SummaryEntryGroup(1, 2), card.EntryGroupStatus);
        Assert.Equal(5, card.VisibleEntries.Count);

        card.NextGroupCommand.Execute(null);

        Assert.Single(card.VisibleEntries);
        Assert.Equal("孟秋", card.VisibleEntries[0].Title);
        Assert.Equal(ChatText.SummaryEntryGroup(2, 2), card.EntryGroupStatus);

        Assert.Equal(
            ["沈砚", "陆晚灯", "老周", "祁三", "余杭", "孟秋"],
            card.Entries.Select(entry => entry.Title));
    }

    [Fact]
    public async Task TwoDomainsInOneTurnStayTwoCardsAndNeitherSwallowsTheOther()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        WorkIndexEntry person = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            token: Token))!;

        WorkIndexEntry faction = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.FactionKey,
            token: Token))!;

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.CharacterKey,
            [new AgentEntryRef(WorkDomains.CharacterKey, person.Id, "沈砚")]));
        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.FactionKey,
            [new AgentEntryRef(WorkDomains.FactionKey, faction.Id, "总灯房")]));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "补一个角色和一个势力";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble[] cards =
            [.. viewModel.Messages.Where(bubble => bubble.Kind == ChatBubbleKind.Domain)];

        Assert.Equal(2, cards.Length);
        Assert.Equal("沈砚", Assert.Single(cards[0].Entries).Title);
        Assert.Equal("总灯房", Assert.Single(cards[1].Entries).Title);
    }

    [Fact]
    public async Task TheNextTurnStartsItsOwnCardInsteadOfGrowingThePreviousOne()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        WorkIndexEntry first = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            token: Token))!;

        WorkIndexEntry second = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            token: Token))!;

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.CharacterKey,
            [new AgentEntryRef(WorkDomains.CharacterKey, first.Id, "沈砚")]));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "先来一个角色";

        await viewModel.SendCommand.ExecuteAsync(null);

        runner.Script.Clear();
        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.CharacterKey,
            [new AgentEntryRef(WorkDomains.CharacterKey, second.Id, "陆晚灯")]));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "再来一个";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble[] cards =
            [.. viewModel.Messages.Where(bubble => bubble.Kind == ChatBubbleKind.Domain)];

        Assert.Equal(2, cards.Length);
        Assert.Equal("沈砚", Assert.Single(cards[0].Entries).Title);
        Assert.Equal("陆晚灯", Assert.Single(cards[1].Entries).Title);
    }

    [Fact]
    public async Task AGeneratingConversationIsWhatTheCloseGuardSeesAsBusy()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingBusyRegistry busy = new();

        ConversationViewModel viewModel = Create(
            fixture,
            out RecordingRunner runner,
            new RecordingModelChoices(),
            busy);

        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(busy.Entered);

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal([fixture.Scope.ActiveTitle], busy.Entered);
        Assert.Empty(busy.Busy);
    }

    [Fact]
    public async Task ADomainConversationWithoutAStructuredModelSaysSoInsteadOfThrowing()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Ready = false;

        await viewModel.LoadCommand.ExecuteAsync(null);

        await OpenDomainAsync(viewModel, WorkDomains.AnalysisKey);

        Assert.Empty(viewModel.Messages);
        Assert.Equal(WorksText.NoticeNoDomainModel, viewModel.Status);
        Assert.Contains(WorkDomains.AnalysisKey, runner.Histories);
    }

    [Fact]
    public async Task TheMainConversationSaysSoWhenNothingIsConfiguredForChat()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Clear();

        ConversationViewModel viewModel = Create(
            fixture,
            out _,
            models,
            new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Null(viewModel.Model);
        Assert.False(viewModel.CanCompose);
        Assert.Equal(ChatText.ModelNone, viewModel.ModelCaption);
        Assert.Equal(WorksText.NoticeNoChatModel, viewModel.Status);
    }

    [Fact]
    public async Task UnderAutoANewFirstModelIsFollowedWithoutPinningTheRow()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        RecordingModelChoices models = new();
        ConversationViewModel viewModel = Create(
            fixture,
            out _,
            models,
            new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        models.Options.Insert(0, new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));
        models.NotifyChanged();

        await (viewModel.RefreshModelsCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.True(viewModel.IsAuto);
        Assert.Null(viewModel.Model);
        Assert.Equal(ChatText.ModelAuto, viewModel.ModelCaption);

        ConversationRow row = Assert.Single(fixture.Sessions.Rows(work.Id));
        Assert.Equal(string.Empty, row.ProviderKey);
        Assert.Equal(string.Empty, row.ModelId);
    }

    [Fact]
    public async Task UnderAutoAPurposeChangeKeepsTheConversationComposableWithoutPinning()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        RecordingModelChoices models = new();
        ConversationViewModel viewModel = Create(
            fixture,
            out _,
            models,
            new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        models.Options.Clear();
        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));
        models.NotifyChanged();

        await (viewModel.RefreshModelsCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.True(viewModel.IsAuto);
        Assert.Null(viewModel.Model);
        Assert.True(viewModel.CanCompose);
        Assert.Equal(ChatText.ModelAuto, viewModel.ModelCaption);

        ConversationRow row = Assert.Single(fixture.Sessions.Rows(work.Id));

        Assert.Equal(string.Empty, row.ProviderKey);
        Assert.Equal(string.Empty, row.ModelId);
    }

    [Fact]
    public async Task APinnedModelThatWasRetiredRevertsToAutoAndTheLineSaysSo()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        ConversationViewModel viewModel = Create(
            fixture,
            out _,
            models,
            new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Model = viewModel.Models.First(choice => choice.Key == "deepseek|deepseek-v4-pro");

        await (viewModel.ChooseModelCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.False(viewModel.IsAuto);
        Assert.Equal("DeepSeek V4 Pro", viewModel.Model?.Title);

        models.Options.Clear();
        models.Options.Add(new ModelOption("openai", "gpt-5", "GPT-5"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsAuto);
        Assert.Null(viewModel.Model);
        Assert.Equal(WorksText.NoticeModelGone, viewModel.Status);
    }

    [Fact]
    public async Task TheMainConversationStartsOnAutoWhenModelsAreAvailable()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        RecordingModelChoices models = new();
        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsAuto);
        Assert.Null(viewModel.Model);
        Assert.True(viewModel.CanCompose);
        Assert.Equal(ChatText.ModelAuto, viewModel.ModelCaption);

        ConversationRow row = Assert.Single(fixture.Sessions.Rows(work.Id));
        Assert.Equal(string.Empty, row.ProviderKey);
    }

    [Fact]
    public async Task TurningAutoOffPinsTheFirstModelAndTurningItBackOnClearsThePin()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        RecordingModelChoices models = new();
        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.IsAuto = false;

        await (viewModel.ChooseModelCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.False(viewModel.IsAuto);
        Assert.Equal("DeepSeek V4 Pro", viewModel.Model?.Title);

        ConversationRow pinned = Assert.Single(fixture.Sessions.Rows(work.Id));
        Assert.Equal("deepseek", pinned.ProviderKey);
        Assert.Equal("deepseek-v4-pro", pinned.ModelId);

        viewModel.IsAuto = true;

        await (viewModel.ChooseModelCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Null(viewModel.Model);
        Assert.Equal(ChatText.ModelAuto, viewModel.ModelCaption);

        ConversationRow cleared = Assert.Single(fixture.Sessions.Rows(work.Id));
        Assert.Equal(string.Empty, cleared.ProviderKey);
        Assert.Equal(string.Empty, cleared.ModelId);
    }

    [Fact]
    public async Task UnderAutoTheTurnIsSentWithTheFirstEnabledModel()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();
        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));

        ConversationViewModel viewModel = Create(
            fixture,
            out RecordingRunner runner,
            models,
            new RecordingBusyRegistry());

        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        GenerationRequest sent = runner.Requests[^1];

        Assert.Equal("deepseek", sent.ProviderKey);
        Assert.Equal("deepseek-v4-pro", sent.ModelId);
    }

    [Fact]
    public async Task SwitchingConversationsPullsThatOnesHistoryAndResetsTheMeter()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Usage(4_096, 512, 128_000));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(4_096, viewModel.Usage.Used);

        await OpenDomainAsync(viewModel, WorkDomains.AnalysisKey);

        Assert.Equal(0, viewModel.Usage.Used);
        Assert.Equal(0, viewModel.Usage.Budget);
        Assert.Equal(WorksText.NoticeDomainReadOnly, viewModel.Status);
        Assert.Empty(viewModel.Messages);
    }

    private static async Task<WorkItem> StartedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        return work;
    }

    [Fact]
    public async Task ASearchShowsWhatWasAskedAndFoldsTheResultsIntoTheSameBubble()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Search(["宋代官制"], []));
        runner.Script.Add(new GenerationUpdate.Search(["宋代官制"], ["三省六部  https://example.com/song"]));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "查一下宋代官制";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble activity = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        ChatStep searched = Assert.Single(activity.Steps, step => step.IsCall);

        Assert.Equal(ChatText.Searched, searched.Header);
        Assert.Contains("宋代官制", searched.Summary, StringComparison.Ordinal);
        Assert.Contains("https://example.com/song", searched.Body, StringComparison.Ordinal);
        Assert.True(activity.Folds);
        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Tool);
    }

    [Fact]
    public async Task ReopeningAConversationComesBackInTheModeItWasLeftIn()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Mode = GenerationModes.Plan;

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(GenerationModes.Plan, viewModel.Mode?.Key);

        runner.Script.Add(new GenerationUpdate.Text("接着写"));

        viewModel.Draft = "接着往下写";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(GenerationModes.Plan, Assert.Single(runner.Requests).ModeKey);
    }

    [Fact]
    public async Task PickingAModeWritesItThroughTheRunnerWithoutWaitingForTheNextTurn()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Mode = GenerationModes.Plan;

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(runner.Remembered);

        viewModel.Mode = viewModel.Modes.First(choice => choice.Key == GenerationModes.Step);

        await (viewModel.RememberModeCommand.ExecutionTask ?? Task.CompletedTask);

        GenerationRequest remembered = Assert.Single(runner.Remembered);

        Assert.Equal(GenerationModes.Step, remembered.ModeKey);
        Assert.Equal(viewModel.Current?.SessionKey, remembered.SessionKey);
        Assert.IsType<GenerationTurn.Resume>(remembered.Turn);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task AFinishedTurnStampsTheRowWithTheTimeAndTheTurnCount()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        DateTimeOffset created = Assert.Single(fixture.Sessions.Rows(work.Id)).SpokeAt;

        fixture.Clock.Advance(TimeSpan.FromMinutes(5));

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        viewModel.Draft = "再写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        ConversationRow row = Assert.Single(fixture.Sessions.Rows(work.Id));

        Assert.Equal(2, row.Turns);
        Assert.True(row.SpokeAt > created);
        Assert.Equal(string.Empty, row.ProviderKey);
        Assert.Equal(string.Empty, row.ModelId);
    }

    [Fact]
    public async Task TheModelPickedForOneConversationComesBackWhenItIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Model = viewModel.Models.First(choice => choice.Key == "zhipu|glm-5.3");

        await (viewModel.ChooseModelCommand.ExecutionTask ?? Task.CompletedTask);

        ConversationRow row = Assert.Single(fixture.Sessions.Rows(work.Id));

        Assert.Equal("zhipu", row.ProviderKey);
        Assert.Equal("glm-5.3", row.ModelId);

        ConversationViewModel reopened = Create(fixture, out _, models, new RecordingBusyRegistry());

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Equal("GLM 5.3", reopened.Model?.Title);
    }

    [Fact]
    public async Task PickingSomethingUnderAnotherWorkExplainsTheFlowAndCanSwitchOver()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(first.Id, first.Title);

        RecordingConfirm confirm = new() { Answer = false };

        ConversationViewModel viewModel = Create(
            fixture,
            out _,
            new RecordingModelChoices(),
            new RecordingBusyRegistry(),
            new RecordingNotifier(),
            confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkNode other = viewModel.Catalog.Roots.OfType<WorkNode>().Single(node => node.Id == second.Id);

        await viewModel.Catalog.OpenNodeCommand.ExecuteAsync(other);

        ConfirmRequest asked = Assert.Single(confirm.Asked);

        Assert.Equal(WorksText.MenuSwitchWork, asked.Title);
        Assert.Equal(WorksText.MessageSwitchWork(second.Title), asked.Message);
        Assert.Equal(FormText.Cancel, asked.CancelLabel);
        Assert.Equal(first.Id, fixture.Scope.ActiveWorkId);

        confirm.Answer = true;

        await viewModel.Catalog.OpenNodeCommand.ExecuteAsync(other);

        Assert.Equal(second.Id, fixture.Scope.ActiveWorkId);
        Assert.NotNull(viewModel.ReloadCommand.ExecutionTask);

        await viewModel.ReloadCommand.ExecutionTask!;

        Assert.Equal(second.Id, ((WorkNode)viewModel.Catalog.SelectedNode!).Id);
    }

    [Fact]
    public async Task RenamingTheWorkFromTheConversationTreeReachesTheLibraryAndTheScope()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        RecordingInput input = new() { Answer = "星海沉钟" };

        ConversationViewModel viewModel = Create(
            fixture,
            out _,
            new RecordingModelChoices(),
            new RecordingBusyRegistry(),
            new RecordingNotifier(),
            new RecordingConfirm(),
            input);

        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.Catalog.RenameCommand.ExecuteAsync(null);

        Assert.Equal(FormText.Name, Assert.Single(input.Asked).Label);
        Assert.Equal("星海沉钟", fixture.Scope.ActiveTitle);
        Assert.Equal("星海沉钟", (await fixture.Library.ListAsync(Token)).Single().Title);
        Assert.Equal("星海沉钟", ((WorkNode)viewModel.Catalog.Roots[0]).Title);
    }

    [Fact]
    public async Task DeletingTheConversationTakesTheWholeWorkAndSaysSoFirst()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        RecordingConfirm confirm = new() { Answer = false };

        ConversationViewModel viewModel = Create(
            fixture,
            out _,
            new RecordingModelChoices(),
            new RecordingBusyRegistry(),
            new RecordingNotifier(),
            confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.Catalog.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(
            WorksText.MessageDeleteWorkConversation(work.Title, 0, 0, 0, 0),
            Assert.Single(confirm.Asked).Message);

        Assert.Single(await fixture.Library.ListAsync(Token));

        confirm.Answer = true;

        await viewModel.Catalog.DeleteCommand.ExecuteAsync(null);

        Assert.Empty(await fixture.Library.ListAsync(Token));
        Assert.Null(fixture.Scope.ActiveWorkId);
        Assert.Empty(viewModel.Catalog.Roots);
    }

    [Fact]
    public async Task CreatingFromTheConversationTreeMakesAWorkAndActivatesIt()
    {
        using WorksFixture fixture = new();

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(viewModel.Catalog.Roots);

        await viewModel.Catalog.NewCommand.ExecuteAsync(null);

        Assert.NotNull(viewModel.ReloadCommand.ExecutionTask);

        await viewModel.ReloadCommand.ExecutionTask!;

        WorkNode created = Assert.IsType<WorkNode>(Assert.Single(viewModel.Catalog.Roots));

        Assert.Equal(created.Id, fixture.Scope.ActiveWorkId);
        Assert.NotNull(viewModel.Current);
    }

    [Fact]
    public async Task CollapseAllFoldsEveryWorkButKeepsThemListed()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkNode root = (WorkNode)viewModel.Catalog.Roots[0];

        await root.EnsureChildrenAsync(Token);

        root.IsExpanded = true;

        viewModel.Catalog.CollapseAllCommand.Execute(null);

        Assert.False(root.IsExpanded);
        Assert.Single(viewModel.Catalog.Roots);
    }

    [Fact]
    public async Task TheMenuActsOnConversationsFirstAndKeepsTheWorkLevelPairApart()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        IReadOnlyList<MenuEntry> menu = viewModel.Catalog.Menu;

        Assert.Equal(WorksText.MenuConversationGroup, menu[0].Title);
        Assert.Equal(
            [
                WorksText.MenuNewConversation,
                WorksText.MenuRenameConversation,
                WorksText.MenuDeleteConversation,
                WorksText.MenuClearAll
            ],
            menu[0].Children.Select(child => child.Title));
        Assert.Equal(WorksText.MenuWorkGroup, menu[1].Title);
        Assert.Equal(
            [WorksText.MenuNewWork, WorksText.MenuDeleteWork],
            menu[1].Children.Select(child => child.Title));
        Assert.True(menu[2].IsDivider);
        Assert.Equal(MenuText.CollapseAll, menu[3].Title);
        Assert.Equal(MenuText.Refresh, menu[4].Title);

        Assert.Same(menu, viewModel.Catalog.Menu);
    }

    [Fact]
    public async Task RenamingAndDeletingOnlyApplyToAWorkNode()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.True(viewModel.Catalog.RenameCommand.CanExecute(null));
        Assert.True(viewModel.Catalog.DeleteCommand.CanExecute(null));

        viewModel.Catalog.SelectedNode = await DomainAsync(viewModel, WorkDomains.CharacterKey);

        Assert.False(viewModel.Catalog.RenameCommand.CanExecute(null));
        Assert.False(viewModel.Catalog.DeleteCommand.CanExecute(null));

        WorkNode root = (WorkNode)viewModel.Catalog.Roots[0];

        viewModel.Catalog.SelectedNode = root.Children[0];

        Assert.False(viewModel.Catalog.RenameCommand.CanExecute(null));
        Assert.False(viewModel.Catalog.DeleteCommand.CanExecute(null));
    }

    [Fact]
    public async Task TheModelListIsGatheredOffTheCallingThread()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();
        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        int caller = Environment.CurrentManagedThreadId;

        Blocking.Wait(viewModel.LoadCommand.ExecuteAsync(null));

        Assert.NotEmpty(models.Threads);
        Assert.All(models.Threads, thread => Assert.NotEqual(caller, thread));
        Assert.Single(viewModel.Models);
    }

    [Fact]
    public async Task AReportedIssueTurnsIntoItsOwnBubbleWithTheSentenceFromTheRuleTable()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        AgentIssue issue = WorkLedgerRules.Issue(WorkLedgerRules.PackageChapterWithoutVolume, "Chapter-0007");

        runner.Script.Add(new GenerationUpdate.Issue(WorkDomains.ChapterKey, issue));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写第七章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble reported = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Issue);

        Assert.Equal(WorksText.StatusIssueError, reported.Header);
        Assert.Equal(WorkLedgerRules.Message(issue), reported.Body);
        Assert.Contains("Chapter-0007", reported.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnlyAnErrorBecomesABubbleEverythingTheCodeAlreadyHandledStaysOut()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        AgentIssue stopped = WorkLedgerRules.Issue(WorkLedgerRules.ChangesUnknownEntity, "Character-0099");

        runner.Script.Add(new GenerationUpdate.Issue(
            WorkDomains.ManuscriptKey,
            WorkLedgerRules.Issue(
                WorkLedgerRules.EntityAppended,
                "残破提灯",
                "道具",
                "道具",
                "Prop-0001")));
        runner.Script.Add(new GenerationUpdate.Issue(
            WorkDomains.ManuscriptKey,
            WorkLedgerRules.Issue(WorkLedgerRules.ChangesResolved, "环城高架", "Place-0001")));
        runner.Script.Add(new GenerationUpdate.Issue(
            WorkDomains.ManuscriptKey,
            WorkLedgerRules.Issue(WorkLedgerRules.ChangesPatched, "陈默", "角色状态")));
        runner.Script.Add(new GenerationUpdate.Issue(
            WorkDomains.ManuscriptKey,
            WorkLedgerRules.Issue(WorkLedgerRules.ChangesDropped, "没登记的剧情", "剧情")));
        runner.Script.Add(new GenerationUpdate.Issue(
            WorkDomains.PlotKey,
            WorkLedgerRules.Issue(WorkLedgerRules.ReferenceDangling, "Plot-0009", "剧情")));
        runner.Script.Add(new GenerationUpdate.Issue(WorkDomains.ManuscriptKey, stopped));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写第一章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble shown = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Issue);

        Assert.Equal(WorkLedgerRules.Message(stopped), shown.Body);
        Assert.Equal(WorksText.StatusIssueError, shown.Header);
    }

    [Fact]
    public async Task TheSubDomainsThinkingSitsInItsOwnStepAndStaysAfterTheToolReturns()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", WorkDomains.ManuscriptKey, "闭馆夜的第一声低语"));
        runner.Script.Add(new GenerationUpdate.Working(WorkDomains.ManuscriptKey, "call-1", "先定开场的钟声，"));
        runner.Script.Add(new GenerationUpdate.Working(WorkDomains.ManuscriptKey, "call-1", "再让陈默听见回声"));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "闭馆夜的第一声低语  Chapter-0001"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写第一章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatStep[] steps = [.. viewModel.Messages.SelectMany(bubble => bubble.Steps)];

        ChatStep called = Assert.Single(steps, candidate => candidate.Kind == ChatStepKind.Tool);
        ChatStep thought = Assert.Single(steps, candidate => candidate.Kind == ChatStepKind.Note);

        Assert.Equal("闭馆夜的第一声低语  Chapter-0001", called.Body);
        Assert.DoesNotContain("陈默", called.Body, StringComparison.Ordinal);

        Assert.True(Array.IndexOf(steps, thought) > Array.IndexOf(steps, called));
        Assert.Equal(ConversationBubbles.Pondered(WorkDomains.ManuscriptKey), thought.Header);
        Assert.Equal("先定开场的钟声，再让陈默听见回声", thought.Body);
    }

    [Fact]
    public async Task EveryPlanStepsThinkingLandsUnderTheComposeStepInTheSamePanel()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-plan", "Compose", "角色 4 条、地点 2 条"));
        runner.Script.Add(new GenerationUpdate.Tool("call-plan", string.Empty, "角色 4 条、地点 2 条"));
        runner.Script.Add(new GenerationUpdate.Plan(
        [
            new AgentPlanLine(WorkDomains.CharacterKey, "角色 0/4", AgentPlanLineState.Running),
            new AgentPlanLine(WorkDomains.PlaceKey, "地点 ×2", AgentPlanLineState.Pending)
        ]));
        runner.Script.Add(new GenerationUpdate.Progress(1, 2, "角色 0/4")
        {
            Unit = GenerationProgressUnit.Step
        });
        runner.Script.Add(new GenerationUpdate.Working(WorkDomains.CharacterKey, "call-plan", "先把四个角色的定位分开"));
        runner.Script.Add(new GenerationUpdate.Progress(2, 2, "地点 0/2")
        {
            Unit = GenerationProgressUnit.Step
        });
        runner.Script.Add(new GenerationUpdate.Working(WorkDomains.PlaceKey, "call-plan", "两处地点挨着旧书库"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "角色四个、地点两个";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble panel = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        ChatStep[] steps = [.. panel.Steps];

        ChatStep composed = Assert.Single(steps, candidate => candidate.Kind == ChatStepKind.Tool);

        Assert.Equal(
            [
                ConversationBubbles.Pondered(WorkDomains.CharacterKey),
                ConversationBubbles.Pondered(WorkDomains.PlaceKey)
            ],
            steps.Where(candidate => candidate.Kind == ChatStepKind.Note).Select(candidate => candidate.Header));

        Assert.All(
            steps.Where(candidate => candidate.Kind == ChatStepKind.Note),
            candidate => Assert.True(Array.IndexOf(steps, candidate) > Array.IndexOf(steps, composed)));

        Assert.Equal(
            ["先把四个角色的定位分开", "两处地点挨着旧书库"],
            steps.Where(candidate => candidate.Kind == ChatStepKind.Note).Select(candidate => candidate.Body));
    }

    [Fact]
    public async Task ABatchThatLeftChaptersUnbookedSaysSoThroughTheNotifierAndNotOnlyInTheBubbles()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingNotifier notifier = new();

        ConversationViewModel viewModel = Create(
            fixture,
            out RecordingRunner runner,
            new RecordingModelChoices(),
            new RecordingBusyRegistry(),
            notifier);

        runner.Script.Add(new GenerationUpdate.Progress(1, 3, "第一章"));
        runner.Script.Add(new GenerationUpdate.Issue(
            WorkDomains.ManuscriptKey,
            WorkLedgerRules.Issue(WorkLedgerRules.ConflictBackward, "Plot-0001", "Climax", "Active")));
        runner.Script.Add(new GenerationUpdate.Progress(2, 3, "第二章"));
        runner.Script.Add(new GenerationUpdate.Issue(
            WorkDomains.ManuscriptKey,
            WorkLedgerRules.Issue(WorkLedgerRules.SecretKnowerRepeated, "沈砚", "身世")));
        runner.Script.Add(new GenerationUpdate.Progress(3, 3, "第三章"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "连写三章";

        await viewModel.SendCommand.ExecuteAsync(null);

        NotificationEntry warned = Assert.Single(notifier.Shown);

        Assert.Equal(NotificationLevel.Warning, warned.Level);
        Assert.Equal(WorksText.StatusBatchIssuesTitle, warned.Title);
        Assert.Equal(WorksText.StatusBatchIssuesMessage(3, 1), warned.Message);
    }

    [Fact]
    public async Task ABatchWhereEveryChapterPassedNeverRaisesANotification()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingNotifier notifier = new();

        ConversationViewModel viewModel = Create(
            fixture,
            out RecordingRunner runner,
            new RecordingModelChoices(),
            new RecordingBusyRegistry(),
            notifier);

        runner.Script.Add(new GenerationUpdate.Progress(1, 2, "第一章"));
        runner.Script.Add(new GenerationUpdate.Issue(
            WorkDomains.ManuscriptKey,
            WorkLedgerRules.Issue(WorkLedgerRules.SecretKnowerRepeated, "沈砚", "身世")));
        runner.Script.Add(new GenerationUpdate.Progress(2, 2, "第二章"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "连写两章";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Empty(notifier.Shown);
    }

    [Fact]
    public async Task ASingleChapterKeepsItsIssueInTheBubblesWithoutRaisingANotification()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingNotifier notifier = new();

        ConversationViewModel viewModel = Create(
            fixture,
            out RecordingRunner runner,
            new RecordingModelChoices(),
            new RecordingBusyRegistry(),
            notifier);

        runner.Script.Add(new GenerationUpdate.Issue(
            WorkDomains.ManuscriptKey,
            WorkLedgerRules.Issue(WorkLedgerRules.ConflictBackward, "Plot-0001", "Climax", "Active")));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写第七章";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Empty(notifier.Shown);
        Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Issue);
    }

    [Fact]
    public async Task ASessionThatCannotBeReadBackSaysSoInTheConversationInsteadOfGoingQuiet()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out _);

        await fixture.SessionStore.BrokeAsync(
            fixture.Scope.ActiveWorkId!,
            WorkDomains.CharacterKey,
            null,
            TestContext.Current.CancellationToken);

        ChatBubble lost = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Issue);

        Assert.Equal(WorksText.StatusSessionLostTitle, lost.Header);
        Assert.Contains(WorkDomains.CharacterKey, lost.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheModelDropdownMenuNestsTheFourItemsAndTicksWhatIsChosen()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new()
        {
            Effort = "medium",
            Tiers = { 200_000, 1_000_000 },
            SupportsFast = true
        };

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        IReadOnlyList<MenuEntry> menu = viewModel.Quick.Menu;

        Assert.Equal(
            [ChatText.Thinking, ChatText.Tier, ChatText.Effort, ChatText.Fast],
            menu.Select(entry => entry.Title));

        // 前三项点开才是全部取值，Fast 是个勾不再展开
        Assert.True(menu[0].IsHeader);
        Assert.True(menu[1].IsHeader);
        Assert.True(menu[2].IsHeader);
        Assert.False(menu[3].IsHeader);

        // 一级那行显示当前生效值，二级里当前项打勾
        Assert.Equal("medium", menu[2].Detail);
        Assert.Equal("medium", menu[2].Children.Single(child => child.IsChecked).Title);

        // 档位一级显示默认，二级第一项就是默认
        Assert.Equal(ChatText.Default, menu[1].Detail);
        Assert.Equal(ChatText.Default, menu[1].Children[0].Title);
        Assert.Equal(3, menu[1].Children.Count);
    }

    [Fact]
    public async Task PickingFromTheModelDropdownMenuLandsOnThatModelRightAway()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new() { Tiers = { 200_000, 1_000_000 }, SupportsFast = true };

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        MenuEntry tier = viewModel.Quick.Menu[1];
        MenuEntry chosen = tier.Children.Single(child => child.Title == "200K");

        chosen.Command?.Execute(chosen.Parameter);

        await (viewModel.Quick.TuneCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Equal(200_000, models.Tuned[^1].Edit.ContextTier);

        // 勾跟着走，一级那行也换成新值
        Assert.Equal("200K", viewModel.Quick.Menu[1].Detail);
        Assert.Equal("200K", viewModel.Quick.Menu[1].Children.Single(child => child.IsChecked).Title);

        MenuEntry fast = viewModel.Quick.Menu[3];

        Assert.False(fast.IsChecked);

        fast.Command?.Execute(fast.Parameter);

        await (viewModel.Quick.TuneCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.True(models.Tuned[^1].Edit.Fast);
        Assert.True(viewModel.Quick.Menu[3].IsChecked);
    }

    [Fact]
    public async Task FastSwitchReachesDefaultOnAndOff()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new() { SupportsFast = true };

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        MenuEntry fast = viewModel.Quick.Menu[3];

        fast.Command?.Execute(true);
        await (viewModel.Quick.TuneCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.True(models.Tuned[^1].Edit.Fast);

        fast = viewModel.Quick.Menu[3];
        fast.Command?.Execute(fast.Parameter);
        await (viewModel.Quick.TuneCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.False(models.Tuned[^1].Edit.Fast);

        fast = viewModel.Quick.Menu[3];
        fast.Command?.Execute(fast.Parameter);
        await (viewModel.Quick.TuneCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Null(models.Tuned[^1].Edit.Fast);
    }

    [Fact]
    public async Task EditOnARowEditsThatRowsModelNotTheSelectedOne()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsAuto);
        Assert.Null(viewModel.Model);

        IComposerHost host = viewModel;

        host.BeginTuning(viewModel.Models[1]);

        Assert.True(viewModel.Quick.IsEditing);
        Assert.Contains("GLM 5.3", viewModel.Quick.Editing, StringComparison.Ordinal);
        Assert.Contains("GLM 5.3", viewModel.Quick.Tuned, StringComparison.Ordinal);
        Assert.True(viewModel.IsAuto);
        Assert.Null(viewModel.Model);

        IReadOnlyList<MenuEntry> menu = viewModel.Quick.Menu;

        Assert.Equal(4, menu.Count);

        MenuEntry effort = menu[2];
        MenuEntry chosen = effort.Children.Single(child => child.Title == "high");

        chosen.Command?.Execute(chosen.Parameter);

        await (viewModel.Quick.TuneCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Equal("glm-5.3", models.Tuned[^1].Model.ModelId);
        Assert.Equal("high", models.Tuned[^1].Edit.Effort);
    }

    [Fact]
    public async Task ClosingTheModelDropdownAlsoClosesItsTuningPanel()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        IComposerHost host = viewModel;

        host.BeginTuning(viewModel.Models[1]);

        Assert.True(viewModel.Quick.IsEditing);

        host.EndTuning();

        Assert.False(viewModel.Quick.IsEditing);
    }

    [Fact]
    public async Task TuningStaysOpenAcrossPicksBecauseTheListIsNotRebuiltWhileEditing()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        IComposerHost host = viewModel;

        host.BeginTuning(viewModel.Models[1]);

        int listBuilds = models.Threads.Count;

        models.Effort = "high";
        models.NotifyChanged();
        await (viewModel.RefreshModelsCommand.ExecutionTask ?? Task.CompletedTask);

        models.ContextTier = 200_000;
        models.NotifyChanged();
        await (viewModel.RefreshModelsCommand.ExecutionTask ?? Task.CompletedTask);

        // 编辑期间连点两次参数：面板不关，列表一次都没重建
        Assert.True(viewModel.Quick.IsEditing);
        Assert.Equal(listBuilds, models.Threads.Count);

        // 焦点移出、下拉关闭时才补一次标题刷新
        host.EndTuning();
        await (viewModel.RefreshModelTitlesCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.False(viewModel.Quick.IsEditing);
        Assert.Equal(listBuilds + 1, models.Threads.Count);
    }

    [Fact]
    public async Task AModelRefreshKeepsAnOpenEditorOnTheRowThatOpenedIt()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        IComposerHost host = viewModel;

        host.BeginTuning(viewModel.Models[1]);

        models.Effort = "high";
        models.NotifyChanged();

        await (viewModel.RefreshModelsCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.True(viewModel.Quick.IsEditing);
        Assert.Contains("GLM 5.3", viewModel.Quick.Editing, StringComparison.Ordinal);

        viewModel.Quick.Effort = viewModel.Quick.Efforts.Single(choice => choice.Value == "low");

        await (viewModel.Quick.TuneCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Equal("glm-5.3", models.Tuned[^1].Model.ModelId);
    }

    [Fact]
    public async Task AnOpenEditorClosesWhenItsModelDisappears()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        IComposerHost host = viewModel;

        host.BeginTuning(viewModel.Models[1]);
        models.Options.RemoveAt(1);
        models.MissingProvider = "zhipu";
        models.MissingModel = "glm-5.3";
        models.NotifyChanged();

        await (viewModel.RefreshModelsCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.False(viewModel.Quick.IsEditing);
        Assert.Contains("DeepSeek V4 Pro", viewModel.Quick.Tuned, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefillKeepsStableChoiceCollectionsAndCollapsedGroups()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new() { Tiers = { 200_000, 1_000_000 } };

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        ModelOption candidate = viewModel.Quick.Candidates[1];
        Choice<string> effort = viewModel.Quick.Efforts[1];
        Choice<int?> tier = viewModel.Quick.Tiers[1];
        MenuEntry thinking = viewModel.Quick.Menu[0];

        Assert.True(thinking.IsExpanded);

        viewModel.Quick.ToggleGroupCommand.Execute(thinking.Title);

        Assert.False(viewModel.Quick.Menu[0].IsExpanded);

        models.Effort = "high";
        models.NotifyChanged();

        await (viewModel.RefreshModelsCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Same(candidate, viewModel.Quick.Candidates[1]);
        Assert.Same(effort, viewModel.Quick.Efforts[1]);
        Assert.Same(tier, viewModel.Quick.Tiers[1]);
        Assert.False(viewModel.Quick.Menu[0].IsExpanded);
    }

    [Fact]
    public async Task AThousandCandidateRefillsStayWithinTheInteractionBudget()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        for (int index = 1; index < 1_000; index++)
        {
            models.Options.Add(new ModelOption("provider", "model-" + index, "Model " + index));
        }

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Stopwatch clock = Stopwatch.StartNew();

        for (int index = 0; index < 100; index++)
        {
            viewModel.Quick.Refresh("deepseek", "deepseek-v4-pro");
        }

        clock.Stop();

        Console.WriteLine($"一千候选重复刷新一百次 {clock.Elapsed.TotalMilliseconds:0.###} 毫秒");

        Assert.True(clock.ElapsedMilliseconds < 100);
    }

    [Fact]
    public async Task OpeningTheQuickPanelRefreshesTheSelectedModelAndClosesRowEditing()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        IComposerHost host = viewModel;

        host.BeginTuning(viewModel.Models[1]);
        models.Effort = "high";
        viewModel.Quick.IsOpen = true;

        Assert.False(viewModel.Quick.IsEditing);
        Assert.Equal("high", viewModel.Quick.Effort.Value);
        Assert.Contains("DeepSeek V4 Pro", viewModel.Quick.Tuned, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheMenuShutsTheItemsThisModelCannotDo()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new()
        {
            SupportsThinking = false,
            CanTurnOffThinking = false,
            CanEditThinking = false,
            SupportsFast = false
        };

        models.Efforts.Clear();

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        IReadOnlyList<MenuEntry> menu = viewModel.Quick.Menu;

        Assert.All(menu, entry => Assert.False(entry.IsEnabled));
        Assert.Equal(4, menu.Count);
    }

    [Fact]
    public async Task TheQuickPanelOpensOnWhatIsActuallyInEffectRightNow()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));
        models.Thinking = true;
        models.Effort = "medium";

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal("DeepSeek V4 Pro", viewModel.Quick.Primary?.Title);
        Assert.Equal("GLM 5.3", viewModel.Quick.Fallback?.Title);
        Assert.True(viewModel.Quick.CanEditThinking);

        Assert.True(viewModel.Quick.Thinking.Value);
        Assert.Equal("medium", viewModel.Quick.Effort.Value);

        Assert.Contains("DeepSeek V4 Pro", viewModel.Quick.Tuned, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TurningThinkingOffOnThePanelLandsOnThatModelWithoutASaveButton()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Quick.Thinking = viewModel.Quick.Thinkings.Single(choice => choice.Value == false);

        await (viewModel.Quick.TuneCommand.ExecutionTask ?? Task.CompletedTask);

        viewModel.Quick.Effort = viewModel.Quick.Efforts.Single(choice => choice.Value == "high");

        await (viewModel.Quick.TuneCommand.ExecutionTask ?? Task.CompletedTask);

        (ModelOption model, ModelTuneEdit edit) = models.Tuned[^1];

        Assert.Equal("deepseek-v4-pro", model.ModelId);
        Assert.False(edit.Thinking);
        Assert.Equal("high", edit.Effort);
    }

    [Fact]
    public async Task WhatThePanelWroteIsTheModelsOwnSettingNotThisTurnsOwn()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new() { Tiers = { 200_000, 1_000_000 }, SupportsFast = true };

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.True(viewModel.Quick.CanEditTier);
        Assert.True(viewModel.Quick.CanEditFast);

        viewModel.Quick.Tier = viewModel.Quick.Tiers.Single(choice => choice.Value == 200_000);

        await (viewModel.Quick.TuneCommand.ExecutionTask ?? Task.CompletedTask);

        viewModel.Quick.Fast = viewModel.Quick.Fasts.Single(choice => choice.Value == true);

        await (viewModel.Quick.TuneCommand.ExecutionTask ?? Task.CompletedTask);

        (ModelOption model, ModelTuneEdit edit) = models.Tuned[^1];

        Assert.Equal("deepseek-v4-pro", model.ModelId);
        Assert.Equal(200_000, edit.ContextTier);
        Assert.True(edit.Fast);
    }

    [Fact]
    public async Task ReopeningAConversationBringsBackWhatTheModelIsSetTo()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new()
        {
            Thinking = false,
            Effort = "high",
            ContextTier = 200_000,
            Tiers = { 200_000, 1_000_000 }
        };

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.False(viewModel.Quick.Thinking.Value);
        Assert.Equal("high", viewModel.Quick.Effort.Value);
        Assert.Equal(200_000, viewModel.Quick.Tier.Value);
        Assert.Empty(models.Tuned);
    }

    [Fact]
    public async Task ChangingThePurposeAssignmentFromThePanelOnlyTouchesThoseTwoBoxes()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(models.Assigned);

        viewModel.Quick.Fallback = ConversationQuick.Unset;

        await (viewModel.Quick.AssignCommand.ExecutionTask ?? Task.CompletedTask);

        (ModelOption? primary, ModelOption? fallback) = Assert.Single(models.Assigned);

        Assert.Equal("deepseek", primary?.ProviderKey);
        Assert.Null(fallback);
    }

    [Fact]
    public async Task AModelWithNoThinkingControlLeavesThoseTwoBoxesShutAndSaysWhy()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new()
        {
            SupportsThinking = false,
            CanTurnOffThinking = false,
            CanEditThinking = false
        };

        models.Efforts.Clear();

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.False(viewModel.Quick.CanEditThinking);
        Assert.False(viewModel.Quick.CanEditEffort);
        Assert.False(viewModel.Quick.CanEditFast);
        Assert.Single(viewModel.Quick.Efforts);
    }

    [Fact]
    public async Task AModelThatOnlyGradesEffortLeavesTheThinkingBoxShut()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new()
        {
            SupportsThinking = true,
            CanTurnOffThinking = true,
            CanEditThinking = false
        };

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.False(viewModel.Quick.CanEditThinking);
        Assert.True(viewModel.Quick.CanEditEffort);

        // 关掉思考这件事由强度里那一档承担，所以「关」并进强度而不是留在思考上
        Assert.Contains(viewModel.Quick.Efforts, choice => choice.Value == GenerationEfforts.Off);
    }

    [Fact]
    public async Task RefillingThePanelNeverWritesAnythingBackByItself()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        RecordingModelChoices models = new();

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(models.Assigned);

        models.Options.Clear();
        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));
        models.NotifyChanged();

        await (viewModel.RefreshModelsCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Empty(models.Assigned);
        Assert.Empty(models.Tuned);
        Assert.Equal("GLM 5.3", viewModel.Quick.Primary?.Title);
    }

    [Fact]
    public async Task PickingAModelInTheFallbackBoxMovesTheTuningMarkerOntoIt()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));
        models.Options.Add(new ModelOption("openai", "gpt-5", "GPT-5"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Quick.IsOpen = true;

        Assert.Contains("DeepSeek V4 Pro", viewModel.Quick.Tuned, StringComparison.Ordinal);
        Assert.Equal(
            ChatText.NoticeTuningRole(ChatText.PurposeChat + " · [" + ChatText.Primary + "]"),
            viewModel.Quick.TuningStatus);

        viewModel.Quick.Fallback = viewModel.Quick.Candidates.Single(option => option.ModelId == "gpt-5");

        await (viewModel.Quick.AssignCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Contains("GPT-5", viewModel.Quick.Tuned, StringComparison.Ordinal);
        Assert.Equal(
            ChatText.NoticeTuningRole(ChatText.PurposeChat + " · [" + ChatText.Fallback + "]"),
            viewModel.Quick.TuningStatus);

        (ModelOption? primary, ModelOption? fallback) = models.Assigned[^1];

        Assert.Equal("deepseek", primary?.ProviderKey);
        Assert.Equal("gpt-5", fallback?.ModelId);
    }

    [Fact]
    public async Task SwitchingToTheFallbackSurvivesARefreshAndTheParameterEditLandsOnIt()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));
        models.Options.Add(new ModelOption("openai", "gpt-5", "GPT-5"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Quick.IsOpen = true;

        viewModel.Quick.Fallback = viewModel.Quick.Candidates.Single(option => option.ModelId == "gpt-5");

        await (viewModel.Quick.AssignCommand.ExecutionTask ?? Task.CompletedTask);

        models.NotifyChanged();

        await (viewModel.RefreshModelsCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Contains("GPT-5", viewModel.Quick.Tuned, StringComparison.Ordinal);

        viewModel.Quick.Effort = viewModel.Quick.Efforts.Single(choice => choice.Value == "high");

        await (viewModel.Quick.TuneCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Equal("gpt-5", models.Tuned[^1].Model.ModelId);
        Assert.Equal("high", models.Tuned[^1].Edit.Effort);
    }

    [Fact]
    public async Task PickingAModelInTheComposerDropdownMakesItTheChatPrimaryAndKeepsTheFallback()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));
        models.Options.Add(new ModelOption("openai", "gpt-5", "GPT-5"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(models.Assigned);

        viewModel.Model = viewModel.Models.First(choice => choice.Key == "openai|gpt-5");

        await (viewModel.ChooseModelCommand.ExecutionTask ?? Task.CompletedTask);

        (ModelOption? primary, ModelOption? fallback) = Assert.Single(models.Assigned);

        Assert.Equal(ModelRole.Chat, Assert.Single(models.AssignedRoles));
        Assert.Equal("gpt-5", primary?.ModelId);
        Assert.Equal("glm-5.3", fallback?.ModelId);

        ConversationRow row = Assert.Single(fixture.Sessions.Rows(work.Id));

        Assert.Equal("openai", row.ProviderKey);
        Assert.Equal("gpt-5", row.ModelId);
    }

    [Fact]
    public async Task PickingTheFallbackInTheComposerDropdownSwapsItWithThePrimary()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Model = viewModel.Models.First(choice => choice.Key == "zhipu|glm-5.3");

        await (viewModel.ChooseModelCommand.ExecutionTask ?? Task.CompletedTask);

        (ModelOption? primary, ModelOption? fallback) = Assert.Single(models.Assigned);

        Assert.Equal("glm-5.3", primary?.ModelId);
        Assert.Equal("deepseek-v4-pro", fallback?.ModelId);
    }

    [Fact]
    public async Task APrimaryChangedElsewhereMovesThePinnedComposerDropdownAndTheRowWithIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));
        models.Options.Add(new ModelOption("openai", "gpt-5", "GPT-5"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Model = viewModel.Models.First(choice => choice.Key == "openai|gpt-5");

        await (viewModel.ChooseModelCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.False(viewModel.IsAuto);
        Assert.Equal("GPT-5", viewModel.Model?.Title);

        models.Prefer(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));
        models.NotifyChanged();

        await (viewModel.RefreshModelsCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.False(viewModel.IsAuto);
        Assert.Equal("GLM 5.3", viewModel.Model?.Title);
        Assert.Equal("GLM 5.3", viewModel.ModelCaption);

        ConversationRow row = Assert.Single(fixture.Sessions.Rows(work.Id));

        Assert.Equal("zhipu", row.ProviderKey);
        Assert.Equal("glm-5.3", row.ModelId);
    }

    [Fact]
    public async Task OpeningAConversationMakesTheModelItRememberedTheChatPrimaryAgain()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));
        models.Options.Add(new ModelOption("openai", "gpt-5", "GPT-5"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Model = viewModel.Models.First(choice => choice.Key == "openai|gpt-5");

        await (viewModel.ChooseModelCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Equal("gpt-5", Assert.Single(fixture.Sessions.Rows(work.Id)).ModelId);

        models.Prefer(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));
        models.Assigned.Clear();
        models.AssignedRoles.Clear();

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsAuto);
        Assert.Equal("GPT-5", viewModel.Model?.Title);

        (ModelOption? primary, ModelOption? fallback) = Assert.Single(models.Assigned);

        Assert.Equal(ModelRole.Chat, Assert.Single(models.AssignedRoles));
        Assert.Equal("gpt-5", primary?.ModelId);
        Assert.Equal("glm-5.3", fallback?.ModelId);
    }

    [Fact]
    public async Task PickingTheModelThatIsAlreadyThePrimaryOrGoingBackToAutoWritesNothing()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingModelChoices models = new();

        models.Options.Add(new ModelOption("zhipu", "glm-5.3", "GLM 5.3"));

        ConversationViewModel viewModel = Create(fixture, out _, models, new RecordingBusyRegistry());

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Model = viewModel.Models.First(choice => choice.Key == "deepseek|deepseek-v4-pro");

        await (viewModel.ChooseModelCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Empty(models.Assigned);

        viewModel.IsAuto = true;

        await (viewModel.ChooseModelCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Empty(models.Assigned);
    }

    private static ConversationViewModel Create(WorksFixture fixture, out RecordingRunner runner)
    {
        return Create(fixture, out runner, new RecordingModelChoices(), new RecordingBusyRegistry());
    }

    private static ConversationViewModel Create(
        WorksFixture fixture,
        out RecordingRunner runner,
        RecordingModelChoices models,
        RecordingBusyRegistry busy)
    {
        return Create(fixture, out runner, models, busy, new RecordingNotifier());
    }

    private static async Task<WorkDomainNode> DomainAsync(ConversationViewModel viewModel, string domainKey)
    {
        WorkNode root = (WorkNode)viewModel.Catalog.Roots[0];

        await root.EnsureChildrenAsync(Token);

        return root.Children
            .SelectMany(branch => branch.Children)
            .OfType<WorkDomainNode>()
            .Single(domain => domain.Key == domainKey);
    }

    private static async Task OpenDomainAsync(ConversationViewModel viewModel, string domainKey)
    {
        WorkDomainNode domain = await DomainAsync(viewModel, domainKey);

        viewModel.Catalog.SelectedNode = domain;

        await viewModel.Catalog.OpenNodeCommand.ExecuteAsync(domain);
    }

    private static ConversationViewModel Create(
        WorksFixture fixture,
        out RecordingRunner runner,
        RecordingModelChoices models,
        RecordingBusyRegistry busy,
        RecordingNotifier notifier)
    {
        return Create(fixture, out runner, models, busy, notifier, new RecordingConfirm());
    }

    private static ConversationViewModel Create(
        WorksFixture fixture,
        out RecordingRunner runner,
        RecordingModelChoices models,
        RecordingBusyRegistry busy,
        RecordingNotifier notifier,
        RecordingConfirm confirm,
        RecordingInput? input = null)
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
            models,
            new ConversationCards(fixture.Navigator),
            fixture.Handoff(),
            input ?? new RecordingInput(),
            confirm,
            busy,
            notifier,
            new RecordingClipboard(),
            new RecordingDocumentPicker(),
            fixture.Gates,
            fixture.Prompts,
            new global::TY.Framework.Common.Helpers.Tokens.TokenCounter(),
            fixture.Planning,
            new FixedClock(),
            NullLogger<ConversationViewModel>.Instance);
    }

    private static Dictionary<string, System.Text.Json.JsonElement> Fields(
        params (string Key, string Json)[] values)
    {
        Dictionary<string, System.Text.Json.JsonElement> fields = new(StringComparer.Ordinal);

        foreach ((string key, string json) in values)
        {
            using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(json);

            fields[key] = document.RootElement.Clone();
        }

        return fields;
    }
}
