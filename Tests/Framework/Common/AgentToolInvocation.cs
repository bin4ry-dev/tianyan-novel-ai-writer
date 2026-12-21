using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using Xunit;

namespace TY.Tests.Framework.Common;

/// <summary>
/// 工具的入口是 <see cref="AgentToolCall"/>，出参是 <c>object?</c>。
/// 测试里大多只关心「传作品与入参，拿回那句话」，这里把这一步包起来，省得每处都现搭一个调用对象。
/// </summary>
public static class AgentToolInvocation
{
    public static async ValueTask<string> InvokeAsync(
        this IAgentTool tool,
        string workId,
        JsonElement arguments,
        CancellationToken token)
    {
        object? result = await tool.InvokeAsync(new AgentToolCall(workId, arguments), token);

        return Assert.IsType<string>(result);
    }
}
