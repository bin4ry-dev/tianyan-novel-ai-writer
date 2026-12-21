using System;
using System.Buffers;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OpenAI.Chat;
using ChatMessage = Microsoft.Extensions.AI.ChatMessage;
using WireMessage = OpenAI.Chat.ChatMessage;

namespace TY.Services.Modules.Assistant.Models;

internal sealed class OpenAIReasoningReplayChatClient : DelegatingChatClient
{
    public const string Field = "reasoning_content";

    private static readonly string[] Demands =
    [
        "passed back",
        "pass back",
        "must be passed",
        "is missing",
        "is required",
        "required field"
    ];

    private readonly ILogger _logger;

    private ReasoningReplay _replay = ReasoningReplay.Echo;

    public OpenAIReasoningReplayChatClient(IChatClient inner, ILogger logger)
        : base(inner)
    {
        _logger = logger;
    }

    private enum ReasoningReplay
    {
        Echo,
        Omit,
        Force
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ChatMessage> history = Listed(messages);
        ReasoningReplay replay = _replay;

        try
        {
            return await base.GetResponseAsync(Shaped(history, replay), options, cancellationToken);
        }
        catch (Exception failure) when (TryTurn(failure, history, replay, out ReasoningReplay turned))
        {
            Learn(turned, failure);

            return await base.GetResponseAsync(Shaped(history, turned), options, cancellationToken);
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ChatMessage> history = Listed(messages);
        ReasoningReplay replay = _replay;

        IAsyncEnumerator<ChatResponseUpdate> updates =
            base.GetStreamingResponseAsync(Shaped(history, replay), options, cancellationToken)
                .GetAsyncEnumerator(cancellationToken);

        bool more;

        try
        {
            more = await updates.MoveNextAsync();
        }
        catch (Exception failure) when (TryTurn(failure, history, replay, out ReasoningReplay turned))
        {
            await updates.DisposeAsync();

            Learn(turned, failure);

            updates = base.GetStreamingResponseAsync(Shaped(history, turned), options, cancellationToken)
                .GetAsyncEnumerator(cancellationToken);

            more = await updates.MoveNextAsync();
        }

        try
        {
            while (more)
            {
                yield return updates.Current;

                more = await updates.MoveNextAsync();
            }
        }
        finally
        {
            await updates.DisposeAsync();
        }
    }

    private static IReadOnlyList<ChatMessage> Listed(IEnumerable<ChatMessage> messages)
    {
        return messages as IReadOnlyList<ChatMessage> ?? [.. messages];
    }

    private static bool Replays(IReadOnlyList<ChatMessage> history, ReasoningReplay replay)
    {
        return replay switch
        {
            ReasoningReplay.Force => true,
            ReasoningReplay.Omit => false,
            _ => Carries(history)
        };
    }

    private static bool Carries(IReadOnlyList<ChatMessage> history)
    {
        foreach (ChatMessage message in history)
        {
            if (message.Role != ChatRole.Assistant)
            {
                continue;
            }

            foreach (AIContent content in message.Contents)
            {
                if (content is TextReasoningContent reasoning && !string.IsNullOrWhiteSpace(reasoning.Text))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static IEnumerable<ChatMessage> Shaped(IReadOnlyList<ChatMessage> history, ReasoningReplay replay)
    {
        if (!Replays(history, replay))
        {
            return history;
        }

        List<ChatMessage> shaped = new(history.Count);

        foreach (ChatMessage message in history)
        {
            shaped.Add(message.Role == ChatRole.Assistant ? Replayed(message) : message);
        }

        return shaped;
    }

    private static ChatMessage Replayed(ChatMessage message)
    {
        ChatMessage clean = message.Clone();

        clean.RawRepresentation = null;

        List<WireMessage> converted = [.. new[] { clean }.AsOpenAIChatMessages()];

        if (converted is not [AssistantChatMessage wire])
        {
            return message;
        }

        using JsonDocument shape = JsonDocument.Parse(ModelReaderWriter.Write(wire, ModelReaderWriterOptions.Json).ToMemory());

        if (shape.RootElement.ValueKind != JsonValueKind.Object)
        {
            return message;
        }

        ArrayBufferWriter<byte> buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();

            foreach (JsonProperty property in shape.RootElement.EnumerateObject())
            {
                if (!property.NameEquals(Field))
                {
                    property.WriteTo(writer);
                }
            }

            writer.WriteString(Field, Thought(message));
            writer.WriteEndObject();
        }

        clean.RawRepresentation = ModelReaderWriter.Read<WireMessage>(
            BinaryData.FromBytes(buffer.WrittenMemory),
            ModelReaderWriterOptions.Json);

        return clean;
    }

    private static string Thought(ChatMessage message)
    {
        StringBuilder thought = new();

        foreach (AIContent content in message.Contents)
        {
            if (content is TextReasoningContent reasoning)
            {
                thought.Append(reasoning.Text);
            }
        }

        return thought.ToString();
    }

    private static bool TryTurn(
        Exception failure,
        IReadOnlyList<ChatMessage> history,
        ReasoningReplay replay,
        out ReasoningReplay turned)
    {
        turned = replay;

        if (Spoken(failure) is not bool demanded)
        {
            return false;
        }

        bool replayed = Replays(history, replay);

        if (demanded && !replayed)
        {
            turned = ReasoningReplay.Force;

            return true;
        }

        if (!demanded && replayed)
        {
            turned = ReasoningReplay.Omit;

            return true;
        }

        return false;
    }

    private static bool? Spoken(Exception failure)
    {
        for (Exception? current = failure; current is not null; current = current.InnerException)
        {
            if (!current.Message.Contains(Field, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (string demand in Demands)
            {
                if (current.Message.Contains(demand, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        return null;
    }

    private void Learn(ReasoningReplay turned, Exception failure)
    {
        _replay = turned;

        if (turned == ReasoningReplay.Force)
        {
            _logger.LogWarning(failure, "端点要求回传 reasoning_content，之后每条助手消息都带上这一格再发");

            return;
        }

        _logger.LogWarning(failure, "端点不收 reasoning_content，之后不再回传这一格");
    }
}
