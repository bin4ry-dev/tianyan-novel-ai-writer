using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentGrantsTests
{
    [Fact]
    public async Task OnlyGrantedToolsLoseTheApprovalMarkAndTheCallersOptionsStayUntouched()
    {
        int fetched = 0;

        AIFunction granted = new ApprovalRequiredAIFunction(
            AIFunctionFactory.Create(() =>
            {
                fetched++;

                return "抓到了";
            }, "FetchSource"));
        AIFunction withheld = new ApprovalRequiredAIFunction(
            AIFunctionFactory.Create(() => "删掉了", "DeleteEntry"));
        AIFunction reader = AIFunctionFactory.Create(() => "列出来了", "ListEntries");

        ChatOptions asked = new() { Tools = [granted, withheld, reader] };

        ScriptedChatClient inner = new();

        inner.Says("好");

        using AgentGrantChatClient client = new(inner, name => name == "FetchSource");

        await foreach (ChatResponseUpdate _ in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "拆书")],
            asked,
            TestContext.Current.CancellationToken))
        {
        }

        IList<AITool> sent = inner.Options[0]!.Tools!;

        Assert.Equal("FetchSource", sent[0].Name);
        Assert.Null(sent[0].GetService<ApprovalRequiredAIFunction>());
        Assert.Same(withheld, sent[1]);
        Assert.Same(reader, sent[2]);
        Assert.Same(granted, asked.Tools[0]);

        await ((AIFunction)sent[0]).InvokeAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(1, fetched);
    }
}
