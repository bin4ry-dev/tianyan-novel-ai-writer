using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public partial class ConversationStreamingTests
{
    [Fact]
    public async Task BackToBackCallsOfTheSameToolFoldIntoOneRowButADifferentToolStartsANewOne()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Tool("c1", GenerationTools.List, "列出"));
        runner.Script.Add(new GenerationUpdate.Tool("c1", string.Empty, "三条"));
        runner.Script.Add(new GenerationUpdate.Tool("c2", GenerationTools.Read, "读第一条"));
        runner.Script.Add(new GenerationUpdate.Tool("c3", GenerationTools.Read, "读第二条"));
        runner.Script.Add(new GenerationUpdate.Tool("c2", string.Empty, "第一条正文"));
        runner.Script.Add(new GenerationUpdate.Tool("c3", string.Empty, "第二条正文"));
        runner.Script.Add(new GenerationUpdate.Text("读完了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "读两条";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble panel = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        ChatStep[] calls = [.. panel.Steps.Where(step => step.IsCall)];

        Assert.Equal(2, calls.Length);

        Assert.Equal(
            ChatText.SummaryTool(ConversationBubbles.ToolName(GenerationTools.List)),
            calls[0].Header);
        Assert.False(calls[0].IsMerged);
        Assert.Equal(string.Empty, calls[0].Suffix);
        Assert.Equal("三条", calls[0].Body);

        ChatStep read = calls[1];

        Assert.Equal(
            ChatText.SummaryTool(ConversationBubbles.ToolName(GenerationTools.Read)),
            read.Header);
        Assert.Equal(ChatText.SummaryTimes(2), read.Suffix);
        Assert.True(read.IsMerged);
        Assert.False(read.IsBusy);
        Assert.Equal(["第一条正文", "第二条正文"], read.Parts.Select(part => part.Body));

        Assert.Contains(ChatText.SummaryActed(3), panel.Header, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFoldedRowStaysBusyUntilEveryCallInItHasReturned()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        List<bool> busy = [];

        runner.Tick = index =>
        {
            if (index is 1 or 2 or 3)
            {
                busy.Add(viewModel.Messages
                    .Single(bubble => bubble.Kind == ChatBubbleKind.Reasoning)
                    .Steps[^1].IsBusy);
            }
        };

        runner.Script.Add(new GenerationUpdate.Tool("c1", GenerationTools.Read, "读第一条"));
        runner.Script.Add(new GenerationUpdate.Tool("c2", GenerationTools.Read, "读第二条"));
        runner.Script.Add(new GenerationUpdate.Tool("c1", string.Empty, "第一条正文"));
        runner.Script.Add(new GenerationUpdate.Tool("c2", string.Empty, "第二条正文"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "读两条";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal([true, true, false], busy);
    }
}
