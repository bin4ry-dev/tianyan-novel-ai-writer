using System;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OpenAI;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Models;

public sealed class OpenAIChatSource : IChatClientSource, IEmbeddingSource, IImageSource, IRerankSource
{
    private readonly ILogger<OpenAIChatSource> _logger;

    public OpenAIChatSource(ILogger<OpenAIChatSource> logger)
    {
        _logger = logger;
    }

    public string ProtocolKey => ModelProtocols.OpenAI;

    public IChatClient CreateChat(ModelEndpoint endpoint, HttpClient client)
    {
        return new EndpointFaultChatClient(
            new OpenAIReasoningChatClient(
                new OpenAIReasoningReplayChatClient(
                    OpenAIEndpoint.Create(endpoint, client).GetChatClient(endpoint.ModelId).AsIChatClient(),
                    _logger),
                endpoint.Reasoning,
                endpoint.Fast),
            failure => EndpointFaults.FromOpenAI(failure, endpoint.ApiKey));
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

internal static class OpenAIEndpoint
{
    private const string PlaceholderKey = "no-key";

    public static OpenAIClient Create(ModelEndpoint endpoint, HttpClient client)
    {
        OpenAIClientOptions options = new()
        {
            Endpoint = new Uri(endpoint.BaseUrl),
            Transport = new HttpClientPipelineTransport(client),
            NetworkTimeout = ModelIdlePolicy.Backstop(client.Timeout),
            RetryPolicy = new ClientRetryPolicy(0)
        };

        if (endpoint.ChatPath.Length > 0 || endpoint.Headers.Count > 0)
        {
            options.AddPolicy(new EndpointPolicy(endpoint), PipelinePosition.PerCall);
        }

        string key = endpoint.ApiKey.Length > 0 ? endpoint.ApiKey : PlaceholderKey;

        return new OpenAIClient(new ApiKeyCredential(key), options);
    }

    private sealed class EndpointPolicy : PipelinePolicy
    {
        private readonly ModelEndpoint _endpoint;

        public EndpointPolicy(ModelEndpoint endpoint)
        {
            _endpoint = endpoint;
        }

        public override void Process(
            PipelineMessage message,
            IReadOnlyList<PipelinePolicy> pipeline,
            int currentIndex)
        {
            Rewrite(message);

            ProcessNext(message, pipeline, currentIndex);
        }

        public override async ValueTask ProcessAsync(
            PipelineMessage message,
            IReadOnlyList<PipelinePolicy> pipeline,
            int currentIndex)
        {
            Rewrite(message);

            await ProcessNextAsync(message, pipeline, currentIndex);
        }

        private void Rewrite(PipelineMessage message)
        {
            foreach (ProtocolHeader header in _endpoint.Headers)
            {
                message.Request.Headers.Set(header.Name, header.Value);
            }

            if (_endpoint.ChatPath.Length == 0)
            {
                return;
            }

            ModelProtocol? protocol = ModelProtocols.Find(_endpoint.ProtocolKey);

            if (protocol is null
                || message.Request.Uri is not Uri current
                || !current.AbsolutePath.EndsWith(protocol.ChatPath, StringComparison.Ordinal))
            {
                return;
            }

            message.Request.Uri = new Uri(
                protocol.ChatUrl(_endpoint.BaseUrl, _endpoint.ChatPath, _endpoint.ModelId));
        }
    }
}
