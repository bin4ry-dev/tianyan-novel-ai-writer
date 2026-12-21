using System;
using System.Collections.Generic;
using System.Linq;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsCatalogTests
{
    [Theory]
    [InlineData("claude-opus-5")]
    [InlineData("anthropic/claude-opus-5")]
    [InlineData("Claude-Opus-5")]
    [InlineData("claude-opus-5:free")]
    [InlineData("claude-opus-5@20260501")]
    [InlineData("claude-opus-5-20260501")]
    public void EveryWrittenFormOfTheSameModelNormalizesToOneKey(string id)
    {
        Assert.Equal("claude-opus-5", ModelIdNormalizer.Normalize(id));
    }

    [Theory]
    [InlineData("qwen3.8-max", "qwen3-8-max")]
    [InlineData("doubao-seed-2-1-pro-260628", "doubao-seed-2-1-pro")]
    [InlineData("deepseek-v4-pro:free", "deepseek-v4-pro")]
    [InlineData("Qwen/Qwen3-32B-fp8", "qwen3-32b")]
    public void VersionSeparatorsDatesAndQuantizationAreFolded(string id, string expected)
    {
        Assert.Equal(expected, ModelIdNormalizer.Normalize(id));
    }

    [Theory]
    [InlineData("[福利]gemini-3.8-flash", "gemini-3-8-flash")]
    [InlineData("【限时】claude-opus-5", "claude-opus-5")]
    [InlineData("免费 deepseek-v4-pro", "deepseek-v4-pro")]
    [InlineData("claude-opus-5（高速）", "claude-opus-5")]
    public void RelayDecorationsAreSeparatorsSoTheModelNameSurvives(string id, string expected)
    {
        Assert.Equal(expected, ModelIdNormalizer.Normalize(id));
    }

    [Theory]
    [InlineData("[福利]gemini-3.8-flash", "gemini-3-8-flash")]
    [InlineData("azure-gemini-3.8-flash-v2", "gemini-3-8-flash")]
    [InlineData("[福利]claude-opus-5-高速", "claude-opus-5")]
    [InlineData("openai/gpt-5.6-plus-relay", "gpt-5-6")]
    [InlineData("(2折)glm-5.3", "glm-5-3")]
    [InlineData("free:claude-opus-5", "claude-opus-5")]
    public void DecoratedRelayIdsStillFindTheirFactsInsteadOfFallingToUnknown(string id, string expected)
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        ModelFacts? facts = catalog.FindFacts(id);

        Assert.NotNull(facts);
        Assert.Equal(expected, facts.Key);
        Assert.NotEqual(ModelFamilies.UnknownContext, facts.Context);
    }

    [Fact]
    public void ADecoratedIdKeepsItsOwnGenerationBecauseLongerRunsAreTriedFirst()
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        ModelFacts? newer = catalog.FindFacts("[福利]glm-5.3-高速");
        ModelFacts? older = catalog.FindFacts("[福利]glm-5-高速");

        Assert.NotNull(newer);
        Assert.NotNull(older);
        Assert.Equal("glm-5-3", newer.Key);
        Assert.Equal("glm-5", older.Key);
        Assert.True(newer.Context > older.Context);
    }

    [Fact]
    public void ADecoratedIdAlsoFindsItsProviderRowSoTheReasoningKnobsComeBack()
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        ModelServing? plain = catalog.FindServing("google", "gemini-3.8-flash");
        ModelServing? decorated = catalog.FindServing("google", "[福利]gemini-3.8-flash");

        Assert.NotNull(plain);
        Assert.NotNull(decorated);
        Assert.Same(plain, decorated);
        Assert.NotEmpty(decorated.Controls);
        Assert.Equal(ReasoningDialect.Effort, decorated.Dialect);
    }

    [Theory]
    [InlineData("our-own-private-model")]
    [InlineData("完全没见过的模型")]
    [InlineData("a-model")]
    [InlineData("text-embed-alias")]
    public void APrivateIdNeverBorrowsSomeoneElsesRowJustBecauseTwoWordsOverlap(string id)
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        Assert.Null(catalog.FindFacts(id));
    }

    [Fact]
    public void TheGeneratorKeysAndTheRuntimeNormalizerAgreeOnEveryRowInTheArtifact()
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        List<string> disagreed = [];

        foreach ((string providerKey, IReadOnlyList<ModelServing> servings) in catalog.Artifact.Servings)
        {
            foreach (ModelServing serving in servings)
            {
                string computed = ModelIdNormalizer.Normalize(serving.Id);

                if (!string.Equals(computed, serving.Key, StringComparison.OrdinalIgnoreCase))
                {
                    disagreed.Add($"{providerKey} {serving.Id}：脚本写 {serving.Key}，运行时算 {computed}");
                }
            }
        }

        Assert.Empty(disagreed);
    }

    [Fact]
    public void EveryRowInTheArtifactFindsItselfBackThroughTheSameLookupThePagesUse()
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        List<string> lost = [];

        foreach ((string providerKey, IReadOnlyList<ModelServing> servings) in catalog.Artifact.Servings)
        {
            foreach (ModelServing serving in servings)
            {
                if (!ReferenceEquals(catalog.FindServing(providerKey, serving.Id), serving)
                    && catalog.FindServing(providerKey, serving.Id)?.Key != serving.Key)
                {
                    lost.Add($"{providerKey} {serving.Id} 查不回自己那一行");
                }

                if (catalog.FindFacts(serving.Id) is null)
                {
                    lost.Add($"{providerKey} {serving.Id} 查不到模型层能力");
                }
            }
        }

        Assert.Empty(lost);
    }

    [Fact]
    public void ADecoratedFormOfEveryArtifactIdStillLandsOnTheSameRow()
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        List<string> lost = [];

        foreach ((string providerKey, IReadOnlyList<ModelServing> servings) in catalog.Artifact.Servings)
        {
            foreach (ModelServing serving in servings)
            {
                string decorated = "[福利]" + serving.Id + "-高速";

                if (catalog.FindServing(providerKey, decorated)?.Key != serving.Key)
                {
                    lost.Add($"{providerKey} {decorated} 没落回 {serving.Key}");
                }
            }
        }

        Assert.Empty(lost);
    }

    [Theory]
    [InlineData("bge-reranker-v2-m3", ModelKind.Rerank)]
    [InlineData("Rerank-2-5", ModelKind.Rerank)]
    [InlineData("jina-colbert-v2", ModelKind.Chat)]
    [InlineData("text-embedding-3-small", ModelKind.Embedding)]
    [InlineData("gemini-embedding-2", ModelKind.Embedding)]
    [InlineData("gpt-image-1", ModelKind.Image)]
    [InlineData("dall-e-3", ModelKind.Image)]
    [InlineData("seedream-4-0", ModelKind.Image)]
    [InlineData("qwen-image-plus", ModelKind.Image)]
    [InlineData("deepseek-v4-pro", ModelKind.Chat)]
    [InlineData("claude-opus-5", ModelKind.Chat)]
    public void TheKindIsGuessedFromTheIdWhenNothingElseSaysSo(string id, ModelKind expected)
    {
        Assert.Equal(expected, ModelKinds.Guess(id));
    }

    [Fact]
    public void EveryKindHasADisplayNameAndTheyAreAllDifferent()
    {
        string[] titles = [.. ModelKinds.All.Select(ModelKinds.Title)];

        Assert.Equal(Enum.GetValues<ModelKind>().Length, ModelKinds.All.Count);
        Assert.Equal(titles.Length, titles.Distinct(StringComparer.Ordinal).Count());
        Assert.All(titles, title => Assert.NotEqual(string.Empty, title));
    }

    [Fact]
    public void TheBundledArtifactIsInTheAssemblyAndCarriesBothLayers()
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        ModelArtifact artifact = catalog.Artifact;

        Assert.NotEqual(string.Empty, artifact.Generated);
        Assert.True(artifact.Facts.Count > 100, $"产物只读出 {artifact.Facts.Count} 个模型");
        Assert.True(artifact.Servings.Count >= 10, $"产物只读出 {artifact.Servings.Count} 家厂商");
    }

    [Fact]
    public void ModelFactsComeBackForEveryWrittenFormOfAnId()
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        ModelFacts? direct = catalog.FindFacts("deepseek-v4-pro");
        ModelFacts? prefixed = catalog.FindFacts("deepseek/deepseek-v4-pro");

        Assert.NotNull(direct);
        Assert.Same(direct, prefixed);
        Assert.Equal(ModelKind.Chat, direct.Kind);
        Assert.True(direct.Context >= 1_000_000);
    }

    [Fact]
    public void ReasoningControlsAreAListSoCombinationsSurvive()
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        ModelServing? serving = catalog.FindServing("deepseek", "deepseek-v4-pro");

        Assert.NotNull(serving);
        Assert.Contains(serving.Controls, control => control.Kind == ReasoningControlKind.Toggle);

        IReadOnlyList<string> efforts = ReasoningControls.Efforts(serving.Controls);

        Assert.Contains("high", efforts);
        Assert.Contains("max", efforts);
        Assert.True(ReasoningControls.CanTurnOff(serving.Controls));
    }

    [Fact]
    public void NativeProviderRowsCarryTheirReasoningDialectExplicitly()
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        Assert.Equal(
            ReasoningDialect.Budget,
            catalog.FindServing("anthropic", "claude-opus-4-5")?.Dialect);
        Assert.Equal(
            ReasoningDialect.Effort,
            catalog.FindServing("anthropic", "claude-opus-5")?.Dialect);
        Assert.Equal(
            ReasoningDialect.Budget,
            catalog.FindServing("google", "gemini-2.5-pro")?.Dialect);
        Assert.Equal(
            ReasoningDialect.Effort,
            catalog.FindServing("google", "gemini-3.1-pro-preview")?.Dialect);
        Assert.Null(catalog.FindServing("openai", "gpt-5.6")?.Dialect);
    }

    [Fact]
    public void TemperatureIsRecordedAsARestrictionNotACapability()
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        ModelFacts? flagship = catalog.FindFacts("claude-opus-5");
        ModelFacts? older = catalog.FindFacts("claude-opus-4-6");

        Assert.NotNull(flagship);
        Assert.NotNull(older);
        Assert.Equal(TemperatureSupport.No, flagship.Temperature);
        Assert.Equal(TemperatureSupport.Yes, older.Temperature);
    }

    [Fact]
    public void EmbeddingModelsAreTaggedSoTheyNeverLandInTheChatDropdown()
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        ModelFacts? embedding = catalog.FindFacts("text-embedding-3-large");

        Assert.NotNull(embedding);
        Assert.Equal(ModelKind.Embedding, embedding.Kind);
    }

    [Fact]
    public void ServingLookupFallsBackToTheNormalizedKey()
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        ModelServing? dated = catalog.FindServing("volcengine", "doubao-seed-2-1-pro-999999");

        Assert.NotNull(dated);
        Assert.StartsWith("doubao-seed-2-1-pro", dated.Id, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownProviderYieldsNothingInsteadOfThrowing()
    {
        ModelCatalog catalog = new(new global::TY.Tests.Framework.Common.RecordingLogger<ModelCatalog>());

        Assert.Empty(catalog.Servings("根本不存在的厂商"));
        Assert.Null(catalog.FindServing("根本不存在的厂商", "any"));
        Assert.Null(catalog.FindFacts("根本不存在的模型"));
    }
}
