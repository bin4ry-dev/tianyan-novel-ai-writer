using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.ML.Tokenizers;
using TY.Framework.Common.Helpers.Numerics;
using TY.Modules.Works;

namespace TY.Services.Modules.Works;

public sealed class OnnxEmbeddingProfile
{
    public string ModelKey { get; set; } = string.Empty;

    public int Dimension { get; set; }

    public int Stored { get; set; }

    public int MaxTokens { get; set; } = 512;

    public string Pooling { get; set; } = "Cls";

    public bool Normalize { get; set; } = true;

    public bool LowerCase { get; set; }

    public string QueryPrefix { get; set; } = string.Empty;

    public string PassagePrefix { get; set; } = string.Empty;

    public string Model { get; set; } = "model.onnx";

    public string Vocabulary { get; set; } = "vocab.txt";

    public int Batch { get; set; } = 8;

    public int Threads { get; set; } = 6;

    public int IdleMinutes { get; set; } = 10;
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(OnnxEmbeddingProfile))]
internal sealed partial class OnnxEmbeddingJson : JsonSerializerContext
{
}

public sealed class OnnxEmbeddings : IWorkEmbeddings, IDisposable
{
    public const string FolderName = "Embedding";

    public const string ProfileFileName = "Profile.json";

    private const string MeanPooling = "Mean";

    private const string ShrinkKey = "memory.enable_memory_arena_shrinkage";

    private const string ShrinkCpu = "cpu:0";

    private static readonly TimeSpan DrainLimit = TimeSpan.FromSeconds(2);

    private readonly ILogger<OnnxEmbeddings> _logger;

    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly TimeProvider _clock;

    private readonly string _directory;

    private readonly OnnxEmbeddingProfile _profile;

    private InferenceSession? _session;

    private Timer? _idle;

    private BertTokenizer? _tokenizer;

    private string _idsInput = string.Empty;

    private string _maskInput = string.Empty;

    private string? _typesInput;

    private string[] _outputs = [];

    private DateTimeOffset _touched;

    private int _callers;

    private int _closing;

    public OnnxEmbeddings(TimeProvider clock, ILogger<OnnxEmbeddings> logger)
        : this(Path.Combine(
                AppContext.BaseDirectory,
                "Services",
                "Modules",
                "Works",
                "Resources",
                FolderName),
            clock,
            logger)
    {
    }

    public OnnxEmbeddings(string directory, TimeProvider clock, ILogger<OnnxEmbeddings> logger)
    {
        _directory = directory;
        _clock = clock;
        _logger = logger;
        _profile = Read(directory, logger);

        Stamp = _profile.ModelKey.Length > 0
            && _profile.Dimension > 0
            && File.Exists(Path.Combine(directory, _profile.Model))
            && File.Exists(Path.Combine(directory, _profile.Vocabulary))
                ? new WorkEmbeddingStamp(_profile.ModelKey, _profile.Dimension) { Stored = _profile.Stored }
                : WorkEmbeddingStamp.None;

        if (!Stamp.IsKnown)
        {
            logger.LogWarning("嵌入模型不在或档案不全，向量那一路关闭：{Directory}", directory);
        }
    }

    public event Action? Changed
    {
        add
        {
        }
        remove
        {
        }
    }

    public WorkEmbeddingStamp Stamp { get; }

    public int Batch => Math.Max(1, _profile.Batch);

    public bool Loaded => Volatile.Read(ref _session) is not null;

    public async ValueTask<IReadOnlyList<float[]>> EncodeAsync(
        IReadOnlyList<string> texts,
        WorkEmbeddingKind kind,
        CancellationToken token)
    {
        if (!Stamp.IsKnown || texts.Count == 0)
        {
            return [];
        }

        ObjectDisposedException.ThrowIf(!TryEnter(), this);

        try
        {
            long started = Stopwatch.GetTimestamp();
            List<float[]> encoded = new(texts.Count);

            for (int start = 0; start < texts.Count; start += Batch)
            {
                token.ThrowIfCancellationRequested();

                string[] slice = [.. texts.Skip(start).Take(Batch)];
                bool last = start + Batch >= texts.Count;

                encoded.AddRange(await GatedAsync(slice, kind, last, token).ConfigureAwait(false));
            }

            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug(
                    "本地嵌入编码 {Count} 条，{Batches} 批，用时 {Elapsed} 毫秒",
                    texts.Count,
                    (texts.Count + Batch - 1) / Batch,
                    (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }

            return encoded;
        }
        finally
        {
            Exit();
        }
    }

    public void Release()
    {
        if (!TryEnter())
        {
            return;
        }

        try
        {
            _gate.Wait();

            try
            {
                Shut();
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            Exit();
        }
    }

    public void Sweep()
    {
        if (_profile.IdleMinutes <= 0 || !TryEnter())
        {
            return;
        }

        try
        {
            if (!_gate.Wait(0))
            {
                return;
            }

            try
            {
                if (_session is not null
                    && _clock.GetUtcNow() - _touched >= TimeSpan.FromMinutes(_profile.IdleMinutes))
                {
                    _logger.LogInformation("嵌入模型空闲超过 {Idle} 分钟", _profile.IdleMinutes);

                    Shut();
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            Exit();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closing, 1) == 1)
        {
            return;
        }

        Interlocked.Exchange(ref _idle, null)?.Dispose();

        if (Volatile.Read(ref _callers) > 0 && !_drained.Task.Wait(DrainLimit))
        {
            _logger.LogWarning("退出时还有嵌入调用没结束，模型留给进程退出时回收");

            return;
        }

        Interlocked.Exchange(ref _idle, null)?.Dispose();

        Shut();

        _gate.Dispose();
    }

    private bool TryEnter()
    {
        Interlocked.Increment(ref _callers);

        if (Volatile.Read(ref _closing) == 0)
        {
            return true;
        }

        Exit();

        return false;
    }

    private void Exit()
    {
        if (Interlocked.Decrement(ref _callers) == 0 && Volatile.Read(ref _closing) == 1)
        {
            _drained.TrySetResult();
        }
    }

    private async Task<IReadOnlyList<float[]>> GatedAsync(
        string[] slice,
        WorkEmbeddingKind kind,
        bool last,
        CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);

        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _closing) == 1, this);

            return await Task.Run(() => Run(slice, kind, last, token), token).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private IReadOnlyList<float[]> Run(string[] texts, WorkEmbeddingKind kind, bool shrink, CancellationToken token)
    {
        Load();

        if (_session is null || _tokenizer is null)
        {
            return [];
        }

        string prefix = kind == WorkEmbeddingKind.Query ? _profile.QueryPrefix : _profile.PassagePrefix;
        long[][] rows = new long[texts.Length][];
        int width = 1;

        for (int index = 0; index < texts.Length; index++)
        {
            token.ThrowIfCancellationRequested();

            string body = prefix.Length > 0 ? prefix + texts[index] : texts[index];
            IReadOnlyList<int> ids = _tokenizer.EncodeToIds(body, _profile.MaxTokens, out _, out _);

            rows[index] = [.. ids.Select(id => (long)id)];
            width = Math.Max(width, rows[index].Length);
        }

        long[] flat = new long[texts.Length * width];
        long[] mask = new long[texts.Length * width];
        long[] types = new long[texts.Length * width];

        for (int index = 0; index < texts.Length; index++)
        {
            int offset = index * width;

            for (int position = 0; position < rows[index].Length; position++)
            {
                flat[offset + position] = rows[index][position];
                mask[offset + position] = 1L;
            }
        }

        int[] shape = [texts.Length, width];

        List<NamedOnnxValue> inputs =
        [
            NamedOnnxValue.CreateFromTensor(_idsInput, new DenseTensor<long>(flat, shape)),
            NamedOnnxValue.CreateFromTensor(_maskInput, new DenseTensor<long>(mask, shape))
        ];

        if (_typesInput is { Length: > 0 } typed)
        {
            inputs.Add(NamedOnnxValue.CreateFromTensor(typed, new DenseTensor<long>(types, shape)));
        }

        using RunOptions options = new();

        if (shrink)
        {
            options.AddRunConfigEntry(ShrinkKey, ShrinkCpu);
        }

        using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> produced = Execute(_session, inputs, options, token);

        Tensor<float> hidden = produced.First().AsTensor<float>();
        int span = hidden.Dimensions.Length == 3 ? hidden.Dimensions[2] : _profile.Dimension;
        List<float[]> vectors = new(texts.Length);

        for (int index = 0; index < texts.Length; index++)
        {
            float[] vector = new float[span];

            if (string.Equals(_profile.Pooling, MeanPooling, StringComparison.OrdinalIgnoreCase))
            {
                int counted = Math.Max(1, rows[index].Length);

                for (int position = 0; position < counted; position++)
                {
                    for (int cell = 0; cell < span; cell++)
                    {
                        vector[cell] += hidden[index, position, cell];
                    }
                }

                for (int cell = 0; cell < span; cell++)
                {
                    vector[cell] /= counted;
                }
            }
            else
            {
                for (int cell = 0; cell < span; cell++)
                {
                    vector[cell] = hidden[index, 0, cell];
                }
            }

            if (_profile.Normalize)
            {
                VectorMath.Normalize(vector);
            }

            vectors.Add(vector);
        }

        _touched = _clock.GetUtcNow();

        return vectors;
    }

    private IDisposableReadOnlyCollection<DisposableNamedOnnxValue> Execute(
        InferenceSession session,
        List<NamedOnnxValue> inputs,
        RunOptions options,
        CancellationToken token)
    {
        CancellationTokenRegistration stop = token.Register(
            static state => ((RunOptions)state!).Terminate = true,
            options);

        try
        {
            return session.Run(inputs, _outputs, options);
        }
        catch (OnnxRuntimeException failure) when (token.IsCancellationRequested)
        {
            throw new OperationCanceledException("嵌入推理因取消而中止", failure, token);
        }
        finally
        {
            stop.Dispose();
        }
    }

    private void Load()
    {
        if (_session is not null && _tokenizer is not null)
        {
            return;
        }

        InferenceSession? session = null;

        try
        {
            using (SessionOptions options = new()
            {
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR,
                ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
                InterOpNumThreads = 1,
                IntraOpNumThreads = Threads,
                EnableCpuMemArena = true,
                EnableMemoryPattern = true
            })
            {
                options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");

                session = new InferenceSession(Path.Combine(_directory, _profile.Model), options);
            }

            using FileStream vocabulary = File.OpenRead(Path.Combine(_directory, _profile.Vocabulary));

            BertTokenizer tokenizer = BertTokenizer.Create(
                vocabulary,
                new BertOptions
                {
                    LowerCaseBeforeTokenization = _profile.LowerCase,
                    IndividuallyTokenizeCjk = true,
                    RemoveNonSpacingMarks = false
                });

            string ids = Match(session, "input_ids") ?? session.InputMetadata.Keys.First();
            string mask = Match(session, "attention_mask") ?? string.Empty;
            string? types = Match(session, "token_type_ids");

            if (mask.Length == 0)
            {
                _logger.LogWarning("这个模型没有 attention_mask 输入，向量那一路关闭");

                return;
            }

            _idsInput = ids;
            _maskInput = mask;
            _typesInput = types;
            _outputs = [.. session.OutputMetadata.Keys];
            _tokenizer = tokenizer;
            _touched = _clock.GetUtcNow();
            Volatile.Write(ref _session, session);
            session = null;

            if (Volatile.Read(ref _closing) == 0)
            {
                _idle ??= new Timer(_ => Sweep(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
            }

            _logger.LogInformation(
                "嵌入模型就绪：{ModelKey} 维度 {Dimension} 线程 {Threads} 空闲 {Idle} 分钟释放",
                _profile.ModelKey,
                _profile.Dimension,
                Threads,
                _profile.IdleMinutes);
        }
        finally
        {
            session?.Dispose();
        }
    }

    private int Threads => Math.Clamp(
        _profile.Threads > 0 ? _profile.Threads : Environment.ProcessorCount / 2,
        1,
        Math.Max(1, Environment.ProcessorCount));

    private void Shut()
    {
        InferenceSession? session = _session;

        if (session is null)
        {
            return;
        }

        Volatile.Write(ref _session, null);
        _tokenizer = null;

        session.Dispose();

        _logger.LogInformation("嵌入模型已释放，下次用到时重新加载");
    }

    private static string? Match(InferenceSession session, string wanted)
    {
        return session.InputMetadata.Keys.FirstOrDefault(name =>
            string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase));
    }

    private static OnnxEmbeddingProfile Read(string directory, ILogger logger)
    {
        string path = Path.Combine(directory, ProfileFileName);

        if (!File.Exists(path))
        {
            return new OnnxEmbeddingProfile();
        }

        try
        {
            return JsonSerializer.Deserialize(
                File.ReadAllText(path),
                OnnxEmbeddingJson.Default.OnnxEmbeddingProfile) ?? new OnnxEmbeddingProfile();
        }
        catch (JsonException failure)
        {
            logger.LogWarning(failure, "嵌入模型档案读不回来：{Path}", path);

            return new OnnxEmbeddingProfile();
        }
    }
}
