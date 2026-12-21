using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.RateLimiting;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Secrets;

namespace TY.Modules.Assistant.Models;

public sealed class ModelClientFactory : IChatClientFactory, IEmbeddingFactory, IImageFactory, IRerankFactory
{
    public const int MaxToolIterations = 20;

    private readonly ModelsOptionsStore _options;

    private readonly ModelResolver _resolver;

    private readonly ModelSources _sources;

    private readonly ModelUsageStore _usage;

    private readonly ModelLearningStore _learning;

    private readonly IHttpAccess _http;

    private readonly ISecretProtector _protector;

    private readonly ModelFailover _failover;

    private readonly ILoggerFactory _loggers;

    private readonly ILogger<ModelClientFactory> _logger;

    private readonly TimeProvider _clock;

    private readonly ToolProbes _probes = new();

    private readonly ModelConcurrency _concurrency = new();

    public ModelClientFactory(
        ModelsOptionsStore options,
        ModelResolver resolver,
        ModelSources sources,
        ModelUsageStore usage,
        ModelLearningStore learning,
        IHttpAccess http,
        ISecretProtector protector,
        ModelFailover failover,
        ILoggerFactory loggers,
        ILogger<ModelClientFactory> logger,
        TimeProvider clock)
    {
        _options = options;
        _resolver = resolver;
        _sources = sources;
        _usage = usage;
        _learning = learning;
        _http = http;
        _protector = protector;
        _failover = failover;
        _loggers = loggers;
        _logger = logger;
        _clock = clock;

        _options.Changed += _failover.Reset;
    }

    public Task DrainAsync(CancellationToken token) => _probes.DrainAsync(token);

    public int Revision => _options.Revision;

    public ModelIdlePolicy Idle => ModelIdlePolicy.Default;

    public bool TryCreate(
        ModelReference reference,
        [NotNullWhen(true)] out IChatClient? client,
        [NotNullWhen(true)] out ModelProfile? profile)
    {
        client = null;
        profile = null;

        _learning.Refresh();

        if (!TryResolve(reference, ModelKind.Chat, out Resolved? resolved))
        {
            return false;
        }

        ModelEndpoint endpoint = resolved.Endpoint;

        IChatClientSource? source = Source(endpoint.ProtocolKey);

        if (source is null)
        {
            _logger.LogWarning("协议没有实现，建不出客户端：{Protocol}", endpoint.ProtocolKey);

            return false;
        }

        profile = resolved.Profile;

        ModelLearningScope scope = ModelLearningScope.Create(
            endpoint.ProviderKey,
            endpoint.ModelId,
            endpoint.ProtocolKey,
            endpoint.BaseUrl,
            endpoint.ChatPath,
            endpoint.Reasoning.Dialect);
        ModelLearningRow learned = _learning.Find(scope);

        if (learned.ReasoningRejected)
        {
            endpoint.Reasoning.Suppress();
        }

        bool nativeReasoning = endpoint.ProtocolKey is ModelProtocols.Anthropic or ModelProtocols.Gemini;

        if (nativeReasoning && endpoint.Reasoning.Wants && endpoint.Reasoning.Dialect is null)
        {
            _logger.LogWarning(
                "无法确定模型的原生思考参数形状，本次不发送思考参数：{Provider} {Model}",
                endpoint.ProviderKey,
                endpoint.ModelId);
        }

        using Creation creation = new(_logger);
        IChatClient origin = creation.Hold(CreateChat(source, endpoint));

        if (endpoint.ProtocolKey == ModelProtocols.Responses && Source(ModelProtocols.OpenAI) is { } chatSource)
        {
            ModelEndpoint chatEndpoint = endpoint with { ProtocolKey = ModelProtocols.OpenAI };

            origin = creation.Wrap(origin, new ResponsesFallbackChatClient(
                origin,
                () => CreateChat(chatSource, chatEndpoint),
                _learning,
                ModelLearningScope.Legacy(endpoint.ProviderKey, endpoint.ModelId),
                _logger));
        }

        IChatClient inner = new HollowContentChatClient(
            new InlineReasoningChatClient(
                new ReasoningFallbackChatClient(
                    origin,
                    endpoint.Reasoning,
                    nativeReasoning),
                !nativeReasoning));

        creation.Wrap(origin, inner);
        ChatOptions defaults = resolved.Tuning.ToOptions(resolved.Profile);

        IChatClient watched = new ModelIdleChatClient(
            inner,
            () => Idle,
            _clock,
            _loggers.CreateLogger<ModelIdleChatClient>());

        creation.Wrap(inner, watched);
        IChatClient limited = creation.Wrap(watched, Limited(watched, resolved));
        IChatClient routed = creation.Wrap(limited, new ToolEmulationChatClient(
            limited,
            _learning,
            scope,
            _probes,
            ModelProviders.KindOf(resolved.Provider.Key, resolved.Provider.Kind) != EndpointKind.Official,
            _loggers.CreateLogger<ToolEmulationChatClient>()));

        client = new ChatClientBuilder(routed)
            .Use(next => new LearningChatClient(
                next,
                _learning,
                scope,
                endpoint.Reasoning))
            .UseFunctionInvocation(_loggers, invoking =>
            {
                invoking.AllowConcurrentInvocation = false;
                invoking.MaximumIterationsPerRequest = MaxToolIterations;
                invoking.FunctionInvoker = ModelFailover.InvokeToolAsync;
            })
            .Use(next => new UsageChatClient(next, _usage, endpoint.ProviderKey, endpoint.ModelId))
            .ConfigureOptions(options =>
            {
                options.ModelId ??= endpoint.ModelId;

                ModelTuning.Fill(options, defaults);
            })
            .Build();

        creation.Transfer();

        return true;
    }

    private IChatClient CreateChat(IChatClientSource source, ModelEndpoint endpoint)
    {
        HttpClient http = _http.CreateStreaming();

        try
        {
            return new OwnedChat(source.CreateChat(endpoint, http), http);
        }
        catch
        {
            http.Dispose();
            throw;
        }
    }

    private sealed class OwnedChat(IChatClient inner, HttpClient http) : DelegatingChatClient(inner)
    {
        protected override void Dispose(bool disposing)
        {
            try
            {
                base.Dispose(disposing);
            }
            finally
            {
                if (disposing)
                {
                    http.Dispose();
                }
            }
        }
    }

    private sealed class OwnedEmbedding(IEmbeddingGenerator<string, Embedding<float>> inner, HttpClient http)
        : DelegatingEmbeddingGenerator<string, Embedding<float>>(inner)
    {
        protected override void Dispose(bool disposing)
        {
            try
            {
                base.Dispose(disposing);
            }
            finally
            {
                if (disposing)
                {
                    http.Dispose();
                }
            }
        }
    }

    private IChatClient Limited(IChatClient inner, Resolved resolved)
    {
        int permits = resolved.Provider.ConcurrencyLimit;
        ModelEndpoint endpoint = resolved.Endpoint;

        return permits >= ModelsOptions.MinimumConcurrency
            ? _concurrency.Wrap(inner, endpoint.ProviderKey, endpoint.BaseUrl, permits)
            : inner;
    }

    public bool TryCreateFor(
        ModelPurpose purpose,
        [NotNullWhen(true)] out IChatClient? client,
        [NotNullWhen(true)] out ModelProfile? profile)
    {
        client = null;
        profile = null;

        if (ModelPurposes.KindOf(purpose) != ModelKind.Chat)
        {
            _logger.LogWarning("这一档用途不出对话客户端：{Purpose}", purpose);

            return false;
        }

        ModelAssignment assignment = _options.Current.EffectiveAssignment(purpose);

        using Creation creation = new(_logger);
        TryCreateChecked(
            purpose,
            assignment.Primary,
            out IChatClient? primary,
            out ModelProfile? primaryProfile);

        if (primary is not null)
        {
            creation.Hold(primary);
        }

        TryCreateChecked(
            purpose,
            assignment.Fallback,
            out IChatClient? fallback,
            out ModelProfile? fallbackProfile);

        if (fallback is not null)
        {
            creation.Hold(fallback);
        }

        if ((primaryProfile ?? fallbackProfile) is not { } chosen)
        {
            return false;
        }

        if (primary is null)
        {
            _logger.LogWarning("首选模型建不出客户端，这一档只剩备选：{Purpose}", purpose);
        }

        profile = chosen;
        client = new PurposeFailoverChatClient(
            purpose,
            primary,
            fallback,
            _failover,
            primary is null ? string.Empty : assignment.Primary.ProviderKey,
            fallback is null ? string.Empty : assignment.Fallback.ProviderKey);
        creation.Transfer();

        return true;
    }

    public bool TryCreatePicked(
        ModelPurpose purpose,
        ModelReference reference,
        [NotNullWhen(true)] out IChatClient? client,
        [NotNullWhen(true)] out ModelProfile? profile)
    {
        if (!TryCreate(reference, out client, out profile))
        {
            return false;
        }

        using Creation creation = new(_logger);
        creation.Hold(client);
        IChatClient? fallback = null;
        ModelAssignment assignment = _options.Current.EffectiveAssignment(purpose);

        if (!assignment.Fallback.Matches(reference)
            && TryCreateChecked(purpose, assignment.Fallback, out IChatClient? spare, out _))
        {
            fallback = creation.Hold(spare);
        }

        client = new PurposeFailoverChatClient(
            purpose,
            client,
            fallback,
            _failover,
            reference.ProviderKey,
            fallback is null ? string.Empty : assignment.Fallback.ProviderKey);
        creation.Transfer();

        return true;
    }

    public bool CanCreateFor(ModelPurpose purpose)
    {
        if (ModelPurposes.KindOf(purpose) != ModelKind.Chat)
        {
            return false;
        }

        ModelAssignment assignment = _options.Current.EffectiveAssignment(purpose);

        return CanCreate(assignment.Primary) || CanCreate(assignment.Fallback);

        bool CanCreate(ModelReference reference)
        {
            return TryResolve(reference, ModelKind.Chat, out Resolved? resolved)
                && Source(resolved.Endpoint.ProtocolKey) is not null
                && (purpose != ModelPurpose.Structured || resolved.Profile.Structured);
        }
    }

    public bool TryProfileFor(ModelPurpose purpose, [NotNullWhen(true)] out ModelProfile? profile)
    {
        profile = null;

        if (ModelPurposes.KindOf(purpose) != ModelKind.Chat)
        {
            return false;
        }

        ModelAssignment assignment = _options.Current.EffectiveAssignment(purpose);

        if (TryResolve(assignment.Primary, ModelKind.Chat, out Resolved? primary))
        {
            profile = primary.Profile;

            return true;
        }

        if (!assignment.Fallback.IsSet || !TryResolve(assignment.Fallback, ModelKind.Chat, out Resolved? fallback))
        {
            return false;
        }

        profile = fallback.Profile;

        return true;
    }

    private bool TryCreateChecked(
        ModelPurpose purpose,
        ModelReference reference,
        [NotNullWhen(true)] out IChatClient? client,
        [NotNullWhen(true)] out ModelProfile? profile)
    {
        if (!TryCreate(reference, out client, out profile))
        {
            return false;
        }

        if (purpose != ModelPurpose.Structured || profile.Structured)
        {
            return true;
        }

        _logger.LogWarning(
            "这个模型不支持结构化输出，不能挂到{Purpose}那一档：{Model}",
            ModelPurposes.Describe(purpose),
            profile.Id);

        client.Dispose();
        client = null;
        profile = null;

        return false;
    }

    public bool TryCreateEmbedding(
        ModelReference reference,
        [NotNullWhen(true)] out IEmbeddingGenerator<string, Embedding<float>>? generator)
    {
        generator = null;

        if (!TryResolve(reference, ModelKind.Embedding, out Resolved? resolved))
        {
            return false;
        }

        ModelEndpoint endpoint = resolved.Endpoint;

        IEmbeddingSource? source = _sources.Embeddings
            .FirstOrDefault(candidate => candidate.ProtocolKey == endpoint.ProtocolKey);

        if (source is null)
        {
            _logger.LogWarning("协议不出嵌入向量，建不出嵌入客户端：{Protocol}", endpoint.ProtocolKey);

            return false;
        }

        HttpClient http = _http.Create();

        try
        {
            generator = new OwnedEmbedding(source.CreateEmbedding(endpoint, http), http);
        }
        catch
        {
            http.Dispose();
            throw;
        }

        return true;
    }

    public bool TryCreateEmbeddingFor(
        [NotNullWhen(true)] out IEmbeddingGenerator<string, Embedding<float>>? generator)
    {
        generator = null;

        if (Assignment(ModelPurpose.Embedding) is not { } assignment)
        {
            return false;
        }

        bool hasPrimary = TryCreateEmbedding(
            assignment.Primary,
            out IEmbeddingGenerator<string, Embedding<float>>? primary);

        bool hasFallback = TryCreateEmbedding(
            assignment.Fallback,
            out IEmbeddingGenerator<string, Embedding<float>>? fallback);

        if (!hasPrimary && !hasFallback)
        {
            return false;
        }

        if (!hasPrimary)
        {
            _logger.LogWarning("首选嵌入模型建不出客户端，这一档只剩备选");
        }

        generator = new FailoverEmbeddingGenerator(primary, fallback, _failover);

        return true;
    }

    public bool TryCreateImage(ModelReference reference, [NotNullWhen(true)] out IImageClient? client)
    {
        client = null;

        if (!TryResolve(reference, ModelKind.Image, out Resolved? resolved))
        {
            return false;
        }

        ModelEndpoint endpoint = resolved.Endpoint;

        IImageSource? source = _sources.Images
            .FirstOrDefault(candidate => candidate.ProtocolKey == endpoint.ProtocolKey);

        if (source is null)
        {
            _logger.LogWarning("协议不出图像，建不出绘图客户端：{Protocol}", endpoint.ProtocolKey);

            return false;
        }

        client = new ModelIdleImageClient(
            source.CreateImage(endpoint, _http.CreateStreaming()),
            () => Idle,
            _clock);

        return true;
    }

    public bool TryCreateImageFor([NotNullWhen(true)] out IImageClient? client)
    {
        client = null;

        if (Assignment(ModelPurpose.Image) is not { } assignment)
        {
            return false;
        }

        bool hasPrimary = TryCreateImage(assignment.Primary, out IImageClient? primary);
        bool hasFallback = TryCreateImage(assignment.Fallback, out IImageClient? fallback);

        if (!hasPrimary && !hasFallback)
        {
            return false;
        }

        if (!hasPrimary)
        {
            _logger.LogWarning("首选绘图模型建不出客户端，这一档只剩备选");
        }

        client = new FailoverImageClient(primary, fallback, _failover);

        return true;
    }

    public bool TryCreateRerank(ModelReference reference, [NotNullWhen(true)] out IRerankClient? client)
    {
        client = null;

        if (!TryResolve(reference, ModelKind.Rerank, out Resolved? resolved))
        {
            return false;
        }

        ModelEndpoint endpoint = resolved.Endpoint;

        IRerankSource? source = _sources.Reranks
            .FirstOrDefault(candidate => candidate.ProtocolKey == endpoint.ProtocolKey);

        if (source is null)
        {
            _logger.LogWarning("协议不出重排序，建不出重排序客户端：{Protocol}", endpoint.ProtocolKey);

            return false;
        }

        client = source.CreateRerank(endpoint, _http.Create());

        return true;
    }

    public bool TryCreateRerankFor([NotNullWhen(true)] out IRerankClient? client)
    {
        client = null;

        if (Assignment(ModelPurpose.Rerank) is not { } assignment)
        {
            return false;
        }

        bool hasPrimary = TryCreateRerank(assignment.Primary, out IRerankClient? primary);
        bool hasFallback = TryCreateRerank(assignment.Fallback, out IRerankClient? fallback);

        if (!hasPrimary && !hasFallback)
        {
            return false;
        }

        if (!hasPrimary)
        {
            _logger.LogWarning("首选重排序模型建不出客户端，这一档只剩备选");
        }

        client = new FailoverRerankClient(primary, fallback, _failover);

        return true;
    }

    public bool TryBuildEndpoint(
        string providerKey,
        string modelId,
        [NotNullWhen(true)] out ModelEndpoint? endpoint)
    {
        endpoint = null;

        ProviderRow? provider = _options.Current.Providers
            .FirstOrDefault(row => row.Key == providerKey);

        if (provider is null || !provider.IsEnabled)
        {
            return false;
        }

        ModelRow? row = Find(providerKey, modelId);

        if (row is null || !row.IsEnabled || row.IsRetired)
        {
            return false;
        }

        string protocolKey = ResolveChatProtocol(provider, row);

        return TryCompose(
            provider,
            row,
            modelId,
            protocolKey,
            _resolver.Resolve(row, protocolKey),
            _options.Current.EffectiveTuning(provider.Key, modelId),
            out endpoint);
    }

    private string ResolveChatProtocol(ProviderRow provider, ModelRow? model)
    {
        string native = model is { Kind: ModelKind.Chat }
            ? _resolver.NativeProtocol(model.Id)
            : string.Empty;

        return ModelProtocols.Resolve(
            provider.ProtocolKey,
            model?.ProtocolKey ?? string.Empty,
            native,
            model?.Id ?? string.Empty);
    }

    private bool TryResolve(
        ModelReference reference,
        ModelKind kind,
        [NotNullWhen(true)] out Resolved? resolved)
    {
        resolved = null;

        if (!reference.IsSet)
        {
            return false;
        }

        ModelRow? row = _options.Current.Models.FirstOrDefault(candidate =>
            candidate.ProviderKey == reference.ProviderKey
            && candidate.Id == reference.ModelId
            && candidate.IsEnabled
            && !candidate.IsRetired
            && candidate.Kind == kind);

        if (row is null)
        {
            _logger.LogWarning("模型不在已启用清单里：{Provider}", reference.ProviderKey);

            return false;
        }

        ProviderRow? provider = _options.Current.Providers
            .FirstOrDefault(candidate => candidate.Key == row.ProviderKey);

        if (provider is null || !provider.IsEnabled)
        {
            _logger.LogWarning("端点没有启用：{Provider}", row.ProviderKey);

            return false;
        }

        ModelTuning tuning = _options.Current.EffectiveTuning(provider.Key, row.Id);

        string protocolKey = ResolveChatProtocol(provider, row);

        if (protocolKey == ModelProtocols.Responses
            && kind == ModelKind.Chat
            && _learning.Find(provider.Key, row.Id).ResponsesRejected)
        {
            protocolKey = ModelProtocols.OpenAI;
        }

        ModelProfile profile = Capped(_resolver.Resolve(row, protocolKey), tuning);

        if (!TryCompose(provider, row, row.Id, protocolKey, profile, tuning, out ModelEndpoint? endpoint))
        {
            return false;
        }

        resolved = new Resolved(endpoint, provider, profile, tuning);

        return true;
    }

    private static ModelProfile Capped(ModelProfile profile, ModelTuning tuning)
    {
        if (tuning.ContextTier is not { } tier || tier >= profile.Context)
        {
            return profile;
        }

        return profile with { Context = tier };
    }

    private bool TryCompose(
        ProviderRow provider,
        ModelRow? model,
        string modelId,
        string protocolKey,
        ModelProfile? profile,
        ModelTuning tuning,
        [NotNullWhen(true)] out ModelEndpoint? endpoint)
    {
        endpoint = null;

        string configured = provider.BaseUrl.Length > 0
            ? provider.BaseUrl
            : ModelProviders.Find(provider.Key)?.BaseUrl ?? string.Empty;

        if (configured.Length == 0)
        {
            _logger.LogWarning("端点没有地址：{Provider}", provider.Key);

            return false;
        }

        string baseUrl = ModelProtocols.IsReal(provider.ProtocolKey)
            ? configured
            : ModelProtocols.BaseFor(protocolKey, configured);
        string chatPath = provider.ChatPath ?? string.Empty;
        IReadOnlyList<ProtocolHeader> headers = provider.Headers ?? [];

        ModelProtocol? protocol = ModelProtocols.Find(protocolKey);

        if (!ModelProtocols.IsHttpAddress(baseUrl)
            || protocol is null
            || !ModelProtocols.IsHttpAddress(protocol.ChatUrl(baseUrl, chatPath, modelId))
            || !EndpointHeaders.IsValid(protocol.Headers)
            || !EndpointHeaders.IsValid(headers))
        {
            _logger.LogWarning("端点地址或请求项无效，客户端未创建：{Provider}", provider.Key);

            return false;
        }

        if (!_protector.TryUnprotect(provider.KeyCipher, out string key))
        {
            return false;
        }

        if (!EndpointHeaders.IsValidValue(key))
        {
            _logger.LogWarning("端点密钥格式无效，客户端未创建：{Provider}", provider.Key);

            return false;
        }

        ReasoningSpec reasoning = model is null || profile is null
            ? ReasoningSpec.Silent
            : tuning.ToReasoning(profile);

        endpoint = new ModelEndpoint(
            provider.Key,
            protocolKey,
            baseUrl.Trim().TrimEnd('/'),
            key,
            modelId)
        {
            ChatPath = chatPath,
            MaxOutput = model?.MaxOutput ?? ModelsOptions.MinimumOutput,
            Reasoning = reasoning,
            Fast = tuning.Fast == true && profile?.SupportsFast == true,
            Cache = profile?.Cache ?? CacheDialect.None,
            Headers = [.. headers]
        };

        return true;
    }

    private ModelAssignment? Assignment(ModelPurpose purpose)
    {
        return _options.Current.Assignments.FirstOrDefault(row => row.Purpose == purpose);
    }

    private ModelRow? Find(string providerKey, string modelId)
    {
        return _options.Current.Models.FirstOrDefault(row =>
            row.ProviderKey == providerKey && row.Id == modelId);
    }

    private IChatClientSource? Source(string protocolKey)
    {
        return _sources.Chats.FirstOrDefault(source => source.ProtocolKey == protocolKey);
    }

    private sealed class Creation(ILogger logger) : IDisposable
    {
        private readonly List<IChatClient> _owned = [];

        public IChatClient Hold(IChatClient client)
        {
            _owned.Add(client);

            return client;
        }

        public IChatClient Wrap(IChatClient before, IChatClient after)
        {
            _owned[_owned.IndexOf(before)] = after;

            return after;
        }

        public void Transfer()
        {
            _owned.Clear();
        }

        public void Dispose()
        {
            foreach (IChatClient client in _owned)
            {
                try
                {
                    client.Dispose();
                }
                catch (Exception failure)
                {
                    logger.LogWarning(failure, "模型管线构建失败后的资源释放异常");
                }
            }

            _owned.Clear();
        }
    }

    private sealed record Resolved(
        ModelEndpoint Endpoint,
        ProviderRow Provider,
        ModelProfile Profile,
        ModelTuning Tuning);
}
