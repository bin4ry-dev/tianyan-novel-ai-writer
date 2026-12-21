using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Helpers.Numerics;
using global::TY.Modules.Assistant.Models;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Assistant.Models;
using global::TY.Services.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Modules.Assistant.Models;
using global::TY.Tests.Modules.Works;
using Xunit;

namespace TY.Tests.Services.Modules.Works;

public sealed class CannedEmbeddings : IEmbeddingGenerator<string, Embedding<float>>
{
    public const int Dimension = 4;

    public List<string> Seen { get; } = [];

    public int Calls { get; private set; }

    public bool Throws { get; set; }

    public int Shortfall { get; set; }

    public int Width { get; set; } = Dimension;

    public bool Disposed { get; private set; }

    public Func<CancellationToken, Task>? BeforeEncode { get; set; }

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Calls++;

        string[] asked = [.. values];

        Seen.AddRange(asked);

        if (BeforeEncode is { } before)
        {
            await before(cancellationToken);
        }

        ObjectDisposedException.ThrowIf(Disposed, this);

        if (Throws)
        {
            throw new InvalidOperationException("测试用嵌入失败");
        }

        GeneratedEmbeddings<Embedding<float>> produced = [];

        foreach (string text in asked.Take(asked.Length - Shortfall))
        {
            produced.Add(new Embedding<float>(Vector(text, Width)));
        }

        _ = options;
        _ = cancellationToken;

        return produced;
    }

    public static float[] Vector(string text, int width)
    {
        float[] vector = new float[Math.Max(1, width)];

        foreach (char letter in text)
        {
            vector[letter % vector.Length] += 1f;
        }

        if (vector.All(cell => cell == 0f))
        {
            vector[0] = 1f;
        }

        return vector;
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
        Disposed = true;
    }
}

public sealed class StubEmbeddingFactory : IEmbeddingFactory
{
    private readonly Dictionary<string, CannedEmbeddings> _built = new(StringComparer.Ordinal);

    public List<string> Asked { get; } = [];

    public bool Refuses { get; set; }

    public CannedEmbeddings For(string providerKey, string modelId)
    {
        string key = providerKey + "|" + modelId;

        if (!_built.TryGetValue(key, out CannedEmbeddings? canned))
        {
            canned = new CannedEmbeddings();

            _built[key] = canned;
        }

        return canned;
    }

    public bool TryCreateEmbedding(
        ModelReference reference,
        [NotNullWhen(true)] out IEmbeddingGenerator<string, Embedding<float>>? generator)
    {
        Asked.Add(reference.ProviderKey + "|" + reference.ModelId);

        if (Refuses || !reference.IsSet)
        {
            generator = null;

            return false;
        }

        CannedEmbeddings current = For(reference.ProviderKey, reference.ModelId);

        if (current.Disposed)
        {
            current = new CannedEmbeddings();
            _built[reference.ProviderKey + "|" + reference.ModelId] = current;
        }

        generator = current;

        return true;
    }

    public bool TryCreateEmbeddingFor(
        [NotNullWhen(true)] out IEmbeddingGenerator<string, Embedding<float>>? generator)
    {
        generator = null;

        return false;
    }
}

public class WorkEmbeddingRouterTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WithNothingConfiguredTheRouteIsTheBundledModelAndNoApiIsTouched()
    {
        using ModelsFixture models = new();

        await models.Options.SaveAsync(new ModelsOptions());

        StubEmbeddingFactory factory = new();

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);

        Assert.True(router.UsesBuiltin);
        Assert.Equal(local.Stamp, router.Stamp);
        Assert.Empty(factory.Asked);

        IReadOnlyList<float[]> encoded = await router.EncodeAsync(
            ["山门前的雪停了"],
            WorkEmbeddingKind.Passage,
            Token);

        Assert.Equal(local.Stamp.Dimension, Assert.Single(encoded).Length);
    }

    [Fact]
    public async Task PickingAnOnlineModelSendsTheTextToTheApiAndChangesTheStamp()
    {
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);

        WorkEmbeddingStamp builtin = router.Stamp;
        int changed = 0;

        router.Changed += () => changed++;

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        Assert.Equal(1, changed);
        Assert.False(router.UsesBuiltin);
        Assert.NotEqual(builtin, router.Stamp);
        Assert.True(router.Stamp.IsKnown);
        Assert.Contains("text-embedding-3-small", router.Stamp.Text, StringComparison.Ordinal);

        IReadOnlyList<float[]> encoded = await router.EncodeAsync(
            ["山门前的雪停了", "客栈的灯芯爆了一下"],
            WorkEmbeddingKind.Passage,
            Token);

        CannedEmbeddings remote = factory.For("openai", "text-embedding-3-small");

        Assert.Equal(2, encoded.Count);
        Assert.All(encoded, vector => Assert.Equal(CannedEmbeddings.Dimension, vector.Length));
        Assert.Equal(["山门前的雪停了", "客栈的灯芯爆了一下"], remote.Seen);
        Assert.False(local.Loaded);
    }

    [Fact]
    public async Task WhatComesBackFromTheApiIsNormalizedSoTheStoredScoresStayComparable()
    {
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        IReadOnlyList<float[]> encoded = await router.EncodeAsync(
            ["山门前的雪停了"],
            WorkEmbeddingKind.Passage,
            Token);

        float[] vector = Assert.Single(encoded);

        Assert.Equal(1f, MathF.Sqrt(VectorMath.Dot(vector, vector)), 3);
    }

    [Fact]
    public async Task SwitchingBackToTheBundledModelStopsCallingTheApi()
    {
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        Assert.False(router.UsesBuiltin);

        await ChooseAsync(models, ModelProviders.BuiltinKey, ModelProviders.BuiltinEmbeddingId);

        Assert.True(router.UsesBuiltin);
        Assert.Equal(local.Stamp, router.Stamp);

        await router.EncodeAsync(["山门前的雪停了"], WorkEmbeddingKind.Query, Token);

        Assert.Equal(0, factory.For("openai", "text-embedding-3-small").Calls);
    }

    [Fact]
    public async Task AnOnlineModelThatCannotBeBuiltLeavesTheBundledRouteInPlace()
    {
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new() { Refuses = true };

        using OnnxEmbeddings local = Local();
        RecordingLogger<WorkEmbeddingRouter> log = new();

        using WorkEmbeddingRouter router = Router(local, models, factory, log);

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        Assert.True(router.UsesBuiltin);
        Assert.Equal(local.Stamp, router.Stamp);
        Assert.Contains(log.Messages, message => message.Contains("退回内置", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFailingApiCallGivesBackNothingSoTheIndexIsLeftAloneRatherThanCorrupted()
    {
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        using OnnxEmbeddings local = Local();
        RecordingLogger<WorkEmbeddingRouter> log = new();

        using WorkEmbeddingRouter router = Router(local, models, factory, log);

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        factory.For("openai", "text-embedding-3-small").Throws = true;

        Assert.Empty(await router.EncodeAsync(["山门前的雪停了"], WorkEmbeddingKind.Passage, Token));
        Assert.Contains(log.Messages, message => message.Contains("没答上来", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AShortAnswerFromTheApiCountsAsAFailureInsteadOfAPartialIndex()
    {
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        factory.For("openai", "text-embedding-3-small").Shortfall = 1;

        Assert.Empty(await router.EncodeAsync(
            ["山门前的雪停了", "客栈的灯芯爆了一下"],
            WorkEmbeddingKind.Passage,
            Token));
    }

    [Fact]
    public async Task ALongRunIsSentInBatchesRatherThanAsOneHugeRequest()
    {
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        string[] texts = [.. Enumerable.Range(0, WorkEmbeddingRouter.RemoteBatch + 3)
            .Select(index => "第" + index + "段")];

        IReadOnlyList<float[]> encoded = await router.EncodeAsync(texts, WorkEmbeddingKind.Passage, Token);

        CannedEmbeddings remote = factory.For("openai", "text-embedding-3-small");

        Assert.Equal(texts.Length, encoded.Count);
        Assert.Equal(2, remote.Calls);
        Assert.Equal(texts, remote.Seen);
    }

    [Fact]
    public async Task TheStampTellsTwoOnlineModelsApartSoOneIndexIsNeverReadAsTheOther()
    {
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        string first = router.Stamp.Text;

        await ChooseAsync(models, "openai", "text-embedding-3-large");

        Assert.NotEqual(first, router.Stamp.Text);
    }

    [Fact]
    public async Task SwitchingTheRouteMakesTheVectorStoreTreatTheOldIndexAsAnotherModels()
    {
        using WorksFixture works = new();
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);

        WorkVectors vectors = new(works.Storage, router, works.Manuscript, works.Store);

        WorkItem work = await works.CreateAsync(Token);

        WorkIndexEntry volume = (await works.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry chapter = (await works.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        Assert.True(works.Manuscript.TryWrite(work.Id, chapter.Id, "山门前的雪停了，他抬头看石阶。"));
        Assert.Equal(1, await vectors.RefillAsync(work.Id, null, Token));
        Assert.Equal(1, vectors.Count(work.Id));

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        Assert.Equal(0, vectors.Count(work.Id));
        Assert.Equal([chapter.Id], vectors.Absent(work.Id));

        Assert.Equal(1, await vectors.RefillAsync(work.Id, null, Token));
        Assert.Equal(1, vectors.Count(work.Id));
        Assert.Empty(vectors.Absent(work.Id));
    }

    [Fact]
    public async Task AnUnrelatedSettingChangeLeavesTheRouteAloneAndTheIndexUntouched()
    {
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        int changed = 0;

        router.Changed += () => changed++;

        ModelsOptions options = models.Options.Current;

        options.Providers.Single(row => row.Key == "openai").ConcurrencyLimit = 3;

        await models.Options.SaveAsync(options);

        Assert.Equal(0, changed);
        Assert.False(router.UsesBuiltin);
    }

    [Fact]
    public async Task AModelThatCannotBeBuiltIsNotMistakenForAChangeOfRouteOnTheNextSave()
    {
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new() { Refuses = true };

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        Assert.True(router.UsesBuiltin);

        int changed = 0;

        router.Changed += () => changed++;

        ModelsOptions options = models.Options.Current;

        options.Providers.Single(row => row.Key == "openai").ConcurrencyLimit = 5;

        await models.Options.SaveAsync(options);

        Assert.Equal(0, changed);
    }

    [Fact]
    public async Task TheFallbackModelIsNeverUsedBecauseOneIndexBelongsToExactlyOneModel()
    {
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        ModelsOptions options = models.Options.Current;

        options.Models.Add(new ModelRow
        {
            ProviderKey = "openai",
            Id = "text-embedding-3-large",
            Kind = ModelKind.Embedding,
            IsEnabled = true
        });

        options.Assignments.Single(row => row.Purpose == ModelPurpose.Embedding).Fallback =
            new ModelReference { ProviderKey = "openai", ModelId = "text-embedding-3-large" };

        await models.Options.SaveAsync(options);

        factory.Asked.Clear();

        await router.EncodeAsync(["山门前的雪停了"], WorkEmbeddingKind.Passage, Token);

        Assert.DoesNotContain("openai|text-embedding-3-large", factory.Asked);
        Assert.Equal(0, factory.For("openai", "text-embedding-3-large").Calls);
        Assert.Contains("text-embedding-3-small", router.Stamp.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EditingTheEndpointRebuildsTheClientInsteadOfHoldingTheOneBuiltAtStartup()
    {
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        await router.EncodeAsync(["山门前的雪停了"], WorkEmbeddingKind.Passage, Token);

        factory.Asked.Clear();

        int changed = 0;

        router.Changed += () => changed++;

        ModelsOptions options = models.Options.Current;

        options.Providers.Single(row => row.Key == "openai").BaseUrl = "https://relay.example.com/v1";

        await models.Options.SaveAsync(options);

        await router.EncodeAsync(["山门前的雪停了"], WorkEmbeddingKind.Passage, Token);

        Assert.Contains("openai|text-embedding-3-small", factory.Asked);
        Assert.Equal(0, changed);
    }

    [Fact]
    public async Task StoppingTheEndpointPutsTheRouteBackOnTheBundledModelInsteadOfCallingOnRegardless()
    {
        using ModelsFixture models = new();

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = new(
            local,
            models.Options,
            RealFactory(models),
            new RecordingLogger<WorkEmbeddingRouter>());

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        Assert.False(router.UsesBuiltin);

        int changed = 0;

        router.Changed += () => changed++;

        ModelsOptions options = models.Options.Current;

        options.Providers.Single(row => row.Key == "openai").IsEnabled = false;

        await models.Options.SaveAsync(options);

        Assert.True(router.UsesBuiltin);
        Assert.Equal(local.Stamp, router.Stamp);
        Assert.Equal(1, changed);

        models.Http.Requests.Clear();

        await router.EncodeAsync(["山门前的雪停了"], WorkEmbeddingKind.Passage, Token);

        Assert.Empty(models.Http.Requests);
    }

    [Fact]
    public async Task TheWidthIsLearnedFromTheFirstAnswerAndTheStampCarriesItAfterwards()
    {
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        Assert.True(router.Stamp.IsMeasured);

        string before = router.Stamp.Text;

        await router.EncodeAsync(["山门前的雪停了"], WorkEmbeddingKind.Passage, Token);

        Assert.False(router.Stamp.IsMeasured);
        Assert.Equal(CannedEmbeddings.Dimension, router.Stamp.Width);
        Assert.Equal(before + "@" + CannedEmbeddings.Dimension, router.Stamp.Text);
    }

    [Fact]
    public async Task WhatWasIndexedBeforeTheWidthWasLearnedIsStillReadAfterwards()
    {
        using WorksFixture works = new();
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);

        WorkVectors vectors = new(works.Storage, router, works.Manuscript, works.Store);

        Book book = await SeedAsync(works);

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        Assert.True(router.Stamp.IsMeasured);
        Assert.Equal(2, await vectors.RefillAsync(book.WorkId, null, Token));

        Assert.False(router.Stamp.IsMeasured);
        Assert.Equal(2, vectors.Count(book.WorkId));
        Assert.Empty(vectors.Absent(book.WorkId));
        Assert.Equal(0, await vectors.RefillAsync(book.WorkId, null, Token));
    }

    [Fact]
    public async Task ComingBackToTheSameOnlineModelReadsTheIndexInsteadOfAskingToRebuildIt()
    {
        using WorksFixture works = new();
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        Book book = await SeedAsync(works);

        using OnnxEmbeddings local = Local();

        using (WorkEmbeddingRouter first = Router(local, models, factory))
        {
            WorkVectors vectors = new(works.Storage, first, works.Manuscript, works.Store);

            await ChooseAsync(models, "openai", "text-embedding-3-small");

            Assert.Equal(2, await vectors.RefillAsync(book.WorkId, null, Token));
        }

        works.Storage.Forget();

        using WorkEmbeddingRouter again = Router(local, models, factory);

        WorkVectors reopened = new(works.Storage, again, works.Manuscript, works.Store);

        Assert.True(again.Stamp.IsMeasured);
        Assert.Equal(2, reopened.Count(book.WorkId));
        Assert.Empty(reopened.Absent(book.WorkId));
        Assert.Equal(0, await reopened.RefillAsync(book.WorkId, null, Token));
    }

    [Fact]
    public async Task AModelThatQuietlyChangesItsWidthIsTreatedAsAnotherIndexRatherThanSearchedInVain()
    {
        using WorksFixture works = new();
        using ModelsFixture models = new();

        StubEmbeddingFactory factory = new();

        Book book = await SeedAsync(works);

        using OnnxEmbeddings local = Local();

        using (WorkEmbeddingRouter first = Router(local, models, factory))
        {
            WorkVectors vectors = new(works.Storage, first, works.Manuscript, works.Store);

            await ChooseAsync(models, "openai", "text-embedding-3-small");

            Assert.Equal(2, await vectors.RefillAsync(book.WorkId, null, Token));
            Assert.Equal(CannedEmbeddings.Dimension, first.Stamp.Width);
        }

        works.Storage.Forget();

        StubEmbeddingFactory narrowed = new();

        narrowed.For("openai", "text-embedding-3-small").Width = CannedEmbeddings.Dimension / 2;

        using WorkEmbeddingRouter again = Router(local, models, narrowed);

        WorkVectors reopened = new(works.Storage, again, works.Manuscript, works.Store);

        Assert.Equal(2, reopened.Count(book.WorkId));

        await again.EncodeAsync(["山门前的雪停了"], WorkEmbeddingKind.Query, Token);

        Assert.Equal(CannedEmbeddings.Dimension / 2, again.Stamp.Width);
        Assert.Equal(0, reopened.Count(book.WorkId));
        Assert.Equal([book.FirstId, book.SecondId], reopened.Absent(book.WorkId));
    }

    [Fact]
    public async Task DisposingTwiceStaysQuietBecauseTheContainerMayHoldItUnderTwoNames()
    {
        using ModelsFixture models = new();

        using OnnxEmbeddings local = Local();

        WorkEmbeddingRouter router = Router(local, models, new StubEmbeddingFactory());

        await ChooseAsync(models, "openai", "text-embedding-3-small");

        router.Dispose();

        Assert.Null(Record.Exception(router.Dispose));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetiringAnOnlineRouteWaitsForItsActiveEncoding(bool close)
    {
        using ModelsFixture models = new();
        StubEmbeddingFactory factory = new();
        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);
        await ChooseAsync(models, "openai", "text-embedding-3-small");
        Assert.False(router.UsesBuiltin);
        CannedEmbeddings remote = factory.For("openai", "text-embedding-3-small");
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        remote.BeforeEncode = async token =>
        {
            entered.TrySetResult();
            await finish.Task.WaitAsync(token);
        };
        Task<IReadOnlyList<float[]>> encoding = router.EncodeAsync(["山门"], WorkEmbeddingKind.Passage, Token).AsTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        bool releasedEarly;

        try
        {
            if (close)
            {
                router.Dispose();
            }
            else
            {
                await ChooseAsync(models, ModelProviders.BuiltinKey, ModelProviders.BuiltinEmbeddingId);
            }

            releasedEarly = remote.Disposed;
        }
        finally
        {
            finish.TrySetResult();
        }

        IReadOnlyList<float[]> result = await encoding.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.False(releasedEarly);
        Assert.Single(result);
        Assert.True(remote.Disposed);

        if (close)
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
                await router.EncodeAsync(["山门"], WorkEmbeddingKind.Query, Token));
        }
    }

    [Fact]
    public async Task SwitchingModelsDuringIndexingCannotPublishOldVectorsUnderTheNewStamp()
    {
        using WorksFixture works = new();
        using ModelsFixture models = new();
        StubEmbeddingFactory factory = new();
        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);
        await ChooseAsync(models, "openai", "text-embedding-3-small");
        Book book = await SeedAsync(works);
        WorkVectors vectors = new(works.Storage, router, works.Manuscript, works.Store);
        Assert.False(router.UsesBuiltin);
        CannedEmbeddings remote = factory.For("openai", "text-embedding-3-small");
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        remote.BeforeEncode = async token =>
        {
            entered.TrySetResult();
            await finish.Task.WaitAsync(token);
        };
        Task<bool> indexing = vectors.IndexAsync(book.WorkId, book.VolumeId, book.FirstId, "山门前的雪停了", Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);

        try
        {
            await ChooseAsync(models, "openai", "text-embedding-3-large");
        }
        finally
        {
            finish.TrySetResult();
        }

        Assert.False(await indexing.WaitAsync(TimeSpan.FromSeconds(5), Token));
        Assert.Equal(0, vectors.Count(book.WorkId));
        Assert.Equal(0, factory.For("openai", "text-embedding-3-large").Calls);
        Assert.True(await vectors.IndexAsync(book.WorkId, book.VolumeId, book.FirstId, "山门前的雪停了", Token));
        Assert.Equal(1, vectors.Count(book.WorkId));
    }

    [Fact]
    public async Task CancellingTheLastUserOfARetiredRouteReleasesItsClient()
    {
        using ModelsFixture models = new();
        StubEmbeddingFactory factory = new();
        using OnnxEmbeddings local = Local();
        using WorkEmbeddingRouter router = Router(local, models, factory);
        await ChooseAsync(models, "openai", "text-embedding-3-small");
        Assert.False(router.UsesBuiltin);
        CannedEmbeddings remote = factory.For("openai", "text-embedding-3-small");
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        remote.BeforeEncode = async token =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        };
        using CancellationTokenSource stop = new();
        Task<IReadOnlyList<float[]>> encoding = router.EncodeAsync(["山门"], WorkEmbeddingKind.Passage, stop.Token).AsTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        await ChooseAsync(models, ModelProviders.BuiltinKey, ModelProviders.BuiltinEmbeddingId);
        Assert.False(remote.Disposed);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => encoding.WaitAsync(TimeSpan.FromSeconds(5), Token));
        Assert.True(remote.Disposed);
    }

    private static async Task ChooseAsync(ModelsFixture models, string providerKey, string modelId)
    {
        ModelsOptions current = models.Options.Current;

        List<ProviderRow> providers = [.. current.Providers];
        List<ModelRow> rows = [.. current.Models];

        if (!ModelProviders.IsCustom(providerKey)
            && ModelProviders.Find(providerKey) is not null
            && !providers.Any(row => row.Key == providerKey))
        {
            models.Protector.TryProtect(ModelsFixture.KnownKey, out string cipher);

            providers.Add(new ProviderRow
            {
                Key = providerKey,
                KeyCipher = cipher,
                IsEnabled = true
            });
        }

        if (ModelProviders.Find(providerKey) is not null
            && !rows.Any(row => row.ProviderKey == providerKey && row.Id == modelId))
        {
            rows.Add(new ModelRow
            {
                ProviderKey = providerKey,
                Id = modelId,
                Kind = ModelKind.Embedding,
                IsEnabled = true
            });
        }

        List<ModelAssignment> assignments = [];

        foreach (ModelAssignment row in current.Assignments)
        {
            assignments.Add(row.Purpose == ModelPurpose.Embedding
                ? new ModelAssignment
                {
                    Purpose = ModelPurpose.Embedding,
                    Primary = new ModelReference { ProviderKey = providerKey, ModelId = modelId },
                    Fallback = row.Fallback
                }
                : row);
        }

        await models.Options.SaveAsync(new ModelsOptions
        {
            Providers = providers,
            Models = rows,
            Assignments = assignments
        });
    }

    private static IEmbeddingFactory RealFactory(ModelsFixture models)
    {
        return new ModelClientFactory(
            models.Options,
            models.Resolver,
            new ModelSources([], [new OpenAIChatSource(new RecordingLogger<OpenAIChatSource>())], [], []),
            models.Usage,
            models.Learning,
            models.Http,
            models.Protector,
            models.Failover,
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance,
            new RecordingLogger<ModelClientFactory>(),
            TimeProvider.System);
    }

    private sealed record Book(string WorkId, string VolumeId, string FirstId, string SecondId);

    private static async Task<Book> SeedAsync(WorksFixture works)
    {
        WorkItem work = await works.CreateAsync(Token);

        WorkIndexEntry volume = (await works.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry first = (await works.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        WorkIndexEntry second = (await works.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        Assert.True(works.Manuscript.TryWrite(work.Id, first.Id, "山门前的雪停了，他抬头看石阶。"));
        Assert.True(works.Manuscript.TryWrite(work.Id, second.Id, "客栈的灯芯爆了一下，茶凉透了。"));

        return new Book(work.Id, volume.Id, first.Id, second.Id);
    }

    private static OnnxEmbeddings Local()
    {
        return new OnnxEmbeddings(
            System.IO.Path.Combine(
                AppContext.BaseDirectory,
                "Services",
                "Modules",
                "Works",
                "Resources",
                OnnxEmbeddings.FolderName),
            new FixedClock(),
            new RecordingLogger<OnnxEmbeddings>());
    }

    private static WorkEmbeddingRouter Router(
        OnnxEmbeddings local,
        ModelsFixture models,
        StubEmbeddingFactory factory,
        RecordingLogger<WorkEmbeddingRouter>? log = null)
    {
        return new WorkEmbeddingRouter(
            local,
            models.Options,
            factory,
            log ?? new RecordingLogger<WorkEmbeddingRouter>());
    }
}
