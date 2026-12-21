using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public sealed class AlternatingModelChoices : IModelChoices
{
    private int _calls;

    public event Action? Changed;

    public void NotifyChanged()
    {
        Changed?.Invoke();
    }

    public IReadOnlyList<ModelOption> ForChat()
    {
        return Shaped(Interlocked.Increment(ref _calls));
    }

    public ModelQuickView Quick(ModelRole role, string providerKey, string modelId)
    {
        int turn = Interlocked.Increment(ref _calls);
        IReadOnlyList<ModelOption> candidates = Shaped(turn);

        return new ModelQuickView
        {
            Candidates = candidates,
            Primary = candidates[^1],
            Fallback = candidates[0],
            SupportsThinking = true,
            CanTurnOffThinking = true,
            CanEditThinking = true,
            SupportsFast = true,
            Efforts = turn % 2 == 0 ? ["low", "medium"] : ["low", "medium", "high"],
            Tiers = turn % 2 == 0 ? [200_000] : [200_000, 1_000_000],
            Context = 200_000,
            Effort = "low"
        };
    }

    public Task AssignAsync(ModelRole role, ModelOption? primary, ModelOption? fallback, CancellationToken token)
    {
        return Task.CompletedTask;
    }

    public Task TuneAsync(ModelOption model, ModelTuneEdit edit, CancellationToken token)
    {
        return Task.CompletedTask;
    }

    private static IReadOnlyList<ModelOption> Shaped(int turn)
    {
        int count = turn % 2 == 0 ? 3 : 24;
        List<ModelOption> candidates = [];

        for (int index = 0; index < count; index++)
        {
            candidates.Add(new ModelOption("deepseek", "model-" + index, "Model " + index));
        }

        return candidates;
    }
}

public class ConversationQuickConcurrencyTests
{
    [Fact]
    public void TwoLoadsLandingOnTheQuickPanelAtOnceNeverTearTheCandidateList()
    {
        AlternatingModelChoices models = new();
        ConversationQuick quick = new(models, NullLogger<ConversationQuickConcurrencyTests>.Instance);

        List<Exception> failures = [];
        using Barrier gate = new(4);

        void Hammer()
        {
            gate.SignalAndWait();

            for (int index = 0; index < 400; index++)
            {
                try
                {
                    quick.Refresh("deepseek", "model-0");
                }
                catch (Exception failure)
                {
                    lock (failures)
                    {
                        failures.Add(failure);
                    }

                    return;
                }
            }
        }

        Thread[] threads =
        [
            new Thread(Hammer),
            new Thread(Hammer),
            new Thread(Hammer),
            new Thread(Hammer)
        ];

        foreach (Thread thread in threads)
        {
            thread.IsBackground = true;
            thread.Start();
        }

        foreach (Thread thread in threads)
        {
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        }

        Assert.Empty(failures);
        Assert.Same(ConversationQuick.Unset, quick.Candidates[0]);
        Assert.Same(ConversationQuick.Follow, quick.FollowCandidates[0]);
        Assert.Equal(quick.Candidates.Count, quick.FollowCandidates.Count);
        Assert.Contains(quick.Candidates, option => option.ModelId == "model-0");
        Assert.NotNull(quick.Primary);
        Assert.NotNull(quick.Effort);
        Assert.NotNull(quick.Tier);
    }
}
