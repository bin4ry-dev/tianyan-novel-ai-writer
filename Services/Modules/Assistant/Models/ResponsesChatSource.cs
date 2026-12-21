using System.Net.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Models;

public sealed class ResponsesChatSource : IChatClientSource, IEmbeddingSource, IImageSource, IRerankSource
{
    private readonly ILogger<ResponsesChatSource> _logger;

    public ResponsesChatSource(ILogger<ResponsesChatSource> logger)
    {
        _logger = logger;
    }

    public string ProtocolKey => ModelProtocols.Responses;

    public IChatClient CreateChat(ModelEndpoint endpoint, HttpClient client)
    {
#pragma warning disable OPENAI001
        return new EndpointFaultChatClient(
            new OpenAIReasoningChatClient(
                OpenAIEndpoint.Create(endpoint, client).GetResponsesClient().AsIChatClient(endpoint.ModelId),
                endpoint.Reasoning,
                endpoint.Fast),
            failure => EndpointFaults.FromOpenAI(failure, endpoint.ApiKey));
#pragma warning restore OPENAI001
    }

    public IEmbeddingGenerator<string, Embedding<float>> CreateEmbedding(ModelEndpoint endpoint, HttpClient client)
    {
        return OpenAIEndpoint.Create(endpoint, client).GetEmbeddingClient(endpoint.ModelId).AsIEmbeddingGenerator();
    }

    public IImageClient CreateImage(ModelEndpoint endpoint, HttpClient client)
    {
        return new OpenAIImageClient(OpenAIEndpoint.Create(endpoint, client).GetImageClient(endpoint.ModelId));
    }

    public IRerankClient CreateRerank(ModelEndpoint endpoint, HttpClient client)
    {
        return new OpenAIRerankClient(endpoint, client, _logger);
    }
}
