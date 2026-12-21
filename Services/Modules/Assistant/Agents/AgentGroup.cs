using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentGroup : IDomainHost, IDisposable
{
    public const string MainName = "Conversation";

    private const float StructuredTemperature = 0.3f;

    private readonly IChatClientFactory _clients;

    private readonly IAgentDomainSource _domains;

    private readonly IAgentDirectives _directives;

    private readonly AgentTools _tools;

    private readonly AgentContext _context;

    private readonly AgentSkills _skills;

    private readonly IPromptCatalog _prompts;

    private readonly AgentSessions _sessions;

    private readonly IAgentApprovalStore _approvals;

    private readonly ILoggerFactory _loggers;

    private readonly ILogger<AgentGroup> _logger;

    private readonly AgentHandles _handles;

    private readonly ConcurrentDictionary<string, AgentApproval> _standing = new(StringComparer.Ordinal);

    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly AgentDomainRunner _runner;

    public AgentGroup(
        IChatClientFactory clients,
        IAgentDomainSource domains,
        IAgentDirectives directives,
        AgentTools tools,
        AgentContext context,
        AgentSkills skills,
        IPromptCatalog prompts,
        AgentSessions sessions,
        IAgentApprovalStore approvals,
        ILoggerFactory loggers,
        ILogger<AgentGroup> logger,
        TimeProvider clock)
    {
        _clients = clients;
        _domains = domains;
        _directives = directives;
        _tools = tools;
        _context = context;
        _skills = skills;
        _prompts = prompts;
        _sessions = sessions;
        _approvals = approvals;
        _loggers = loggers;
        _logger = logger;
        Clock = clock;
        _handles = new AgentHandles(Evicted);

        _runner = new AgentDomainRunner(
            directives,
            prompts,
            logger,
            (domain, workId, scopeId, cancel) => DomainAsync(domain, workId, scopeId, cancel),
            (handle, cancel) => SaveAsync(handle, cancel),
            clock,
            () => _clients.Idle,
            Hold);
    }

    private void Evicted(string key, AgentHandle handle)
    {
        if (!handle.Approval.Current && !handle.Approval.Global && !_handles.TryGetValue(key, out _))
        {
            ((ICollection<KeyValuePair<string, AgentApproval>>)_standing).Remove(new(key, handle.Approval));
        }
    }

    public int CachedHandles => _handles.Count;

    public IDisposable Hold(string workId)
    {
        return _handles.Hold(workId);
    }

    public void Release(string workId, string? sessionKey = null, string? scopeId = null)
    {
        _handles.Release(workId, sessionKey, scopeId);

        if (sessionKey is not null)
        {
            _standing.TryRemove(Key(workId, sessionKey, scopeId), out _);
        }
    }

    public TimeProvider Clock { get; }

    public ModelIdlePolicy Idle => _clients.Idle;

    public async ValueTask<AgentHandle?> MainAsync(GenerationRequest request, CancellationToken token)
    {
        using IDisposable hold = Hold(request.WorkId);
        string key = Key(request.WorkId, request.SessionKey, request.ScopeId);
        AgentHandleVersion version = _handles.Version(request.WorkId);
        _handles.Select(key);

        if (_handles.TryGetValue(key, out AgentHandle? standing) && Fits(standing, request))
        {
            await AlignAsync(standing, request.ModeKey, token);

            return standing;
        }

        JsonElement? state = await _sessions.ReadAsync(
            request.WorkId,
            request.SessionKey,
            request.ScopeId,
            token);

        await _gate.WaitAsync(token);

        try
        {
            if (_handles.TryGetValue(key, out AgentHandle? cached) && Fits(cached, request))
            {
                await AlignAsync(cached, request.ModeKey, token);

                return cached;
            }

            AgentRepairMode repair = request.Turn is GenerationTurn.Message && Switched(cached, request)
                ? AgentRepairMode.Seal
                : AgentRepairMode.Keep;

            return await Task.Run(() => BuildMainAsync(request, state, key, repair, version, token), token);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool Switched(AgentHandle? standing, GenerationRequest request)
    {
        if (standing is null || request.ProviderKey.Length == 0 || request.ModelId.Length == 0)
        {
            return false;
        }

        return standing.Route.ProviderKey != request.ProviderKey
            || standing.Route.ModelId != request.ModelId;
    }

    private async Task<AgentHandle?> BuildMainAsync(
        GenerationRequest request,
        JsonElement? state,
        string key,
        AgentRepairMode repair,
        AgentHandleVersion version,
        CancellationToken token)
    {
        string mode = AgentContext.Known(request.ModeKey);
        int revision = _clients.Revision;

        if (!TryChat(request, out bool asked, out IChatClient? client, out ModelProfile? profile))
        {
            _logger.LogWarning("对话那一档还没有配可用的模型，主 agent 建不出来");

            return null;
        }

        AgentResources resources = new(_logger);
        bool published = false;
        resources.Own(client);

        try
        {
            AgentApproval approval = _standing.GetOrAdd(key, _ => new AgentApproval(_approvals));

            IChatClient wrapped = client.AsBuilder()
                .UseApprovalResponseBinding(_loggers)
                .Use(inner => new AgentGrantChatClient(inner, name => Granted(name, approval)))
                .UseApprovalNotRequiredFunctionBypassing(_loggers)
                .Build();

            resources.Replace(client, wrapped);
            AgentModeProvider modes = resources.Own(_context.Modes(mode));
            DomainSink sink = new();
            AgentDispatch dispatch = new(_domains);

            List<AIContextProvider> providers = [.. _context.Providers(modes, profile, MainName, resources)];

            if (await _skills.ProviderAsync(token) is { } skills)
            {
                if ((object)skills is IDisposable disposable)
                {
                    resources.Own(disposable);
                }

                providers.Add(skills);
            }

            ChatClientAgentOptions options = new()
            {
                Name = MainName,
                UseProvidedChatClientAsIs = true,
                AllowConcurrentInvocation = false,
                ChatHistoryProvider = new InMemoryChatHistoryProvider(),
                AIContextProviders = providers,
                ChatOptions = new ChatOptions
                {
                    Instructions = _directives.Main,
                    Tools = _tools.Main(request.WorkId, this, sink, dispatch)
                }
            };

            AIAgent agent = new ToolApprovalAgent(
                new AgentStampAgent(new ChatClientAgent(wrapped, options, _loggers)),
                new ToolApprovalAgentOptions { AutoApprovalRules = [context => Approving(context, approval)] });

            AgentSession session = await _sessions.OpenAsync(
                agent,
                state,
                request.WorkId,
                request.SessionKey,
                request.ScopeId,
                repair,
                token);

            dispatch.Bind(session, modes);

            AgentHandle handle = new(
                agent,
                session,
                profile,
                modes,
                sink,
                _context.Budget(profile),
                request.WorkId,
                request.SessionKey,
                request.ScopeId)
            {
                Resources = resources,
                Approval = approval,
                Dispatch = dispatch,
                Route = new AgentRoute(
                    asked ? request.ProviderKey : string.Empty,
                    asked ? request.ModelId : string.Empty,
                    revision)
            };

            await AlignAsync(handle, request.ModeKey, token);

            token.ThrowIfCancellationRequested();
            published = _handles.Put(key, handle, version);

            return published ? handle : null;
        }
        finally
        {
            if (!published)
            {
                resources.Dispose();
            }
        }
    }

    public async ValueTask<AgentHandle?> DomainAsync(
        IAgentDomain domain,
        string workId,
        string? scopeId,
        CancellationToken token)
    {
        using IDisposable hold = Hold(workId);
        string? scope = domain.Scope == AgentScope.Volume ? scopeId : null;
        string key = Key(workId, domain.Key, scope);
        AgentHandleVersion version = _handles.Version(workId);

        if (_handles.TryGetValue(key, out AgentHandle? standing) && FreshDomain(standing, domain))
        {
            return standing;
        }

        JsonElement? state = await _sessions.ReadAsync(workId, domain.Key, scope, token);

        await _gate.WaitAsync(token);

        try
        {
            if (_handles.TryGetValue(key, out AgentHandle? cached) && FreshDomain(cached, domain))
            {
                return cached;
            }

            return await Task.Run(() => BuildDomainAsync(domain, workId, scope, state, key, version, token), token);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<AgentHandle?> BuildDomainAsync(
        IAgentDomain domain,
        string workId,
        string? scope,
        JsonElement? state,
        string key,
        AgentHandleVersion version,
        CancellationToken token)
    {
        int revision = _clients.Revision;
        ModelPurpose purpose = Purposed(domain.Lane);

        if (!_clients.TryCreateFor(purpose, out IChatClient? client, out ModelProfile? profile))
        {
            _logger.LogWarning(
                "{Purpose} 那一档还没有配可用的模型，子 agent 建不出来：{DomainKey}",
                purpose,
                domain.Key);

            return null;
        }

        AgentResources resources = new(_logger);
        bool published = false;
        resources.Own(client);

        try
        {
            AgentPrelude prelude = new();
            AgentInjectionProvider injections = new(_tools.Readers(workId), prelude);

            bool viaTool = domain.ResultViaTool && domain.OutputSchema.ValueKind == JsonValueKind.Object;
            DomainSubmission submission = new();

            if (viaTool)
            {
                injections = new AgentInjectionProvider(
                    [.. _tools.Readers(workId), _tools.Submit(domain.OutputSchema, submission)],
                    prelude);
            }

            string instructions = _runner.Instruct(domain);

            ChatClientAgentOptions options = new()
            {
                Name = domain.Key,
                Description = domain.DisplayName,
                UseProvidedChatClientAsIs = true,
                AllowConcurrentInvocation = false,
                ChatHistoryProvider = new InMemoryChatHistoryProvider(new InMemoryChatHistoryProviderOptions
                {
                    StorageInputRequestMessageFilter = messages => messages.Where(message =>
                        message.GetAgentRequestMessageSourceType() != AgentRequestMessageSourceType.ChatHistory
                        && message.GetAgentRequestMessageSourceType()
                            != AgentRequestMessageSourceType.AIContextProvider)
                }),
                AIContextProviders =
                [
                    _context.Compaction(profile, purpose, domain.Key, resources),
                    injections
                ],
                ChatOptions = new ChatOptions
                {
                    Instructions = instructions,
                    Temperature = purpose == ModelPurpose.Structured && profile.Temperature != TemperatureSupport.No
                        ? StructuredTemperature
                        : null,
                    ResponseFormat = !viaTool && domain.OutputSchema.ValueKind == JsonValueKind.Object
                        ? ChatResponseFormat.ForJsonSchema(
                            domain.OutputSchema,
                            domain.Key,
                            domain.DisplayName)
                        : null
                }
            };

            IChatClient wrapped = resources.Replace(client, new AgentPreludeChatClient(client, prelude));
            AIAgent agent = new AgentStampAgent(
                new ChatClientAgent(wrapped, options, _loggers));

            AgentSession session = await _sessions.OpenAsync(
                agent,
                state,
                workId,
                domain.Key,
                scope,
                AgentRepairMode.Keep,
                token);

            AgentHandle handle = new(
                agent,
                session,
                profile,
                null,
                new DomainSink(),
                _context.Budget(profile),
                workId,
                domain.Key,
                scope)
            {
                Resources = resources,
                Injections = injections,
                Submission = submission,
                Route = new AgentRoute(string.Empty, string.Empty, revision),
                PromptRevision = _prompts.Revision,
                Instructions = instructions
            };

            token.ThrowIfCancellationRequested();
            published = _handles.Put(key, handle, version);

            return published ? handle : null;
        }
        finally
        {
            if (!published)
            {
                resources.Dispose();
            }
        }
    }

    public async ValueTask SaveAsync(AgentHandle handle, CancellationToken token)
    {
        handle.Saved = false;

        await _sessions.SaveAsync(
            handle.Agent,
            handle.Session,
            handle.WorkId,
            handle.SessionKey,
            handle.ScopeId,
            token);

        handle.Saved = true;
    }

    internal async ValueTask<GenerationRebuild> RebuildAsync(
        AgentRebuild rebuild,
        string workId,
        string sessionKey,
        string? scopeId,
        IReadOnlyList<GenerationMessage> messages,
        CancellationToken token)
    {
        using IDisposable hold = Hold(workId);
        IAgentDomain? domain = _domains.Find(sessionKey);

        AgentHandle? handle = domain is null
            ? await MainAsync(
                new GenerationRequest(workId, sessionKey, new GenerationTurn.Resume())
                {
                    ScopeId = scopeId,
                    ModeKey = GenerationModes.Keep
                },
                token)
            : await DomainAsync(domain, workId, scopeId, token);

        if (handle is null)
        {
            _logger.LogWarning("这一档没有可用的模型，会话重建做不了：{SessionKey}", sessionKey);

            return GenerationRebuild.Failed;
        }

        bool saved = handle.Saved;
        handle.Saved = false;

        GenerationRebuild result = await _sessions.RebuildAsync(
            handle.Agent,
            handle.Session,
            rebuild,
            messages,
            workId,
            sessionKey,
            scopeId,
            token);

        handle.Saved = saved || result.State is GenerationRebuildState.Rebuilt or GenerationRebuildState.Mended;

        return result;
    }

    internal async ValueTask<GenerationRebuild> MendAsync(
        AgentRebuild rebuild,
        string workId,
        string sessionKey,
        string? scopeId,
        IReadOnlyList<GenerationGap> gaps,
        CancellationToken token)
    {
        using IDisposable hold = Hold(workId);
        IAgentDomain? domain = _domains.Find(sessionKey);

        AgentHandle? handle = domain is null
            ? await MainAsync(
                new GenerationRequest(workId, sessionKey, new GenerationTurn.Resume())
                {
                    ScopeId = scopeId,
                    ModeKey = GenerationModes.Keep
                },
                token)
            : await DomainAsync(domain, workId, scopeId, token);

        if (handle is null)
        {
            _logger.LogWarning("这一档没有可用的模型，历史补不了：{SessionKey}", sessionKey);

            return GenerationRebuild.Failed;
        }

        bool saved = handle.Saved;
        handle.Saved = false;

        GenerationRebuild result = await _sessions.MendAsync(
            handle.Agent,
            handle.Session,
            rebuild,
            gaps,
            workId,
            sessionKey,
            scopeId,
            token);

        handle.Saved = saved || result.State is GenerationRebuildState.Rebuilt or GenerationRebuildState.Mended;

        return result;
    }

    public async ValueTask ClearAsync(string workId, CancellationToken token)
    {
        _handles.Forget(workId);

        foreach (string key in _standing.Keys)
        {
            if (key.StartsWith(workId + "|", StringComparison.Ordinal))
            {
                _standing.TryRemove(key, out _);
            }
        }

        await _sessions.DropAllAsync(workId, token);
    }

    public async ValueTask RememberAsync(GenerationRequest request, CancellationToken token)
    {
        using IDisposable hold = Hold(request.WorkId);

        if (!AgentContext.Asked(request.ModeKey))
        {
            return;
        }

        if (await MainAsync(request, token) is { } handle)
        {
            await SaveAsync(handle, token);
        }
    }

    public async ValueTask<bool> RemoveAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        string messageId,
        bool includeReply,
        CancellationToken token)
    {
        using IDisposable hold = Hold(workId);

        if (_domains.Find(sessionKey) is not null)
        {
            return false;
        }

        AgentHandle? handle = await MainAsync(
            new GenerationRequest(workId, sessionKey, new GenerationTurn.Resume())
            {
                ScopeId = scopeId,
                ModeKey = GenerationModes.Keep
            },
            token);

        if (handle is null)
        {
            return false;
        }

        bool saved = handle.Saved;
        handle.Saved = false;

        bool removed = await _sessions.RemoveAsync(
            handle.Agent,
            handle.Session,
            workId,
            sessionKey,
            scopeId,
            messageId,
            includeReply,
            token);

        handle.Saved = saved || removed;

        return removed;
    }

    public async ValueTask<GenerationHistory> HistoryAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        using IDisposable hold = Hold(workId);
        IAgentDomain? domain = _domains.Find(sessionKey);
        string? scope = domain is { Scope: not AgentScope.Volume } ? null : scopeId;
        string key = Key(workId, sessionKey, scope);

        if (domain is null)
        {
            _handles.Select(key);
        }

        if (_handles.TryGetValue(key, out AgentHandle? handle)
            && (domain is null ? Current(handle) : FreshDomain(handle, domain)))
        {
            return await Task.Run(async () => new GenerationHistory(true, _sessions.History(handle.Session))
            {
                ModeKey = await ModeAsync(handle, token)
            }, token);
        }

        if (!_clients.CanCreateFor(domain is null ? ModelPurpose.Chat : Purposed(domain.Lane)))
        {
            return GenerationHistory.Unavailable;
        }

        return await Task.Run(async () =>
        {
            JsonElement? state = await _sessions.ReadAsync(workId, sessionKey, scope, token);
            AgentSession session = await _sessions.OpenDetachedAsync(state, workId, sessionKey, scope, token);
            using AgentModeProvider? modes = domain is null ? _context.Modes(GenerationModes.Keep) : null;

            return new GenerationHistory(true, _sessions.History(session))
            {
                ModeKey = modes is not null
                    ? await modes.GetModeAsync(session, token)
                    : GenerationModes.Keep
            };
        }, token);
    }

    public void Forget()
    {
        _handles.Forget();
        _standing.Clear();
    }

    public async Task CloseAsync(CancellationToken token)
    {
        await _handles.CloseAsync(token).ConfigureAwait(false);
        _standing.Clear();
    }

    public void Dispose()
    {
        _handles.Dispose();
        _standing.Clear();
    }

    public ValueTask<AgentDomainRun?> RunAsync(
        IAgentDomain domain,
        AgentDomainCall call,
        AgentInjection injection,
        CancellationToken token,
        Action<DomainBeat>? beating = null)
    {
        return _runner.RunAsync(domain, call, injection, token, beating);
    }

    public ValueTask ForgetAsync(
        IAgentDomain domain,
        AgentDomainCall call,
        int rounds,
        CancellationToken token)
    {
        return _runner.ForgetAsync(domain, call, rounds, token);
    }

    public ValueTask DiscardAsync(
        IAgentDomain domain,
        AgentDomainCall call,
        int rounds,
        CancellationToken token)
    {
        return _runner.DiscardAsync(domain, call, rounds, token);
    }

    public ValueTask<AgentDomainRun?> RunDomainAsync(
        IAgentDomain domain,
        AgentDomainCall call,
        AgentInjection injection,
        CancellationToken token)
    {
        return _runner.RunAsync(domain, call, injection, token);
    }

    private static ModelPurpose Purposed(AgentLane lane)
    {
        return lane == AgentLane.Polish ? ModelPurpose.Polish : ModelPurpose.Structured;
    }

    private bool TryChat(
        GenerationRequest request,
        out bool asked,
        [NotNullWhen(true)] out IChatClient? client,
        [NotNullWhen(true)] out ModelProfile? profile)
    {
        asked = false;

        if (request.ProviderKey.Length > 0 && request.ModelId.Length > 0)
        {
            ModelReference reference = new()
            {
                ProviderKey = request.ProviderKey,
                ModelId = request.ModelId
            };

            if (_clients.TryCreatePicked(ModelPurpose.Chat, reference, out client, out profile))
            {
                asked = true;

                return true;
            }

            _logger.LogWarning("会话上选的模型建不出客户端，改用对话那一档的分配：{Model}", request.ModelId);
        }

        return _clients.TryCreateFor(ModelPurpose.Chat, out client, out profile);
    }

    private async ValueTask AlignAsync(AgentHandle handle, string modeKey, CancellationToken token)
    {
        if (handle.Modes is null || !AgentContext.Asked(modeKey))
        {
            return;
        }

        handle.Saved = false;

        await handle.Modes.SetModeAsync(handle.Session, modeKey, token);
    }

    public static async ValueTask<string> ModeAsync(AgentHandle handle, CancellationToken token)
    {
        return handle.Modes is null
            ? GenerationModes.Keep
            : await handle.Modes.GetModeAsync(handle.Session, token);
    }

    private bool Fits(AgentHandle handle, GenerationRequest request)
    {
        if (!Current(handle))
        {
            return false;
        }

        if (request.ProviderKey.Length == 0 || request.ModelId.Length == 0)
        {
            return true;
        }

        return handle.Route.ProviderKey == request.ProviderKey && handle.Route.ModelId == request.ModelId;
    }

    private bool Current(AgentHandle handle)
    {
        return handle.Route.Revision == _clients.Revision;
    }

    private bool FreshDomain(AgentHandle handle, IAgentDomain domain)
    {
        return Current(handle)
            && handle.PromptRevision == _prompts.Revision
            && string.Equals(handle.Instructions, _runner.Instruct(domain), StringComparison.Ordinal);
    }

    private ValueTask<bool> Approving(ToolAutoApprovalRuleContext context, AgentApproval approval)
    {
        string name = context.FunctionCallContent.Name;

        return ValueTask.FromResult(_tools.ReadOnly(name) || Granted(name, approval));
    }

    private bool Granted(string name, AgentApproval approval)
    {
        return _approvals.Permanent
            || approval.Allows(name == ComposeFunction.ToolName || _domains.Find(name) is not null);
    }

    private static string Key(string workId, string sessionKey, string? scopeId)
    {
        return string.Concat(workId, "|", sessionKey, "|", scopeId ?? string.Empty);
    }
}
