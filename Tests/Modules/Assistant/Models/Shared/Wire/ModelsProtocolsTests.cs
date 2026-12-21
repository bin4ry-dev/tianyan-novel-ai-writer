using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsProtocolsTests
{
    [Fact]
    public void EveryProtocolIsUniqueAndKnowsWhereItsModelCatalogLives()
    {
        string[] keys = [.. ModelProtocols.All.Select(protocol => protocol.Key)];

        Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(ModelProtocols.OpenAI, ModelProtocols.Default.Key);

        foreach (ModelProtocol protocol in ModelProtocols.All)
        {
            Assert.StartsWith("/", protocol.ModelsPath, StringComparison.Ordinal);
            Assert.NotEqual(string.Empty, protocol.ChatPath);
            Assert.NotEqual(string.Empty, protocol.KeyHeader);
            Assert.NotEqual(string.Empty, protocol.Title);
            Assert.Same(protocol, ModelProtocols.Find(protocol.Key));
        }
    }

    [Fact]
    public void TheFourMainstreamProtocolsAreAllSelectable()
    {
        Assert.Equal(
            [ModelProtocols.OpenAI, ModelProtocols.Responses, ModelProtocols.Anthropic, ModelProtocols.Gemini],
            ModelProtocols.All.Select(protocol => protocol.Key).ToArray());
    }

    [Fact]
    public void EachProtocolAuthenticatesTheWayItsVendorDocumentsIt()
    {
        using HttpRequestMessage openAI = Protocol(ModelProtocols.OpenAI)
            .ListRequest("https://relay.example.com/v1/", "k", []);

        Assert.Equal("https://relay.example.com/v1/models", openAI.RequestUri?.ToString());
        Assert.Equal("Bearer k", openAI.Headers.GetValues("Authorization").Single());

        using HttpRequestMessage anthropic = Protocol(ModelProtocols.Anthropic)
            .ListRequest("https://relay.example.com", "k", []);

        Assert.Equal("https://relay.example.com/v1/models", anthropic.RequestUri?.ToString());
        Assert.Equal("k", anthropic.Headers.GetValues("x-api-key").Single());
        Assert.NotEmpty(anthropic.Headers.GetValues("anthropic-version"));

        using HttpRequestMessage gemini = Protocol(ModelProtocols.Gemini)
            .ListRequest("https://relay.example.com/v1beta", "k", []);

        Assert.Equal("https://relay.example.com/v1beta/models", gemini.RequestUri?.ToString());
        Assert.Equal("k", gemini.Headers.GetValues("x-goog-api-key").Single());
    }

    [Fact]
    public void EachProtocolDeclaresWhichKindsOfModelItCanServe()
    {
        ModelProtocol openAI = Protocol(ModelProtocols.OpenAI);
        ModelProtocol responses = Protocol(ModelProtocols.Responses);
        ModelProtocol anthropic = Protocol(ModelProtocols.Anthropic);
        ModelProtocol gemini = Protocol(ModelProtocols.Gemini);

        Assert.All(
            ModelKinds.All,
            kind =>
            {
                Assert.True(openAI.Serves(kind), kind.ToString());
                Assert.True(responses.Serves(kind), kind.ToString());
            });

        Assert.True(anthropic.Serves(ModelKind.Chat));
        Assert.False(anthropic.Serves(ModelKind.Embedding));
        Assert.False(anthropic.Serves(ModelKind.Image));
        Assert.False(anthropic.Serves(ModelKind.Rerank));

        Assert.True(gemini.Serves(ModelKind.Chat));
        Assert.True(gemini.Serves(ModelKind.Embedding));
        Assert.False(gemini.Serves(ModelKind.Image));
        Assert.False(gemini.Serves(ModelKind.Rerank));

        Assert.Equal("https://api.siliconflow.cn/v1/rerank", openAI.RerankUrl("https://api.siliconflow.cn/v1/"));
    }

    [Fact]
    public void EveryPurposeAsksForExactlyOneKindOfModel()
    {
        Assert.Equal(ModelKind.Chat, ModelPurposes.KindOf(ModelPurpose.Chat));
        Assert.Equal(ModelKind.Chat, ModelPurposes.KindOf(ModelPurpose.Structured));
        Assert.Equal(ModelKind.Chat, ModelPurposes.KindOf(ModelPurpose.Polish));
        Assert.Equal(ModelKind.Embedding, ModelPurposes.KindOf(ModelPurpose.Embedding));
        Assert.Equal(ModelKind.Image, ModelPurposes.KindOf(ModelPurpose.Image));
        Assert.Equal(ModelKind.Rerank, ModelPurposes.KindOf(ModelPurpose.Rerank));
    }

    [Fact]
    public void AnEmptyKeyNeverBecomesAnEmptyAuthorizationHeader()
    {
        using HttpRequestMessage request = Protocol(ModelProtocols.OpenAI)
            .ListRequest("https://relay.example.com/v1", "   ", []);

        Assert.False(request.Headers.Contains("Authorization"));
    }

    [Fact]
    public void TheEndpointsOwnHeadersRideAlongWithEveryRequest()
    {
        ProtocolHeader[] extra = [new ProtocolHeader("X-Gateway", "alpha")];

        using HttpRequestMessage listing = Protocol(ModelProtocols.OpenAI)
            .ListRequest("https://relay.example.com/v1", "k", extra);

        Assert.Equal("alpha", listing.Headers.GetValues("X-Gateway").Single());

        using HttpRequestMessage chat = Protocol(ModelProtocols.OpenAI)
            .ChatRequest("https://relay.example.com/v1", string.Empty, "k", "gpt-5.6", extra);

        Assert.Equal("alpha", chat.Headers.GetValues("X-Gateway").Single());
    }

    [Fact]
    public void AChatPathTheUserTypedWinsOverTheProtocolDefault()
    {
        ModelProtocol openAI = Protocol(ModelProtocols.OpenAI);

        Assert.Equal(
            "https://relay.example.com/v1/chat/completions",
            openAI.ChatUrl("https://relay.example.com/v1/", string.Empty, "gpt-5.6"));

        Assert.Equal(
            "https://relay.example.com/openai/deployments/chat",
            openAI.ChatUrl("https://relay.example.com", "openai/deployments/chat", "gpt-5.6"));
    }

    [Fact]
    public void TheGeminiChatPathCarriesTheModelIdInsideIt()
    {
        Assert.Equal(
            "https://relay.example.com/v1beta/models/gemini-3-7-flash:streamGenerateContent",
            Protocol(ModelProtocols.Gemini)
                .ChatUrl("https://relay.example.com/v1beta", string.Empty, "gemini-3-7-flash"));
    }

    [Fact]
    public async Task TheChatProbeSendsTheSmallestRequestEachProtocolAccepts()
    {
        using HttpRequestMessage messages = Protocol(ModelProtocols.Anthropic)
            .ChatRequest("https://relay.example.com", string.Empty, "k", "claude-opus-5", []);

        Assert.Equal(HttpMethod.Post, messages.Method);
        Assert.Equal("https://relay.example.com/v1/messages", messages.RequestUri?.ToString());

        string body = await Body(messages);

        Assert.Contains("\"model\":\"claude-opus-5\"", body, StringComparison.Ordinal);
        Assert.Contains("\"max_tokens\":", body, StringComparison.Ordinal);

        using HttpRequestMessage contents = Protocol(ModelProtocols.Gemini)
            .ChatRequest("https://relay.example.com/v1beta", string.Empty, "k", "gemini-3-7-flash", []);

        string gemini = await Body(contents);

        Assert.Contains("\"contents\":", gemini, StringComparison.Ordinal);
        Assert.Contains("\"maxOutputTokens\":", gemini, StringComparison.Ordinal);

        using HttpRequestMessage input = Protocol(ModelProtocols.Responses)
            .ChatRequest("https://api.openai.com/v1", string.Empty, "k", "gpt-5.6", []);

        Assert.Equal("https://api.openai.com/v1/responses", input.RequestUri?.ToString());

        string responses = await Body(input);

        Assert.Contains("\"input\":", responses, StringComparison.Ordinal);
        Assert.Contains("\"max_output_tokens\":", responses, StringComparison.Ordinal);
        Assert.DoesNotContain("\"messages\":", responses, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOpenAIShapeIsReadAndRepeatedIdsCollapse()
    {
        IReadOnlyList<string> ids = Read("{\"data\":[{\"id\":\"a\"},{\"id\":\"A\"},{\"id\":\"b\"}]}");

        Assert.Equal(["a", "b"], ids);
    }

    [Fact]
    public void TheGeminiShapeIsReadAndThePathPrefixIsDropped()
    {
        IReadOnlyList<string> ids = Read(
            "{\"models\":[{\"name\":\"models/gemini-3-5-flash\"},{\"name\":\"models/embedding-001\"}]}");

        Assert.Equal(["gemini-3-5-flash", "embedding-001"], ids);
    }

    [Fact]
    public void ADocumentThatCarriesNoModelCatalogReadsAsEmptySoThePageCanSaySo()
    {
        Assert.Empty(Read("{\"object\":\"list\"}"));
        Assert.Empty(Read("{}"));
    }

    [Fact]
    public void EachCatalogReplyIsToldApartBeforeAnyoneBlamesTheProtocol()
    {
        Assert.Equal(ModelListShape.Listed, ModelProtocols.ReadList("{\"data\":[{\"id\":\"a\"}]}").Shape);

        Assert.Equal(
            ModelListShape.Empty,
            ModelProtocols.ReadList("{\"success\":true,\"data\":[],\"object\":\"list\"}").Shape);
        Assert.Equal(
            ModelListShape.Empty,
            ModelProtocols.ReadList("{\"data\":[],\"first_id\":\"\",\"has_more\":false,\"last_id\":\"\"}").Shape);
        Assert.Equal(
            ModelListShape.Empty,
            ModelProtocols.ReadList("{\"models\":[],\"nextPageToken\":null}").Shape);

        Assert.Equal(
            ModelListShape.Page,
            ModelProtocols.ReadList("\r\n  <!doctype html><html><head></head></html>").Shape);

        ModelListReply refused = ModelProtocols.ReadList("{\"success\":false,\"message\":\"get user group failed\"}");

        Assert.Equal(ModelListShape.Refused, refused.Shape);
        Assert.Equal("get user group failed", refused.Message);

        Assert.Equal(ModelListShape.Foreign, ModelProtocols.ReadList("{\"choices\":[]}").Shape);
        Assert.Equal(ModelListShape.Foreign, ModelProtocols.ReadList("{\"object\":\"list\"}").Shape);
        Assert.Equal(ModelListShape.Foreign, ModelProtocols.ReadList("null").Shape);
    }

    [Fact]
    public void ACatalogBodyThatIsNeitherJsonNorAPageStillThrowsForTheCallerToReport()
    {
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => ModelProtocols.ReadList("Invalid token"));
    }

    [Fact]
    public void AutoIsSelectableButNeverAWireProtocol()
    {
        Assert.Contains(ModelProtocols.AutoChoice, ModelProtocols.Selectable);
        Assert.Same(ModelProtocols.AutoChoice, ModelProtocols.Find(ModelProtocols.Auto));
        Assert.DoesNotContain(ModelProtocols.Auto, ModelProtocols.All.Select(protocol => protocol.Key));
        Assert.False(ModelProtocols.IsReal(ModelProtocols.Auto));
        Assert.Equal(ModelProtocols.AutoChoice.Key, ModelProtocols.Selectable[0].Key);
    }

    [Fact]
    public void EndpointTypesFromAGatewayNormalizeToOurFourProtocols()
    {
        Assert.Equal(ModelProtocols.Anthropic, ModelProtocols.Normalize("anthropic"));
        Assert.Equal(ModelProtocols.Anthropic, ModelProtocols.Normalize("Anthropic:Messages"));
        Assert.Equal(ModelProtocols.Gemini, ModelProtocols.Normalize("gemini"));
        Assert.Equal(ModelProtocols.Responses, ModelProtocols.Normalize("openai-response"));
        Assert.Equal(ModelProtocols.OpenAI, ModelProtocols.Normalize("openai"));
        Assert.Null(ModelProtocols.Normalize("something-else"));
        Assert.Null(ModelProtocols.Normalize(string.Empty));
    }

    [Fact]
    public void AModelIdIsRoutedToItsNativeProtocolWhenTheGatewayStaysSilent()
    {
        Assert.Equal(ModelProtocols.Anthropic, ModelProtocols.Infer("claude-opus-4-8"));
        Assert.Equal(ModelProtocols.Gemini, ModelProtocols.Infer("gemini-3-pro"));
        Assert.Equal(ModelProtocols.OpenAI, ModelProtocols.Infer("gemini-embedding-001"));
        Assert.Equal(ModelProtocols.OpenAI, ModelProtocols.Infer("gpt-5.6"));
        Assert.Equal(ModelProtocols.OpenAI, ModelProtocols.Infer("deepseek-v4"));
        Assert.Null(ModelProtocols.Infer("something-nobody-knows"));
    }

    [Fact]
    public void ResolveHonoursAnExplicitEndpointProtocolThenTheModelThenTheId()
    {
        Assert.Equal(
            ModelProtocols.Anthropic,
            ModelProtocols.Resolve(ModelProtocols.Anthropic, string.Empty, "gpt-5.6"));

        Assert.Equal(
            ModelProtocols.Gemini,
            ModelProtocols.Resolve(ModelProtocols.Auto, ModelProtocols.Gemini, "gpt-5.6"));

        Assert.Equal(
            ModelProtocols.Anthropic,
            ModelProtocols.Resolve(ModelProtocols.Auto, string.Empty, "claude-opus-4-8"));

        Assert.Equal(
            ModelProtocols.OpenAI,
            ModelProtocols.Resolve(ModelProtocols.Auto, string.Empty, "mystery-model"));
    }

    [Fact]
    public void UnderAutoOneGatewayRootBecomesEachProtocolsExpectedBase()
    {
        Assert.Equal("https://relay.example.com", ModelProtocols.RootOf("https://relay.example.com/v1/"));
        Assert.Equal("https://relay.example.com", ModelProtocols.RootOf("https://relay.example.com/v1beta"));
        Assert.Equal("https://relay.example.com", ModelProtocols.RootOf("https://relay.example.com"));

        Assert.Equal(
            "https://relay.example.com/v1",
            ModelProtocols.BaseFor(ModelProtocols.OpenAI, "https://relay.example.com/v1"));
        Assert.Equal(
            "https://relay.example.com",
            ModelProtocols.BaseFor(ModelProtocols.Anthropic, "https://relay.example.com/v1"));
        Assert.Equal(
            "https://relay.example.com/v1beta",
            ModelProtocols.BaseFor(ModelProtocols.Gemini, "https://relay.example.com/v1"));
    }

    [Fact]
    public void AGatewayThatDeclaresPerModelProtocolsIsReadAlongsideTheIds()
    {
        IReadOnlyList<DiscoveredModel> models = ReadModels(
            "{\"data\":[{\"id\":\"claude-opus-4-8\",\"supported_endpoint_types\":[\"anthropic\",\"openai\"]},"
            + "{\"id\":\"gpt-5.6\",\"supported_endpoint_types\":[\"openai\"]},"
            + "{\"id\":\"deepseek-v4\"}]}");

        Assert.Equal(ModelProtocols.Anthropic, models[0].ProtocolKey);
        Assert.Equal(ModelProtocols.OpenAI, models[1].ProtocolKey);
        Assert.Equal(string.Empty, models[2].ProtocolKey);
    }

    private static ModelProtocol Protocol(string key)
    {
        return ModelProtocols.Find(key) ?? throw new InvalidOperationException(key);
    }

    private static async Task<string> Body(HttpRequestMessage request)
    {
        return request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(CancellationToken.None);
    }

    private static IReadOnlyList<string> Read(string body)
    {
        return [.. ReadModels(body).Select(model => model.Id)];
    }

    private static IReadOnlyList<DiscoveredModel> ReadModels(string body)
    {
        return ModelProtocols.ReadList(body).Models;
    }
}
