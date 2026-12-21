using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Agents.AI;
using TY.Framework.Common.Contracts;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentPlanCursor
{
    public int Asked { get; set; }

    public int Done { get; set; }

    public int Passed { get; set; }

    public int Rounds { get; set; }

    public int Carried { get; set; }

    public bool Started { get; set; }

    public List<string> Spent { get; set; } = [];

    public string Remark { get; set; } = string.Empty;

    public AgentPlanCursor Copy()
    {
        return new AgentPlanCursor
        {
            Asked = Asked,
            Done = Done,
            Passed = Passed,
            Rounds = Rounds,
            Carried = Carried,
            Started = Started,
            Spent = [.. Spent],
            Remark = Remark
        };
    }
}

public sealed class AgentPlanPendingStep
{
    public string DomainKey { get; set; } = string.Empty;

    public JsonElement Arguments { get; set; }

    public static AgentPlanPendingStep From(AgentPlanStep step)
    {
        return new AgentPlanPendingStep { DomainKey = step.DomainKey, Arguments = step.Arguments.Clone() };
    }

    public AgentPlanStep Step()
    {
        return new AgentPlanStep(DomainKey, Arguments);
    }
}

public sealed class AgentPlanPendingRow
{
    public AgentPlanState State { get; set; }

    public int Asked { get; set; }

    public int Produced { get; set; }

    public int Passed { get; set; }

    public string Reason { get; set; } = string.Empty;

    public static AgentPlanPendingRow From(AgentPlanRow row)
    {
        return new AgentPlanPendingRow
        {
            State = row.State,
            Asked = row.Asked,
            Produced = row.Produced,
            Passed = row.Passed,
            Reason = row.Reason
        };
    }

    public AgentPlanRow Row(AgentPlanStep step)
    {
        return new AgentPlanRow(step, State)
        {
            Asked = Asked,
            Produced = Produced,
            Passed = Passed,
            Reason = Reason,
            Earlier = true
        };
    }
}

public sealed class AgentPlanPending
{
    public string CallId { get; set; } = string.Empty;

    public List<AgentPlanPendingStep> Steps { get; set; } = [];

    public List<AgentPlanPendingRow> Rows { get; set; } = [];

    public int From { get; set; }

    public AgentPlanCursor? Cursor { get; set; }

    [JsonIgnore]
    public IReadOnlyList<AgentPlanStep> Order => [.. Steps.Select(step => step.Step())];

    [JsonIgnore]
    public IReadOnlyList<AgentPlanStep> Remaining => [.. Order.Skip(Math.Clamp(From, 0, Steps.Count))];

    [JsonIgnore]
    public int Ordinal => From + 1;

    public AgentPlanPending Fitted(IAgentDomainSource domains, string workId)
    {
        int from = Math.Clamp(From, 0, Steps.Count);
        IReadOnlyList<AgentPlanStep> fitted = ComposeFunction.Fitted(Remaining, domains, workId, Cursor?.Done ?? 0);
        AgentPlanCursor? cursor = Cursor?.Copy();

        if (cursor is not null
            && fitted.Count > 0
            && fitted[0].Arguments.GetRawText() != Steps[from].Arguments.GetRawText())
        {
            cursor.Started = false;
            cursor.Asked = 0;
        }

        return new AgentPlanPending
        {
            CallId = CallId,
            Steps = [.. Steps.Take(from), .. fitted.Select(AgentPlanPendingStep.From)],
            Rows = Rows,
            From = from,
            Cursor = cursor
        };
    }

    public AgentPlanPending Patched(IReadOnlyList<AgentPlanStep> patches, out int applied)
    {
        List<AgentPlanPendingStep> steps =
        [
            .. Steps.Select(step => new AgentPlanPendingStep
            {
                DomainKey = step.DomainKey,
                Arguments = step.Arguments.Clone()
            })
        ];
        HashSet<int> touched = [];
        int from = Math.Clamp(From, 0, steps.Count);
        AgentPlanCursor? cursor = Cursor?.Copy();

        applied = 0;

        foreach (AgentPlanStep patch in patches)
        {
            for (int index = from; index < steps.Count; index++)
            {
                if (touched.Contains(index)
                    || !string.Equals(steps[index].DomainKey, patch.DomainKey, StringComparison.Ordinal))
                {
                    continue;
                }

                steps[index].Arguments = Overlaid(steps[index].Arguments, patch.Arguments);
                touched.Add(index);
                applied++;

                if (index == from && cursor is not null)
                {
                    cursor.Started = false;
                    cursor.Asked = 0;
                }

                break;
            }
        }

        return new AgentPlanPending
        {
            CallId = CallId,
            Steps = steps,
            Rows = Rows,
            From = From,
            Cursor = cursor
        };
    }

    private static JsonElement Overlaid(JsonElement standing, JsonElement patch)
    {
        if (patch.ValueKind != JsonValueKind.Object)
        {
            return standing;
        }

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();

            if (standing.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in standing.EnumerateObject())
                {
                    if (!patch.TryGetProperty(property.Name, out _))
                    {
                        property.WriteTo(writer);
                    }
                }
            }

            foreach (JsonProperty property in patch.EnumerateObject())
            {
                property.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(AgentPlanPending))]
internal sealed partial class AgentPlanPendingJson : JsonSerializerContext
{
}

public static class AgentPlanPendings
{
    public const string StateKey = "TY.Agents.Plan";

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = AgentPlanPendingJson.Default
    };

    public static AgentPlanPending? Read(AgentSession session)
    {
        return session.StateBag.TryGetValue(StateKey, out AgentPlanPending? pending, Options)
            && pending is { Steps.Count: > 0 }
                ? pending
                : null;
    }

    public static void Write(AgentSession session, AgentPlanPending? pending)
    {
        if (pending is null)
        {
            session.StateBag.TryRemoveValue(StateKey);

            return;
        }

        session.StateBag.SetValue(StateKey, pending, Options);
    }
}
