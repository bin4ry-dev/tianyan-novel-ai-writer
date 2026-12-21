using System;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsOptionsTests
{
    [Fact]
    public async Task ARowForAnEndpointThatNoLongerExistsGoesAndTakesItsModelsWithIt()
    {
        using ModelsFixture fixture = new();

        await fixture.Options.SaveAsync(new ModelsOptions
        {
            Providers =
            [
                new ProviderRow { Key = "custom", BaseUrl = "https://old.example.com" },
                new ProviderRow { Key = "deepseek" }
            ],
            Models =
            [
                new ModelRow { ProviderKey = "custom", Id = "old-model", IsEnabled = true },
                new ModelRow { ProviderKey = "deepseek", Id = "deepseek-v4-pro", IsEnabled = true }
            ]
        });

        Assert.Equal("deepseek", Assert.Single(fixture.Options.Current.Providers).Key);
        Assert.Equal("deepseek", Assert.Single(fixture.Options.Current.Models).ProviderKey);
    }

    [Fact]
    public async Task AnUnknownProtocolFallsBackToAutoAndAnAbsurdConcurrencyToTheDefault()
    {
        using ModelsFixture fixture = new();

        await fixture.Options.SaveAsync(new ModelsOptions
        {
            Providers =
            [
                new ProviderRow
                {
                    Key = ModelsFixture.CustomKey,
                    BaseUrl = "https://proxy.example.com/v1",
                    ProtocolKey = "早就删掉的协议",
                    ConcurrencyLimit = 9_999
                }
            ]
        });

        ProviderRow row = Assert.Single(fixture.Options.Current.Providers);

        Assert.Equal(string.Empty, row.ProtocolKey);
        Assert.Equal(ModelsOptions.NoConcurrency, row.ConcurrencyLimit);
    }

    [Fact]
    public async Task AProtocolThePagePickedIsKeptAsItIs()
    {
        using ModelsFixture fixture = new();

        await fixture.Options.SaveAsync(new ModelsOptions
        {
            Providers =
            [
                new ProviderRow
                {
                    Key = ModelsFixture.CustomKey,
                    BaseUrl = "https://relay.example.com",
                    ProtocolKey = ModelProtocols.Gemini
                }
            ]
        });

        Assert.Equal(ModelProtocols.Gemini, Assert.Single(fixture.Options.Current.Providers).ProtocolKey);
    }

    [Fact]
    public async Task AnAssignmentThatPointsAtAModelNobodyEnabledComesBackEmpty()
    {
        using ModelsFixture fixture = new();

        await fixture.Options.SaveAsync(new ModelsOptions
        {
            Providers = [new ProviderRow { Key = "deepseek" }],
            Models = [new ModelRow { ProviderKey = "deepseek", Id = "deepseek-v4-pro" }],
            Assignments =
            [
                new ModelAssignment
                {
                    Purpose = ModelPurpose.Chat,
                    Primary = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" }
                }
            ]
        });

        ModelAssignment chat = fixture.Options.Current.Assignments
            .Single(row => row.Purpose == ModelPurpose.Chat);

        Assert.False(chat.Primary.IsSet);
    }

    [Fact]
    public async Task ACustomEndpointKeepsItsNameAndItsKindAcrossASaveAndAReread()
    {
        using ModelsFixture fixture = new();

        await fixture.Options.SaveAsync(new ModelsOptions
        {
            Providers =
            [
                new ProviderRow
                {
                    Key = ModelsFixture.CustomKey,
                    Kind = EndpointKind.Reverse,
                    Name = "  自家反代  ",
                    BaseUrl = "https://proxy.example.com/v1",
                    ChatPath = " /openai/chat ",
                    Headers =
                    [
                        new ProtocolHeader(" X-Gateway ", " alpha "),
                        new ProtocolHeader("x-gateway", "beta"),
                        new ProtocolHeader(string.Empty, "gamma")
                    ]
                }
            ],
            Models = [new ModelRow { ProviderKey = ModelsFixture.CustomKey, Id = "our-own-model" }]
        });

        fixture.Options.Forget();

        ProviderRow row = Assert.Single(fixture.Options.Current.Providers);

        Assert.Equal(EndpointKind.Reverse, row.Kind);
        Assert.Equal("自家反代", row.Name);
        Assert.Equal("/openai/chat", row.ChatPath);
        Assert.Equal("X-Gateway", Assert.Single(row.Headers).Name);
        Assert.Equal("alpha", row.Headers[0].Value);
        Assert.Equal("our-own-model", Assert.Single(fixture.Options.Current.Models).Id);
    }

    [Fact]
    public async Task AnEndpointWithoutAPresetIsNeverStoredAsOfficial()
    {
        using ModelsFixture fixture = new();

        await fixture.Options.SaveAsync(new ModelsOptions
        {
            Providers = [new ProviderRow { Key = ModelsFixture.CustomKey, Kind = EndpointKind.Official }]
        });

        Assert.Equal(EndpointKind.Relay, Assert.Single(fixture.Options.Current.Providers).Kind);
    }

    [Fact]
    public async Task ManyCustomEndpointsLiveSideBySideAndOnlyExactDuplicatesCollapse()
    {
        using ModelsFixture fixture = new();

        await fixture.Options.SaveAsync(new ModelsOptions
        {
            Providers =
            [
                new ProviderRow { Key = "Custom-0001", Kind = EndpointKind.Relay },
                new ProviderRow { Key = "Custom-0002", Kind = EndpointKind.Relay },
                new ProviderRow { Key = "Custom-0002", Kind = EndpointKind.Reverse },
                new ProviderRow { Key = "Custom-0003", Kind = EndpointKind.Reverse }
            ]
        });

        Assert.Equal(
            ["Custom-0001", "Custom-0002", "Custom-0003"],
            fixture.Options.Current.Providers.Select(row => row.Key).ToArray());
        Assert.Equal(
            EndpointKind.Relay,
            fixture.Options.Current.Providers.Single(row => row.Key == "Custom-0002").Kind);
    }

    [Fact]
    public async Task ChatChoicesExposeEveryEnabledModelWithAssignedPrimaryAndFallbackFirst()
    {
        using ModelsFixture fixture = new();

        await fixture.Options.SaveAsync(new ModelsOptions
        {
            Providers =
            [
                new ProviderRow { Key = "deepseek", IsEnabled = true },
                new ProviderRow { Key = "zhipu", IsEnabled = true },
                new ProviderRow { Key = "anthropic", IsEnabled = true }
            ],
            Models =
            [
                new ModelRow
                {
                    ProviderKey = "deepseek",
                    Id = "deepseek-v4-pro",
                    Kind = ModelKind.Chat,
                    IsEnabled = true
                },
                new ModelRow
                {
                    ProviderKey = "zhipu",
                    Id = "glm-5.3",
                    Kind = ModelKind.Chat,
                    IsEnabled = true
                },
                new ModelRow
                {
                    ProviderKey = "anthropic",
                    Id = "claude-opus-5",
                    Kind = ModelKind.Chat,
                    IsEnabled = true
                }
            ],
            Assignments =
            [
                new ModelAssignment
                {
                    Purpose = ModelPurpose.Chat,
                    Primary = new ModelReference { ProviderKey = "zhipu", ModelId = "glm-5.3" },
                    Fallback = new ModelReference
                    {
                        ProviderKey = "deepseek",
                        ModelId = "deepseek-v4-pro"
                    }
                }
            ]
        });

        ModelChoices choices = new(fixture.Options, fixture.Resolver);
        ModelOption[] offered = [.. choices.ForChat()];

        Assert.Equal(3, offered.Length);
        Assert.Equal(("zhipu", "glm-5.3"), (offered[0].ProviderKey, offered[0].ModelId));
        Assert.Equal(
            ("deepseek", "deepseek-v4-pro"),
            (offered[1].ProviderKey, offered[1].ModelId));
        Assert.Equal(("anthropic", "claude-opus-5"), (offered[2].ProviderKey, offered[2].ModelId));
        Assert.Contains(ModelsText.ProviderZhipu, offered[0].Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheChatTitleCarriesTheEffectiveTierAndEffortAfterTheModelName()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(
            ModelsFixture.CustomKey,
            "claude-opus-4-8",
            ModelProtocols.Anthropic,
            tuning: new ModelTuning
            {
                Thinking = true,
                Effort = ReasoningEfforts.Max,
                ContextTier = 1_000_000
            });

        ModelsOptions assigned = fixture.Options.Current;

        assigned.Assignments.Single(item => item.Purpose == ModelPurpose.Chat).Primary =
            new ModelReference { ProviderKey = ModelsFixture.CustomKey, ModelId = "claude-opus-4-8" };

        await fixture.Options.SaveAsync(assigned);

        ModelChoices choices = new(fixture.Options, fixture.Resolver);
        ModelOption chat = choices.ForChat().Single();

        Assert.EndsWith("claude-opus-4-8 1M Max", chat.Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheChatTitleStaysBareWhenNoParameterDivergesFromTheDefault()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(ModelsFixture.CustomKey, "claude-opus-4-8", ModelProtocols.Anthropic);

        ModelsOptions assigned = fixture.Options.Current;

        assigned.Assignments.Single(item => item.Purpose == ModelPurpose.Chat).Primary =
            new ModelReference { ProviderKey = ModelsFixture.CustomKey, ModelId = "claude-opus-4-8" };

        await fixture.Options.SaveAsync(assigned);

        ModelChoices choices = new(fixture.Options, fixture.Resolver);
        ModelOption chat = choices.ForChat().Single();

        Assert.EndsWith("claude-opus-4-8", chat.Title, StringComparison.Ordinal);
        Assert.DoesNotContain("Max", chat.Title, StringComparison.Ordinal);
        Assert.DoesNotContain("1M", chat.Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChatChoiceChangesArePublishedOnlyWhenTheEffectiveAssignmentChanges()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions seeded = fixture.Options.Current;
        seeded.Models.Add(new ModelRow
        {
            ProviderKey = "deepseek",
            Id = "deepseek-v4-flash",
            Kind = ModelKind.Chat,
            IsEnabled = true
        });
        await fixture.Options.SaveAsync(seeded);

        ModelChoices choices = new(fixture.Options, fixture.Resolver);
        int changed = 0;

        choices.Changed += () => changed++;

        ModelsOptions options = fixture.Options.Current;
        ModelAssignment chat = options.Assignments.Single(item => item.Purpose == ModelPurpose.Chat);

        chat.Primary = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-flash" };

        await fixture.Options.SaveAsync(options);

        Assert.Equal(1, changed);
        Assert.Equal(2, choices.ForChat().Count);

        await fixture.Options.SaveAsync(fixture.Options.Current);

        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task ChangingOnlyTheThinkingKnobsStillTellsTheQuickPanelToRefill()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("anthropic", "claude-opus-5");

        ModelsOptions assigned = fixture.Options.Current;

        assigned.Assignments.Single(item => item.Purpose == ModelPurpose.Chat).Primary =
            new ModelReference { ProviderKey = "anthropic", ModelId = "claude-opus-5" };

        await fixture.Options.SaveAsync(assigned);

        ModelChoices choices = new(fixture.Options, fixture.Resolver);
        int changed = 0;

        choices.Changed += () => changed++;

        ModelsOptions options = fixture.Options.Current;

        options.Models.Single().Tuning = new ModelTuning
        {
            Thinking = true,
            Effort = ReasoningEfforts.High
        };

        await fixture.Options.SaveAsync(options);

        Assert.Equal(1, changed);
        Assert.Equal(
            ReasoningEfforts.High,
            choices.Quick(ModelRole.Chat, "anthropic", "claude-opus-5").Effort);

        await fixture.Options.SaveAsync(fixture.Options.Current);

        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task TheEmbeddingPrimaryStartsOutOnTheBundledModelWithNothingConfigured()
    {
        using ModelsFixture fixture = new();

        await fixture.Options.SaveAsync(new ModelsOptions());

        ModelAssignment embedding = fixture.Options.Current.Assignments
            .Single(row => row.Purpose == ModelPurpose.Embedding);

        Assert.True(ModelReferences.IsBuiltinEmbedding(embedding.Primary));
        Assert.False(embedding.Fallback.IsSet);

        foreach (ModelPurpose purpose in new[]
        {
            ModelPurpose.Chat,
            ModelPurpose.Structured,
            ModelPurpose.Polish,
            ModelPurpose.Image,
            ModelPurpose.Rerank
        })
        {
            Assert.False(fixture.Options.Current.Assignments
                .Single(row => row.Purpose == purpose)
                .Primary
                .IsSet);
        }
    }

    [Fact]
    public async Task TheBundledEmbeddingSurvivesARereadEvenThoughNoEndpointServesIt()
    {
        using ModelsFixture fixture = new();

        await fixture.Options.SaveAsync(new ModelsOptions
        {
            Assignments =
            [
                new ModelAssignment
                {
                    Purpose = ModelPurpose.Embedding,
                    Primary = ModelReferences.BuiltinEmbedding()
                }
            ]
        });

        fixture.Options.Forget();

        Assert.True(ModelReferences.IsBuiltinEmbedding(fixture.Options.Current.Assignments
            .Single(row => row.Purpose == ModelPurpose.Embedding)
            .Primary));
        Assert.Empty(fixture.Options.Current.Providers);
        Assert.Empty(fixture.Options.Current.Models);
    }

    [Fact]
    public async Task AnOnlineEmbeddingModelReplacesTheBundledOneAndClearingItGoesBack()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(
            "openai",
            "text-embedding-3-small",
            ModelProtocols.OpenAI,
            string.Empty,
            ModelKind.Embedding);

        ModelsOptions options = fixture.Options.Current;

        options.Assignments.Single(row => row.Purpose == ModelPurpose.Embedding).Primary =
            new ModelReference { ProviderKey = "openai", ModelId = "text-embedding-3-small" };

        await fixture.Options.SaveAsync(options);

        ModelReference chosen = fixture.Options.Current.Assignments
            .Single(row => row.Purpose == ModelPurpose.Embedding)
            .Primary;

        Assert.False(ModelReferences.IsBuiltinEmbedding(chosen));
        Assert.Equal(("openai", "text-embedding-3-small"), (chosen.ProviderKey, chosen.ModelId));

        ModelsOptions cleared = fixture.Options.Current;

        cleared.Assignments.Single(row => row.Purpose == ModelPurpose.Embedding).Primary = new ModelReference();

        await fixture.Options.SaveAsync(cleared);

        Assert.True(ModelReferences.IsBuiltinEmbedding(fixture.Options.Current.Assignments
            .Single(row => row.Purpose == ModelPurpose.Embedding)
            .Primary));
    }

    [Fact]
    public async Task AnOnlineEmbeddingModelThatGotDisabledFallsBackToTheBundledOne()
    {
        using ModelsFixture fixture = new();

        await fixture.Options.SaveAsync(new ModelsOptions
        {
            Providers = [new ProviderRow { Key = "openai", IsEnabled = true }],
            Models =
            [
                new ModelRow
                {
                    ProviderKey = "openai",
                    Id = "text-embedding-3-small",
                    Kind = ModelKind.Embedding,
                    IsEnabled = false
                }
            ],
            Assignments =
            [
                new ModelAssignment
                {
                    Purpose = ModelPurpose.Embedding,
                    Primary = new ModelReference
                    {
                        ProviderKey = "openai",
                        ModelId = "text-embedding-3-small"
                    }
                }
            ]
        });

        Assert.True(ModelReferences.IsBuiltinEmbedding(fixture.Options.Current.Assignments
            .Single(row => row.Purpose == ModelPurpose.Embedding)
            .Primary));
    }

    [Fact]
    public void OptionsAreWrittenWhileTheCallingThreadStaysBlocked()
    {
        using ModelsFixture fixture = new();

        CountingJsonStore json = new();
        ModelsOptionsStore store = new(fixture.Paths, json);

        int callingThread = Environment.CurrentManagedThreadId;

        Blocking.Wait(store.SaveAsync(new ModelsOptions
        {
            Providers = [new ProviderRow { Key = "deepseek", ConcurrencyLimit = 4 }]
        }));

        Assert.NotEqual(callingThread, Assert.Single(json.WriteThreads));
        Assert.Equal(4, Assert.Single(store.Current.Providers).ConcurrencyLimit);
    }
}
