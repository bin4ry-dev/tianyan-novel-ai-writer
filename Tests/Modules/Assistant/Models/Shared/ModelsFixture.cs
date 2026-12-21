using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Secrets;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI.Dialogs;

namespace TY.Tests.Modules.Assistant.Models;

public sealed class RecordingHttpAccess : IHttpAccess
{
    public List<HttpRequestMessage> Requests { get; } = [];

    public List<string> Bodies { get; } = [];

    public int Disposed { get; private set; }

    public int PlainCreated { get; private set; }

    public int StreamingCreated { get; private set; }

    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    public string Body { get; set; } = "{\"data\":[]}";

    public Queue<(HttpStatusCode Status, string Body)> Responses { get; } = [];

    public bool Throws { get; set; }

    public Exception? Failure { get; set; }

    public TaskCompletionSource? Gate { get; set; }

    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public HttpClient Create()
    {
        PlainCreated++;

        return new HttpClient(new Handler(this));
    }

    public HttpClient CreateStreaming()
    {
        StreamingCreated++;

        return new HttpClient(new Handler(this))
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    public HttpClient CreateNonRedirecting()
    {
        PlainCreated++;

        return new HttpClient(new Handler(this));
    }

    public HttpClient CreateTrusted()
    {
        TrustedCreated++;

        return new HttpClient(new Handler(this));
    }

    public int TrustedCreated { get; private set; }

    private sealed class Handler : HttpMessageHandler
    {
        private readonly RecordingHttpAccess _access;

        public Handler(RecordingHttpAccess access)
        {
            _access = access;
        }

        private bool _disposed;

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                _access.Disposed++;
            }

            base.Dispose(disposing);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            _access.Requests.Add(request);
            _access.Entered.TrySetResult();

            if (request.Content is not null)
            {
                _access.Bodies.Add(await request.Content.ReadAsStringAsync(token));
            }

            if (_access.Gate is not null)
            {
                await _access.Gate.Task.WaitAsync(token);
            }

            token.ThrowIfCancellationRequested();

            if (_access.Failure is { } failure)
            {
                throw failure;
            }

            if (_access.Throws)
            {
                throw new HttpRequestException("测试用连接失败");
            }

            (HttpStatusCode status, string body) = _access.Responses.Count > 0
                ? _access.Responses.Dequeue()
                : (_access.Status, _access.Body);

            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }
    }
}

public sealed class ModelsFixture : IDisposable
{
    public const string KnownKey = "sk-test-4f7a1c9e-secret";

    public const string CustomKey = ModelProviders.CustomPrefix + "0001";

    public ModelsFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "天衍模型测试-" + Guid.NewGuid().ToString("N"));

        Paths = new StoragePathHelper(Root, true);
        Store = new JsonStore();
        Options = new ModelsOptionsStore(Paths, Store);
        Catalog = new ModelCatalog(new RecordingLogger<ModelCatalog>());
        Resolver = new ModelResolver(Catalog);
        Http = new RecordingHttpAccess();
        ProtectorLog = new RecordingLogger<SecretProtector>();
        Protector = new SecretProtector(ProtectorLog);
        Clock = new FixedClock();
        DiscoveryLog = new RecordingLogger<ModelDiscovery>();
        ProbeLog = new RecordingLogger<ModelProbe>();
        Discovery = new ModelDiscovery(Options, Resolver, Http, Protector, Clock, DiscoveryLog);
        Probe = new ModelProbe(Http, ProbeLog);
        FailoverLog = new RecordingLogger<ModelFailover>();
        Failover = new ModelFailover(Clock, Notifier, FailoverLog)
        {
            RetryDelay = TimeSpan.Zero
        };
    }

    public RecordingInput Input { get; } = new();

    public RecordingConfirm Confirm { get; } = new();

    public string Root { get; }

    public StoragePathHelper Paths { get; }

    public JsonStore Store { get; }

    public ModelsOptionsStore Options { get; }

    public ModelCatalog Catalog { get; }

    public ModelResolver Resolver { get; }

    public RecordingHttpAccess Http { get; }

    public RecordingLogger<SecretProtector> ProtectorLog { get; }

    public SecretProtector Protector { get; }

    public FixedClock Clock { get; }

    public RecordingLogger<ModelDiscovery> DiscoveryLog { get; }

    public RecordingLogger<ModelProbe> ProbeLog { get; }

    public ModelDiscovery Discovery { get; }

    public ModelProbe Probe { get; }

    public RecordingNotifier Notifier { get; } = new();

    public RecordingLogger<ModelFailover> FailoverLog { get; }

    public ModelFailover Failover { get; }

    public ModelUsageStore Usage => _usage ??= new ModelUsageStore(
        Paths,
        Clock,
        new RecordingLogger<ModelUsageStore>());

    public ModelLearningStore Learning => _learning ??= new ModelLearningStore(Paths, Store, LearningLog);

    public RecordingLogger<ModelLearningStore> LearningLog { get; } = new();

    private ModelUsageStore? _usage;

    private ModelLearningStore? _learning;

    public ModelsSession Session(ModelsOptionsStore? store = null)
    {
        return new ModelsSession(store ?? Options, Catalog, Resolver, Discovery, Probe, Protector);
    }

    public async Task<ProviderRow> EnableProviderAsync(
        string key,
        string modelId,
        string protocolKey = ModelProtocols.OpenAI,
        string baseUrl = "",
        ModelKind kind = ModelKind.Chat,
        ModelTuning? tuning = null)
    {
        Protector.TryProtect(KnownKey, out string cipher);

        ProviderRow provider = new()
        {
            Key = key,
            ProtocolKey = protocolKey,
            BaseUrl = baseUrl,
            KeyCipher = cipher,
            IsEnabled = true
        };

        ModelsOptions options = new()
        {
            Providers = [provider],
            Models = modelId.Length == 0
                ? []
                :
                [
                    new ModelRow
                    {
                        ProviderKey = key,
                        Id = modelId,
                        Kind = kind,
                        IsEnabled = true,
                        Context = 200_000,
                        MaxOutput = 8_192,
                        Tuning = tuning
                    }
                ]
        };

        await Options.SaveAsync(options);

        return provider;
    }

    public void Dispose()
    {
        if ((object?)_usage is IDisposable usage)
        {
            usage.Dispose();
        }

        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, true);
        }

        GC.SuppressFinalize(this);
    }
}
