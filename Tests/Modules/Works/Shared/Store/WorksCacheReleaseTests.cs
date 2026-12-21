using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksCacheReleaseTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OrdinaryWorkSwitchesKeepWarmCachesAndExplicitInvalidationIsScopedToOneWork()
    {
        using WorksFixture fixture = new();
        WorkItem first = await fixture.CreateAsync(Token);
        WorkItem second = await fixture.CreateAsync(Token);

        await fixture.Structure.CreateAsync(first.Id, WorkDomains.PlaceKey, null, null, Token);
        await fixture.Structure.CreateAsync(second.Id, WorkDomains.PlaceKey, null, null, Token);
        fixture.Scope.Activate(first.Id, first.Title);

        var oldRows = fixture.Storage.Entries(first.Id, WorkDomains.PlaceKey);
        var currentRows = fixture.Storage.Entries(second.Id, WorkDomains.PlaceKey);
        var oldLedger = fixture.Ledger.Trail(first.Id);
        var currentLedger = fixture.Ledger.Trail(second.Id);

        using (fixture.Scope.Hold(first.Id))
        {
            fixture.Scope.Activate(second.Id, second.Title);

            Assert.Same(oldRows, fixture.Storage.Entries(first.Id, WorkDomains.PlaceKey));
            Assert.Same(oldLedger, fixture.Ledger.Trail(first.Id));
        }

        Assert.Same(oldRows, fixture.Storage.Entries(first.Id, WorkDomains.PlaceKey));
        Assert.Same(oldLedger, fixture.Ledger.Trail(first.Id));

        fixture.Storage.Forget(first.Id);

        Assert.NotSame(oldRows, fixture.Storage.Entries(first.Id, WorkDomains.PlaceKey));
        Assert.NotSame(oldLedger, fixture.Ledger.Trail(first.Id));
        Assert.Same(currentRows, fixture.Storage.Entries(second.Id, WorkDomains.PlaceKey));
        Assert.Same(currentLedger, fixture.Ledger.Trail(second.Id));
    }

    [Fact]
    public async Task ASwitchListenerCanStartSavingTheOldWorkWithoutClearingItsCaches()
    {
        using WorksFixture fixture = new();
        WorkItem first = await fixture.CreateAsync(Token);
        WorkItem second = await fixture.CreateAsync(Token);
        fixture.Scope.Activate(first.Id, first.Title);
        var cached = fixture.Ledger.Trail(first.Id);
        IDisposable? saving = null;

        using IDisposable listener = fixture.Scope.OnChanged(_ => saving = fixture.Scope.Hold(first.Id));

        fixture.Scope.Activate(second.Id, second.Title);
        Assert.Same(cached, fixture.Ledger.Trail(first.Id));
        saving!.Dispose();
        Assert.Same(cached, fixture.Ledger.Trail(first.Id));
    }

    [Fact]
    public async Task DeletingOneWorkDoesNotEvictAnotherWorksIndexesOrLedger()
    {
        using WorksFixture fixture = new();
        WorkItem first = await fixture.CreateAsync(Token);
        WorkItem second = await fixture.CreateAsync(Token);
        var index = fixture.Storage.Entries(second.Id, WorkDomains.PlaceKey);
        var ledger = fixture.Ledger.Read(second.Id);

        Assert.True(await fixture.Library.RemoveAsync(first.Id, Token));
        Assert.Same(index, fixture.Storage.Entries(second.Id, WorkDomains.PlaceKey));
        Assert.Same(ledger, fixture.Ledger.Read(second.Id));
    }

    [Fact]
    public async Task ReleasingOneWorkLeavesTheOtherStoresWarmAndReopensIdenticalVectorResults()
    {
        using WorksFixture fixture = new();
        WorkItem first = await fixture.CreateAsync(Token);
        WorkItem second = await fixture.CreateAsync(Token);
        float[] vector = fixture.Embeddings.Encode("山门");

        foreach (WorkItem work in new[] { first, second })
        {
            WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token))!;
            Assert.True(fixture.Vectors.Replace(work.Id, volume.Id, "Chapter-0001", [vector], vector));
            Assert.True(fixture.EntityVectors.Replace(work.Id, WorkDomains.CharacterKey, "Character-0001", vector));
            await fixture.Sessions.CreateAsync(work.Id, "主对话", string.Empty, string.Empty, Token);
            fixture.Entities.All(work.Id);
        }

        IReadOnlyList<WorkVectorHit> chapters = fixture.Vectors.Chapters(first.Id, vector, 3);
        IReadOnlyList<WorkEntityHit> entities = fixture.EntityVectors.Search(first.Id, WorkDomains.CharacterKey, vector, 3);
        fixture.EntityVectors.Count(second.Id);
        fixture.Storage.Forget(first.Id);
        fixture.Store.Reads.Clear();

        Assert.Equal(1, fixture.Vectors.Count(second.Id));
        Assert.Equal(1, fixture.EntityVectors.Count(second.Id));
        Assert.Single(fixture.Sessions.Rows(second.Id));
        Assert.Empty(fixture.Entities.All(second.Id));
        Assert.Empty(fixture.Store.Reads);

        Assert.Equal(chapters, fixture.Vectors.Chapters(first.Id, vector, 3));
        Assert.Equal(entities, fixture.EntityVectors.Search(first.Id, WorkDomains.CharacterKey, vector, 3));
        Assert.Single(fixture.Sessions.Rows(first.Id));
        Assert.Empty(fixture.Entities.All(first.Id));
        Assert.Contains(fixture.Layout.ChapterVectorFile(first.Id), fixture.Store.Reads);
        Assert.Contains(fixture.Layout.EntityVectorFile(first.Id, WorkDomains.CharacterKey), fixture.Store.Reads);
        Assert.Contains(fixture.Layout.ConversationIndexFile(first.Id), fixture.Store.Reads);
        Assert.Contains(fixture.Layout.EntitiesFile(first.Id), fixture.Store.Reads);
    }

    [Fact]
    public async Task ACacheReadAlreadyInFlightCannotRepopulateAfterTheWorkWasForgotten()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token);
        fixture.Storage.Forget(work.Id);
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim release = new();
        fixture.Store.AfterRead = _ =>
        {
            if (entered.TrySetResult())
            {
                Assert.True(release.Wait(TimeSpan.FromSeconds(10)), "缓存读取未获释放");
            }
        };

        Task? forgetting = null;
        Task reading = Task.Run(() => fixture.Ledger.Read(work.Id), Token);

        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
            forgetting = Task.Run(() => fixture.Storage.Forget(work.Id), Token);
            release.Set();
            await reading;
            await forgetting;
        }
        finally
        {
            release.Set();
            await reading;

            if (forgetting is not null)
            {
                await forgetting;
            }

            fixture.Store.AfterRead = null;
        }

        fixture.Store.Reads.Clear();
        fixture.Ledger.Read(work.Id);
        Assert.NotEmpty(fixture.Store.Reads);
    }
}
