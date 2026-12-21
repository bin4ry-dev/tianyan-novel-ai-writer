using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Resources;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Tokens;
using global::TY.Framework.UI.Chat;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationFeedbackTests
{
    [Fact]
    public void 原因表覆盖所有原因且中英文均有独立资源()
    {
        ResourceManager resources = new("TY.Modules.Works.Resources.WorksFeedbackText", typeof(WorkFeedback).Assembly);
        Assert.Equal(Enum.GetValues<GenerationCause>().Length, WorkFeedback.Rows.Count);

        foreach (string culture in new[] { "zh-Hans", "en" })
        {
            ResourceSet table = resources.GetResourceSet(CultureInfo.GetCultureInfo(culture), true, culture == "zh-Hans")!;
            Assert.NotNull(table);

            foreach (string key in WorkFeedback.Rows.Values)
            {
                Assert.False(string.IsNullOrWhiteSpace(table.GetString(key)));
                string formatted = string.Format(CultureInfo.InvariantCulture, table.GetString(key)!, 16, 16, "读取条目");
                Assert.NotEmpty(formatted);
            }
        }
    }

    [Fact]
    public void 已有回复仍显示真实停止原因且重开不变()
    {
        using WorksFixture fixture = new();
        ConversationTranscript live = Transcript(fixture, out ObservableCollection<ChatBubble> shown);
        live.Begin(new GenerationTurn.Message("读取章节"));
        live.AddUser("读取章节", messageId: "u1");
        live.Absorb("Work-0001", new GenerationUpdate.Text("我已读到部分内容。") { MessageId = "a1" });
        GenerationDiagnostic diagnostic = new(GenerationCause.ToolCallLimit)
        {
            Count = 16,
            Limit = 16,
            Tool = GenerationTools.Read
        };
        live.Absorb("Work-0001", new GenerationUpdate.Diagnostic(diagnostic));
        live.Absorb("Work-0001", new GenerationUpdate.Completion(false, "stop") { Exhausted = true, Stop = diagnostic });
        live.OfferToolOnlyNotice();
        live.FinishStreaming();
        Assert.Single(shown.SelectMany(bubble => bubble.Notices));
        Assert.Contains(shown, bubble => bubble.Kind == ChatBubbleKind.Assistant && bubble.Body == "我已读到部分内容。");
        Assert.Contains("16", shown.SelectMany(bubble => bubble.Notices).Single().Body, StringComparison.Ordinal);
        Assert.False(live.ShouldContinue);
        Assert.False(live.ShouldRecover);

        ConversationRecord record = live.Capture();
        ConversationTranscript restored = Transcript(fixture, out ObservableCollection<ChatBubble> reopened);
        restored.Restore("Work-0001", record);
        Assert.Equal(shown.SelectMany(bubble => bubble.Notices).Select(notice => notice.Body),
            reopened.SelectMany(bubble => bubble.Notices).Select(notice => notice.Body));
        GenerationMessage remembered = Assert.Single(ConversationOutbound.Replayable(record.Notes), message => message.Diagnostic is not null);
        Assert.Equal(diagnostic, remembered.Diagnostic);
        ConversationRecord projected = ConversationOutbound.Recorded([remembered]);
        Assert.Equal(diagnostic, GenerationDiagnostics.Unpack(Assert.Single(projected.Notes).Detail));
    }

    [Fact]
    public void 只思考且厂商返回长度上限时说明长度上限而不是空返()
    {
        using WorksFixture fixture = new();
        ConversationTranscript live = Transcript(fixture, out ObservableCollection<ChatBubble> messages);
        live.Begin(new GenerationTurn.Message("思考问题"));
        live.Absorb("Work-0001", new GenerationUpdate.Reasoning("继续分析"));
        live.Absorb("Work-0001", new GenerationUpdate.Completion(false, "length"));
        live.OfferToolOnlyNotice();
        Assert.Equal(GenerationCause.OutputLimit, live.Termination!.Cause);
        Assert.Equal(WorkFeedback.Body(new(GenerationCause.OutputLimit)), Assert.Single(messages.SelectMany(bubble => bubble.Notices)).Body);
    }

    [Fact]
    public void 不认识的提示键和没有原因的旧拦停不能推断为死循环()
    {
        ChatNotice unknown = ConversationBubbles.Told("future-kind", "原始异常含密钥不应显示");
        Assert.Equal(WorkFeedback.Body(new(GenerationCause.Unknown)), unknown.Body);
        Assert.DoesNotContain("密钥", unknown.Body, StringComparison.Ordinal);
        using WorksFixture fixture = new();
        ConversationTranscript live = Transcript(fixture, out ObservableCollection<ChatBubble> messages);
        live.Begin(new GenerationTurn.Message("继续"));
        live.Absorb("Work-0001", new GenerationUpdate.Completion(false, "stop") { Exhausted = true });
        live.OfferToolOnlyNotice();
        Assert.Equal(WorkFeedback.Body(new(GenerationCause.Unknown)), Assert.Single(messages.SelectMany(bubble => bubble.Notices)).Body);
    }

    [Fact]
    public void 显示记录丢失时按模型历史的原因重建而非凭工具形状猜测()
    {
        using WorksFixture fixture = new();
        ConversationTranscript live = Transcript(fixture, out ObservableCollection<ChatBubble> messages);
        GenerationDiagnostic diagnostic = new(GenerationCause.Prerequisite) { Detail = "缺少大纲", Tool = WorkDomains.ChapterKey };
        live.RenderHistory("Work-0001", new GenerationHistory(true,
        [
            new GenerationMessage(GenerationRoles.User, "生成章节"),
            new GenerationMessage(GenerationRoles.Assistant, "尚未执行")
            {
                Steps = [new GenerationStep(GenerationStepKind.Tool, WorkDomains.ChapterKey, "缺少大纲")]
            },
            new GenerationMessage(GenerationRoles.System, string.Empty) { Diagnostic = diagnostic }
        ]));
        Assert.Equal(WorkFeedback.Body(diagnostic), Assert.Single(messages.SelectMany(bubble => bubble.Notices)).Body);
    }

    [Fact]
    public void 未知异常原文不会送给模型或界面()
    {
        GenerationDiagnostic diagnostic = GenerationDiagnostics.FromException(new InvalidOperationException("api_key=secret-value"));
        Assert.Equal(GenerationCause.Unknown, diagnostic.Cause);
        Assert.Empty(diagnostic.Detail);
        Assert.DoesNotContain("secret-value", WorkFeedback.ForModel(diagnostic), StringComparison.Ordinal);
    }

    private static ConversationTranscript Transcript(WorksFixture fixture, out ObservableCollection<ChatBubble> messages)
    {
        messages = [];
        FixedClock clock = new();

        return new ConversationTranscript(messages, new UsageMeter(new TokenCounter(), clock),
            new ConversationCards(fixture.Navigator), clock, NullLogger.Instance,
            _ => { }, (_, _, _, _) => Task.CompletedTask, _ => true);
    }
}
