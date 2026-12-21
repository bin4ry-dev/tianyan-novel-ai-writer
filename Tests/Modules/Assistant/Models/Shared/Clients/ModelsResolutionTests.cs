using System.Linq;
using global::TY.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsResolutionTests
{
    [Fact]
    public void ArtifactValuesWinWhenTheUserHasNotTouchedTheRow()
    {
        ModelResolver resolver = Resolver();

        ModelProfile profile = resolver.Resolve(new ModelRow
        {
            ProviderKey = "deepseek",
            Id = "deepseek-v4-pro",
            Context = 1_024,
            MaxOutput = 256
        });

        Assert.Equal(ModelSource.Artifact, profile.Source);
        Assert.True(profile.Context >= 1_000_000);
        Assert.True(profile.Tools);
        Assert.True(profile.SupportsReasoning);
        Assert.True(profile.CanTurnOffReasoning);
    }

    [Fact]
    public void ANonChatKindNeverClaimsToStreamAndTheUserCanStillOverrideIt()
    {
        ModelResolver resolver = Resolver();

        Assert.False(resolver.Resolve(new ModelRow
        {
            ProviderKey = "openai",
            Id = "text-embedding-3-small",
            Kind = ModelKind.Embedding
        }).Streaming);

        Assert.True(resolver.Resolve(new ModelRow
        {
            ProviderKey = "deepseek",
            Id = "deepseek-v4-pro",
            Kind = ModelKind.Chat
        }).Streaming);

        ModelProfile edited = resolver.Resolve(new ModelRow
        {
            ProviderKey = "deepseek",
            Id = "deepseek-v4-pro",
            Kind = ModelKind.Chat,
            IsUserEdited = true,
            Streaming = false
        });

        Assert.False(edited.Streaming);
        Assert.Equal(ModelSource.UserEdited, edited.Source);
    }

    [Fact]
    public void TheUserRowWinsOverEverythingElse()
    {
        ModelResolver resolver = Resolver();

        ModelProfile profile = resolver.Resolve(new ModelRow
        {
            ProviderKey = "deepseek",
            Id = "deepseek-v4-pro",
            Context = 64_000,
            MaxOutput = 4_096,
            Tools = false,
            Vision = true,
            Temperature = TemperatureSupport.No,
            IsUserEdited = true
        });

        Assert.Equal(ModelSource.UserEdited, profile.Source);
        Assert.Equal(64_000, profile.Context);
        Assert.False(profile.Tools);
        Assert.True(profile.Vision);
        Assert.Equal(TemperatureSupport.No, profile.Temperature);
    }

    [Fact]
    public void AModelMissingFromTheArtifactFallsBackToItsSeries()
    {
        ModelResolver resolver = Resolver();

        ModelProfile profile = resolver.Resolve(new ModelRow
        {
            ProviderKey = ModelsFixture.CustomKey,
            Id = "claude-opus-9-preview",
            Kind = ModelKind.Chat
        });

        Assert.Equal(ModelSource.Family, profile.Source);
        Assert.Equal(1_000_000, profile.Context);
        Assert.True(profile.Tools);
        Assert.True(profile.SupportsReasoning);
    }

    [Fact]
    public void ARelayEndpointResolvesTheSameKnobsAsTheOfficialOneForAKnownModel()
    {
        ModelResolver resolver = Resolver();

        ModelProfile official = resolver.Resolve(new ModelRow
        {
            ProviderKey = "anthropic",
            Id = "claude-opus-4-8"
        });

        ModelProfile relayed = resolver.Resolve(new ModelRow
        {
            ProviderKey = ModelsFixture.CustomKey,
            Id = "claude-opus-4-8"
        });

        Assert.Equal(official.SelectableEfforts, relayed.SelectableEfforts);
        Assert.Contains(ReasoningEfforts.Max, relayed.SelectableEfforts);
        Assert.Contains(ReasoningEfforts.ExtraHigh, relayed.SelectableEfforts);
        Assert.Equal(official.SupportsFast, relayed.SupportsFast);
        Assert.True(relayed.SupportsFast);
    }

    [Fact]
    public void AnUnknownSeriesIsMarkedUnknownSoThePageCanAskTheUser()
    {
        ModelResolver resolver = Resolver();

        ModelProfile profile = resolver.Resolve(new ModelRow
        {
            ProviderKey = ModelsFixture.CustomKey,
            Id = "our-own-private-model",
            Kind = ModelKind.Chat
        });

        Assert.Equal(ModelSource.Unknown, profile.Source);
        Assert.Equal(ModelFamilies.UnknownContext, profile.Context);
        Assert.False(profile.Tools);
        Assert.False(profile.SupportsReasoning);
    }

    [Fact]
    public void EffortChoicesNeverExceedWhatTheModelActuallyAccepts()
    {
        ModelResolver resolver = Resolver();

        ModelProfile pro = resolver.Resolve(new ModelRow { ProviderKey = "deepseek", Id = "deepseek-v4-pro" });

        Assert.Equal(["low", "high", "max"], pro.SelectableEfforts);
        Assert.All(pro.SelectableEfforts, effort => Assert.True(ReasoningEfforts.IsKnown(effort)));
    }

    [Fact]
    public void MaxAndMinimalNeedTheRawValueBecauseTheOfficialEnumHasNoMember()
    {
        Assert.True(ReasoningEfforts.NeedsRawValue(ReasoningEfforts.Max));
        Assert.True(ReasoningEfforts.NeedsRawValue(ReasoningEfforts.Minimal));
        Assert.False(ReasoningEfforts.NeedsRawValue(ReasoningEfforts.High));
        Assert.Equal(6, ReasoningEfforts.Vocabulary.Count);
        Assert.DoesNotContain(ReasoningEfforts.Off, ReasoningEfforts.Vocabulary);
    }

    [Theory]
    [InlineData(ModelProtocols.Anthropic, "claude-sonnet-4-5", ReasoningDialect.Budget)]
    [InlineData(ModelProtocols.Anthropic, "claude-next-4-6", ReasoningDialect.Effort)]
    [InlineData(ModelProtocols.Anthropic, "claude-unknown-9-preview", ReasoningDialect.Effort)]
    [InlineData(ModelProtocols.Gemini, "gemini-2.5-pro", ReasoningDialect.Budget)]
    [InlineData(ModelProtocols.Gemini, "gemini-3.1-pro", ReasoningDialect.Effort)]
    public void NativeReasoningFallbackUsesFamiliesAndVersionThresholds(
        string protocol,
        string id,
        ReasoningDialect expected)
    {
        Assert.Equal(expected, ReasoningDialects.Infer(protocol, id));
    }

    [Theory]
    [InlineData(ModelProtocols.OpenAI, "claude-next-9")]
    [InlineData(ModelProtocols.Anthropic, "other-model-4-6")]
    [InlineData(ModelProtocols.Gemini, "gemini-latest")]
    public void NativeReasoningFallbackLeavesUnrecognizedShapesUnknown(string protocol, string id)
    {
        Assert.Null(ReasoningDialects.Infer(protocol, id));
    }

    [Theory]
    [InlineData(ModelProtocols.Anthropic, "[福利]claude-sonnet-4-5", ReasoningDialect.Budget)]
    [InlineData(ModelProtocols.Anthropic, "free:claude-opus-5", ReasoningDialect.Effort)]
    [InlineData(ModelProtocols.Anthropic, "azure-claude-opus-4-5-高速", ReasoningDialect.Budget)]
    [InlineData(ModelProtocols.Gemini, "[限时]gemini-2.5-pro", ReasoningDialect.Budget)]
    [InlineData(ModelProtocols.Gemini, "relay-gemini-3.1-pro-preview", ReasoningDialect.Effort)]
    public void ARelayPrefixDoesNotHideTheGenerationSoTheWireShapeStaysRight(
        string protocol,
        string id,
        ReasoningDialect expected)
    {
        Assert.Equal(expected, ReasoningDialects.Infer(protocol, id));
    }

    [Theory]
    [InlineData("[福利]claude-opus-9-preview", "opus")]
    [InlineData("free:claude-opus-9", "opus")]
    [InlineData("【限时】gemini-9-flash", "gemini")]
    [InlineData("(2折)glm-9-air", "glm")]
    public void ADecoratedIdOutsideTheArtifactStillLandsOnItsSeries(string id, string word)
    {
        ModelFamily? family = ModelFamilies.Match(id);

        Assert.NotNull(family);
        Assert.Equal(word, family.Word);
        Assert.NotEqual(ModelFamilies.UnknownContext, ModelFamilies.Fallback(id, ModelKind.Chat).Context);
    }

    [Fact]
    public void ADecoratedRelayModelResolvesToRealNumbersInsteadOfTheUnknownFallback()
    {
        ModelResolver resolver = Resolver();

        ModelProfile decorated = resolver.Resolve(new ModelRow
        {
            ProviderKey = ModelsFixture.CustomKey,
            Id = "[福利]gemini-3.8-flash",
            Kind = ModelKind.Chat
        });

        Assert.Equal(ModelSource.Artifact, decorated.Source);
        Assert.NotEqual(ModelFamilies.UnknownContext, decorated.Context);
        Assert.Equal(1_048_576, decorated.Context);
        Assert.True(decorated.Tools);
    }

    [Fact]
    public void BundledDialectBeatsTheFallbackAndAStoredOverrideBeatsBoth()
    {
        ModelResolver resolver = Resolver();

        ModelProfile bundled = resolver.Resolve(new ModelRow
        {
            ProviderKey = "anthropic",
            Id = "claude-opus-4-5"
        }, ModelProtocols.Anthropic);

        ModelProfile overridden = resolver.Resolve(new ModelRow
        {
            ProviderKey = "anthropic",
            Id = "claude-opus-4-5",
            Dialect = ReasoningDialect.Effort
        }, ModelProtocols.Anthropic);

        Assert.Equal(ReasoningDialect.Budget, bundled.Dialect);
        Assert.Equal(ReasoningDialect.Effort, overridden.Dialect);
    }

    [Fact]
    public void ProtocolFallbackIsAppliedOnlyWhenAClientIsBeingResolved()
    {
        ModelResolver resolver = Resolver();
        ModelRow row = new()
        {
            ProviderKey = ModelsFixture.CustomKey,
            Id = "claude-next-9-preview"
        };

        Assert.Null(resolver.Resolve(row).Dialect);
        Assert.Equal(
            ReasoningDialect.Effort,
            resolver.Resolve(row, ModelProtocols.Anthropic).Dialect);
    }

    [Fact]
    public void TheMaterialBudgetHasOnlyOneSourceNowSoTheResolverNoLongerComputesIt()
    {
        Assert.Null(typeof(ModelResolver).GetMethod("Budget"));
    }

    [Theory]
    [InlineData(ModelProtocols.Anthropic, CacheDialect.Anthropic)]
    [InlineData(ModelProtocols.Gemini, CacheDialect.Gemini)]
    [InlineData(ModelProtocols.OpenAI, CacheDialect.Auto)]
    [InlineData(ModelProtocols.Responses, CacheDialect.Auto)]
    [InlineData("", CacheDialect.None)]
    public void TheCacheDialectFollowsTheWireProtocol(string protocol, CacheDialect expected)
    {
        Assert.Equal(expected, CacheDialects.ForProtocol(protocol));
    }

    [Fact]
    public void ResolvingAgainstAWireProtocolStampsTheCacheDialectOntoTheProfile()
    {
        ModelResolver resolver = Resolver();

        ModelProfile anthropic = resolver.Resolve(
            new ModelRow { ProviderKey = "anthropic", Id = "claude-opus-4-8" },
            ModelProtocols.Anthropic);

        ModelProfile bare = resolver.Resolve(
            new ModelRow { ProviderKey = "anthropic", Id = "claude-opus-4-8" });

        Assert.Equal(CacheDialect.Anthropic, anthropic.Cache);
        Assert.Equal(CacheDialect.None, bare.Cache);
    }

    private static ModelResolver Resolver()
    {
        return new ModelResolver(new ModelCatalog(new RecordingLogger<ModelCatalog>()));
    }
}
