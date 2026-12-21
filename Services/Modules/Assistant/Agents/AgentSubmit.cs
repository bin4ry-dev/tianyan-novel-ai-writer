using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using TY.Framework.Common.Contracts;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class DomainSubmission
{
    private readonly object _gate = new();

    private JsonElement _taken;

    private JsonElement _schema;

    private bool _has;

    public JsonElement Schema
    {
        get
        {
            lock (_gate)
            {
                return _schema;
            }
        }
    }

    public void Shape(JsonElement schema)
    {
        lock (_gate)
        {
            _schema = schema.ValueKind == JsonValueKind.Object ? schema : default;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _taken = default;
            _has = false;
        }
    }

    public void Capture(JsonElement value)
    {
        lock (_gate)
        {
            _taken = value;
            _has = true;
        }
    }

    public bool TryTake(out JsonElement value)
    {
        lock (_gate)
        {
            value = _has ? _taken : default;

            return _has;
        }
    }
}

public sealed class SubmitFunction : AIFunction
{
    private readonly DomainSubmission _submission;

    private readonly string _description;

    private readonly string _acknowledged;

    private readonly JsonElement _schema;

    public SubmitFunction(JsonElement schema, string description, string acknowledged, DomainSubmission submission)
    {
        _schema = schema;
        _description = description;
        _acknowledged = acknowledged;
        _submission = submission;
    }

    public override string Name => GenerationTools.Submit;

    public override string Description => _description;

    public override JsonElement JsonSchema =>
        _submission.Schema is { ValueKind: JsonValueKind.Object } shaped ? shaped : _schema;

    protected override ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        _submission.Capture(AgentTools.Pack(arguments));

        if (FunctionInvokingChatClient.CurrentContext is { } invoking
            && invoking.FunctionCallIndex == invoking.FunctionCount - 1)
        {
            invoking.Terminate = true;
        }

        return ValueTask.FromResult<object?>(_acknowledged);
    }
}
