using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Assistant.Models;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Modules.Assistant.Skills;
using global::TY.Services.Modules.Assistant.Agents;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed class StubChatClientFactory : IChatClientFactory
{
    private readonly ScriptedChatClient _scripted;

    public StubChatClientFactory(ScriptedChatClient scripted)
    {
        _scripted = scripted;
    }

    public ModelProfile Profile { get; set; } = new()
    {
        Id = "sample-model",
        Kind = ModelKind.Chat,
        Context = 200_000,
        MaxOutput = 8_192,
        Tools = true,
        Structured = true
    };

    public bool Available { get; set; } = true;

    public ModelIdlePolicy Idle { get; set; } = ModelIdlePolicy.Default;

    public bool Structured { get; set; } = true;

    public bool Polish { get; set; } = true;

    public int Handouts { get; private set; }

    public List<ModelPurpose> Requested { get; } = [];

    public List<ModelPurpose> Picked { get; } = [];

    public List<ModelPurpose> Profiled { get; } = [];

    public int Revision { get; set; }

    public Func<IChatClient, IChatClient>? Wrap { get; set; }

    public bool TryCreate(
        ModelReference reference,
        [NotNullWhen(true)] out IChatClient? client,
        [NotNullWhen(true)] out ModelProfile? profile)
    {
        client = null;
        profile = null;

        if (!Available)
        {
            return false;
        }

        Handouts++;

        client = new ChatClientBuilder(new ModelIdleChatClient(_scripted, () => Idle, TimeProvider.System, NullLogger<ModelIdleChatClient>.Instance))
            .UseFunctionInvocation(
                NullLoggerFactory.Instance,
                invoking => invoking.AllowConcurrentInvocation = false)
            .Build();

        if (Wrap is not null)
        {
            client = Wrap(client);
        }

        profile = Profile;

        return true;
    }

    public bool TryCreatePicked(
        ModelPurpose purpose,
        ModelReference reference,
        [NotNullWhen(true)] out IChatClient? client,
        [NotNullWhen(true)] out ModelProfile? profile)
    {
        Picked.Add(purpose);

        return TryCreate(reference, out client, out profile);
    }

    public bool TryCreateFor(
        ModelPurpose purpose,
        [NotNullWhen(true)] out IChatClient? client,
        [NotNullWhen(true)] out ModelProfile? profile)
    {
        Requested.Add(purpose);

        if (Unassigned(purpose))
        {
            client = null;
            profile = null;

            return false;
        }

        return TryCreate(new ModelReference(), out client, out profile);
    }

    public bool TryProfileFor(ModelPurpose purpose, [NotNullWhen(true)] out ModelProfile? profile)
    {
        Profiled.Add(purpose);
        profile = null;

        if (!Available || Unassigned(purpose))
        {
            return false;
        }

        profile = Profile;

        return true;
    }

    private bool Unassigned(ModelPurpose purpose)
    {
        return purpose switch
        {
            ModelPurpose.Structured => !Structured,
            ModelPurpose.Polish => !Polish,
            _ => false
        };
    }
}

public sealed class RecordingScope : IGenerationScope
{
    private readonly GenerationScope _scope = new();

    public List<string> Opened { get; } = [];

    public string Current => _scope.Current;

    public bool IsInside => _scope.IsInside;

    public IDisposable Begin(string operationId)
    {
        IDisposable operation = _scope.Begin(operationId);
        Opened.Add(_scope.Current);

        return operation;
    }
}

public sealed class AgentsFixture : IDisposable
{
    public AgentsFixture(params IAgentDomain[] domains)
        : this(null, null, null, null, domains)
    {
    }

    public AgentsFixture(IAgentDirectives directives, params IAgentDomain[] domains)
        : this(directives, null, null, null, domains)
    {
    }

    public AgentsFixture(
        ManualResetEventSlim? entered,
        ManualResetEventSlim? release,
        params IAgentDomain[] domains)
        : this(null, entered, release, null, domains)
    {
    }

    public AgentsFixture(IChatClientFactory clients, params IAgentDomain[] domains)
        : this(null, null, null, clients, domains)
    {
    }

    private AgentsFixture(
        IAgentDirectives? directives,
        ManualResetEventSlim? entered,
        ManualResetEventSlim? release,
        IChatClientFactory? supplied,
        params IAgentDomain[] domains)
    {
        Root = Path.Combine(Path.GetTempPath(), "天衍编排测试-" + Guid.NewGuid().ToString("N"));

        StoragePathHelper paths = new(Root, true);
        JsonStore store = new();

        SkillsOptionsStore packOptions = new(paths, store);

        Packs = new SkillLibrary(
            paths,
            store,
            new SkillBuiltIns(NullLogger<SkillBuiltIns>.Instance),
            packOptions,
            TimeProvider.System,
            NullLogger<SkillLibrary>.Instance);

        PromptsOptionsStore promptOptions = new(paths, store);

        PromptLibrary prompts = new(
            paths,
            store,
            new PromptBuiltIns(NullLogger<PromptBuiltIns>.Instance),
            promptOptions,
            TimeProvider.System,
            NullLogger<PromptLibrary>.Instance);

        Prompts = prompts;
        PromptOptions = promptOptions;

        Session = new SkillsSession(Packs, packOptions, prompts, promptOptions);
        Skills = new AgentSkills(Packs, packOptions, prompts, promptOptions, NullLoggerFactory.Instance, NullLogger<AgentSkills>.Instance);

        Scripted = new ScriptedChatClient();
        Clients = new StubChatClientFactory(Scripted);
        Sessions = new RecordingSessionStore { Entered = entered, Release = release };
        Checkpoints = new RecordingCheckpointStore();
        Directives = new RecordingDirectives();
        Domains = new AgentDomains(domains, new global::TY.Tests.Framework.Common.RecordingLogger<AgentDomains>());

        Compactions = new global::TY.Tests.Framework.Common.RecordingLogger<AgentContext>();

        IAgentDirectives spoken = directives ?? Directives;

        Catalog = new PromptCatalog(prompts, promptOptions);

        AgentContext context = new(
            supplied ?? Clients,
            spoken,
            NullLoggerFactory.Instance,
            TimeProvider.System,
            Compactions);
        AgentSessions sessions = new(
            Sessions,
            Domains,
            spoken,
            TimeProvider.System,
            NullLogger<AgentSessions>.Instance);
        AgentTools tools = new(Domains, [], spoken, new RecordingBrief(), NullLogger<AgentTools>.Instance);

        Approvals = new RecordingApprovalStore();

        Group = new AgentGroup(
            supplied ?? Clients,
            Domains,
            spoken,
            tools,
            context,
            Skills,
            Catalog,
            sessions,
            Approvals,
            NullLoggerFactory.Instance,
            NullLogger<AgentGroup>.Instance,
            TimeProvider.System);

        Runner = new AgentOrchestrator(
            Group,
            sessions,
            Domains,
            spoken,
            [],
            Checkpoints,
            Scope,
            TimeProvider.System,
            NullLogger<AgentOrchestrator>.Instance);

        Tools = tools;
        Context = context;
    }

    public string Root { get; }

    public SkillLibrary Packs { get; }

    public SkillsSession Session { get; }

    public AgentSkills Skills { get; }

    public ScriptedChatClient Scripted { get; }

    public StubChatClientFactory Clients { get; }

    public RecordingSessionStore Sessions { get; }

    public RecordingCheckpointStore Checkpoints { get; }

    public RecordingDirectives Directives { get; }

    public global::TY.Tests.Framework.Common.RecordingLogger<AgentContext> Compactions { get; }

    public AgentDomains Domains { get; }

    public AgentTools Tools { get; }

    public AgentContext Context { get; }

    public AgentGroup Group { get; }

    public RecordingApprovalStore Approvals { get; }

    public AgentOrchestrator Runner { get; }

    public RecordingScope Scope { get; } = new();

    public PromptLibrary Prompts { get; }

    public PromptsOptionsStore PromptOptions { get; }

    public PromptCatalog Catalog { get; }

    public async Task<PromptRecord> SeedPromptAsync(string scope, string body)
    {
        PromptRecord record = await Prompts.CreateAsync("测试提示词", scope, body);

        await PromptOptions.SaveAsync(new PromptsOptions
        {
            States = [.. PromptOptions.Current.States, new PromptState { Key = record.Key, IsEnabled = true }]
        });

        return record;
    }

    public AgentResources Resources { get; } = new(NullLogger.Instance);

    public void Dispose()
    {
        Group.Dispose();
        Resources.Dispose();
        Checkpoints.Dispose();

        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, true);
        }
    }
}
