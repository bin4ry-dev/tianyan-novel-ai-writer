using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Models;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentInjectionStructureTests
{
    [Fact]
    public async Task TheDomainCallLandsConstraintsAndContextInTheLastTurnBeforeTheRequest()
    {
        SampleDomain domain = new() { OutputContract = "OUTPUTCONTRACTMARK" };
        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"x\"}");

        AgentInjection injection = new(
            "<constraints>\nBASELINEMARK\n</constraints>\n<chapter_plan>\nPLANMARK\n</chapter_plan>",
            "MEMORYMARK",
            "DESIGNMARK",
            "TASKMARK");

        using JsonDocument document = JsonDocument.Parse("{\"query\":\"BODYMARK\"}");

        AgentDomainCall call = new("Work-0001", domain.Key)
        {
            Arguments = document.RootElement.Clone()
        };

        await fixture.Group.RunDomainAsync(domain, call, injection, TestContext.Current.CancellationToken);

        string prompt = fixture.Scripted.Prompts[0];

        int role = prompt.IndexOf("<role>", StringComparison.Ordinal);
        int contract = prompt.IndexOf("<output_contract>", StringComparison.Ordinal);
        int constraints = prompt.IndexOf("<constraints>", StringComparison.Ordinal);
        int chapterPlan = prompt.IndexOf("<chapter_plan>", StringComparison.Ordinal);
        int background = prompt.IndexOf("<background>", StringComparison.Ordinal);
        int memory = prompt.IndexOf("<memory>", StringComparison.Ordinal);
        int task = prompt.IndexOf("<task>", StringComparison.Ordinal);
        int request = prompt.IndexOf("<request>", StringComparison.Ordinal);
        int final = prompt.IndexOf("<final_instructions>", StringComparison.Ordinal);

        Assert.True(role >= 0, "缺 <role>");
        Assert.True(contract >= 0, "缺 <output_contract>");
        Assert.True(constraints >= 0, "缺 <constraints>");
        Assert.True(chapterPlan >= 0, "缺 <chapter_plan>");
        Assert.True(background >= 0, "缺 <background>");
        Assert.True(memory >= 0, "缺 <memory>");
        Assert.True(task >= 0, "缺 <task>");
        Assert.True(request >= 0, "缺 <request>");
        Assert.True(final >= 0, "缺 <final_instructions>");

        Assert.True(role < request, "role 应在请求之前");
        Assert.True(contract < request, "输出协议应在请求之前");
        Assert.True(constraints < request, "约束应在请求之前");
        Assert.True(chapterPlan < request, "计划应在请求之前");
        Assert.True(background < request, "背景应在请求之前");
        Assert.True(memory < request, "前情应在请求之前");
        Assert.True(task < request, "任务应在请求之前");
        Assert.True(request < final, "请求应在末尾指令之前");

        Assert.Contains("OUTPUTCONTRACTMARK", prompt, StringComparison.Ordinal);
        Assert.Contains("BASELINEMARK", prompt, StringComparison.Ordinal);
        Assert.Contains("DESIGNMARK", prompt, StringComparison.Ordinal);
        Assert.Contains("MEMORYMARK", prompt, StringComparison.Ordinal);
        Assert.Contains("TASKMARK", prompt, StringComparison.Ordinal);
        Assert.Contains("BODYMARK", prompt, StringComparison.Ordinal);

        string system = fixture.Scripted.Options[0]?.Instructions ?? string.Empty;

        Assert.Contains("<role>", system, StringComparison.Ordinal);
        Assert.Contains("OUTPUTCONTRACTMARK", system, StringComparison.Ordinal);

        foreach (string carried in new[] { "BASELINEMARK", "DESIGNMARK", "MEMORYMARK", "TASKMARK" })
        {
            Assert.DoesNotContain(carried, system, StringComparison.Ordinal);
            Assert.Contains(carried, fixture.Scripted.Tails[0], StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheTaskEnvelopeSurvivesAngleBracketsInsideTheProseWithoutEscaping()
    {
        SampleDomain domain = new();
        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"x\"}");

        const string Bracketed = "正文尾段 <系统:主线任务> 触发";

        AgentInjection injection = new(
            "<constraints>\nBASELINEMARK\n</constraints>",
            string.Empty,
            string.Empty,
            Bracketed);

        using JsonDocument document = JsonDocument.Parse("{\"query\":\"BODYMARK\"}");

        AgentDomainCall call = new("Work-0001", domain.Key)
        {
            Arguments = document.RootElement.Clone()
        };

        await fixture.Group.RunDomainAsync(domain, call, injection, TestContext.Current.CancellationToken);

        string prompt = fixture.Scripted.Prompts[0];

        int taskOpen = prompt.IndexOf("<task>", StringComparison.Ordinal);
        int content = prompt.IndexOf(Bracketed, StringComparison.Ordinal);
        int taskClose = prompt.IndexOf("</task>", StringComparison.Ordinal);
        int request = prompt.IndexOf("<request>", StringComparison.Ordinal);

        Assert.True(taskOpen >= 0, "缺 <task> 起始");
        Assert.True(content > taskOpen, "正文里的尖括号内容应原样落在 <task> 内");
        Assert.True(taskClose > content, "真正的 </task> 应在正文尖括号之后，未被提前闭合");
        Assert.True(request > taskClose, "任务段应在请求之前闭合");

        Assert.Contains("<系统:主线任务>", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AOneShotTaskNeverReachesTheSavedHistoryAndNeverDoublesUpInOneRound()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"x\"}").Turn().Says("{\"generated\":\"y\"}");

        const string Whole = "WHOLEPROSEMARK 剑光过后，山门只剩雪。";

        AgentInjection injection = new(string.Empty, string.Empty, string.Empty, Whole);

        using JsonDocument document = JsonDocument.Parse("{\"query\":\"BODYMARK\"}");

        AgentDomainCall call = new("Work-0001", domain.Key)
        {
            Arguments = document.RootElement.Clone()
        };

        await fixture.Group.RunDomainAsync(domain, call, injection, TestContext.Current.CancellationToken);

        Assert.Equal(1, Counted(fixture.Scripted.Prompts[0], Whole));

        string saved = fixture.Sessions.Raw("Work-0001", domain.Key, null)!;

        Assert.DoesNotContain(Whole, saved, StringComparison.Ordinal);
        Assert.Contains("BODYMARK", saved, StringComparison.Ordinal);

        AgentDomainCall second = new("Work-0001", domain.Key)
        {
            Arguments = AgentRetries.Pack("REVISIONMARK")
        };

        await fixture.Group.RunDomainAsync(domain, second, injection, TestContext.Current.CancellationToken);

        Assert.Equal(1, Counted(fixture.Scripted.Prompts[1], Whole));

        Assert.DoesNotContain(
            Whole,
            fixture.Sessions.Raw("Work-0001", domain.Key, null)!,
            StringComparison.Ordinal);
    }

    private static int Counted(string body, string mark)
    {
        int counted = 0;
        int from = 0;

        while (from <= body.Length - mark.Length)
        {
            int found = body.IndexOf(mark, from, StringComparison.Ordinal);

            if (found < 0)
            {
                break;
            }

            counted++;
            from = found + mark.Length;
        }

        return counted;
    }

    [Fact]
    public async Task TheRewriteRoundCarriesTheFeedbackAsARevisionAndReinjectsContext()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"x\"}");

        AgentInjection injection = new("BASELINEMARK", string.Empty, string.Empty, string.Empty);

        AgentDomainCall retry = new("Work-0001", domain.Key)
        {
            Arguments = AgentRetries.Pack("REVISIONMARK")
        };

        await fixture.Group.RunDomainAsync(domain, retry, injection, TestContext.Current.CancellationToken);

        string prompt = fixture.Scripted.Prompts[0];

        Assert.Contains("<revision>", prompt, StringComparison.Ordinal);
        Assert.Contains("REVISIONMARK", prompt, StringComparison.Ordinal);
        Assert.Contains("BASELINEMARK", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSecondRewriteRoundStillCarriesARevisionAndReinjectsContext()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"x\"}").Turn().Says("{\"generated\":\"y\"}");

        AgentInjection injection = new(
            "<constraints>\nBASELINEMARK\n</constraints>",
            string.Empty,
            string.Empty,
            string.Empty);

        AgentDomainCall first = new("Work-0001", domain.Key)
        {
            Arguments = AgentRetries.Pack("REVISIONONE")
        };

        await fixture.Group.RunDomainAsync(domain, first, injection, TestContext.Current.CancellationToken);

        AgentDomainCall second = new("Work-0001", domain.Key)
        {
            Arguments = AgentRetries.Pack("REVISIONTWO")
        };

        await fixture.Group.RunDomainAsync(domain, second, injection, TestContext.Current.CancellationToken);

        string prompt = fixture.Scripted.Prompts[1];

        int constraints = prompt.IndexOf("<constraints>", StringComparison.Ordinal);
        int revision = prompt.LastIndexOf("<revision>", StringComparison.Ordinal);

        Assert.True(constraints >= 0, "第二轮缺 <constraints>");
        Assert.True(revision >= 0, "第二轮缺 <revision>");
        Assert.True(constraints < revision, "约束应在本轮反馈之前");

        Assert.Contains("REVISIONTWO", prompt, StringComparison.Ordinal);
        Assert.Contains("BASELINEMARK", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheOrderingHoldsOnAFreshTurnAfterCompactionTrimsTheHistory()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Clients.Profile = Tight(fixture.Clients.Profile);

        for (int slot = 0; slot < 80; slot++)
        {
            fixture.Scripted.Says("{\"generated\":\"x\"}").Turn();
        }

        AgentInjection prior = new(
            "<constraints>\nPRIORMARK\n</constraints>",
            string.Empty,
            string.Empty,
            string.Empty);

        int priorTurns = AgentContext.CompactionRounds + 4;

        for (int turn = 0; turn < priorTurns; turn++)
        {
            using JsonDocument earlier = JsonDocument.Parse(
                "{\"query\":\"PRIORBODY " + string.Concat(Enumerable.Repeat("前情铺垫用来撑满上下文。", 160)) + "\"}");

            await fixture.Group.RunDomainAsync(
                domain,
                new AgentDomainCall("Work-0001", domain.Key) { Arguments = earlier.RootElement.Clone() },
                prior,
                TestContext.Current.CancellationToken);
        }

        AgentInjection last = new(
            "<constraints>\nLASTCONSTRAINT\n</constraints>",
            "LASTMEMORY",
            "LASTDESIGN",
            "LASTTASK");

        using JsonDocument current = JsonDocument.Parse("{\"query\":\"LASTBODY\"}");

        await fixture.Group.RunDomainAsync(
            domain,
            new AgentDomainCall("Work-0001", domain.Key) { Arguments = current.RootElement.Clone() },
            last,
            TestContext.Current.CancellationToken);

        int index = -1;

        for (int position = 0; position < fixture.Scripted.Prompts.Count; position++)
        {
            if (fixture.Scripted.Prompts[position].Contains("LASTBODY", StringComparison.Ordinal))
            {
                index = position;
            }
        }

        Assert.True(index >= 0, "没抓到末轮的请求串");

        string prompt = fixture.Scripted.Tails[index];

        int constraints = prompt.IndexOf("<constraints>", StringComparison.Ordinal);
        int background = prompt.IndexOf("<background>", StringComparison.Ordinal);
        int memory = prompt.IndexOf("<memory>", StringComparison.Ordinal);
        int task = prompt.IndexOf("<task>", StringComparison.Ordinal);
        int request = prompt.IndexOf("<request>", StringComparison.Ordinal);
        int final = prompt.IndexOf("<final_instructions>", StringComparison.Ordinal);

        Assert.True(constraints >= 0 && constraints < request, "约束应在请求之前");
        Assert.True(background >= 0 && background < request, "背景应在请求之前");
        Assert.True(memory >= 0 && memory < request, "前情应在请求之前");
        Assert.True(task >= 0 && task < request, "任务应在请求之前");
        Assert.True(request >= 0 && request < final, "请求应在末尾指令之前");

        Assert.Contains("LASTCONSTRAINT", prompt, StringComparison.Ordinal);

        int ceiling = (2 * priorTurns) + 1;

        Assert.True(
            fixture.Scripted.Sizes[index] < ceiling,
            $"末轮入模 {fixture.Scripted.Sizes[index]} 条消息，未见历史被压缩（未压缩应为 {ceiling} 条）");
    }

    private static ModelProfile Tight(ModelProfile profile)
    {
        return profile with { Context = AgentContext.SmallestContext, MaxOutput = AgentContext.SmallestOutput };
    }

    [Fact]
    public async Task TheSystemPromptStaysByteIdenticalAcrossRoundsAndCarriesNoPerCallContext()
    {
        SampleDomain domain = new() { OutputContract = "OUTPUTCONTRACTMARK" };
        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"x\"}").Turn().Says("{\"generated\":\"y\"}");

        using JsonDocument first = JsonDocument.Parse("{\"query\":\"BODYONE\"}");
        using JsonDocument second = JsonDocument.Parse("{\"query\":\"BODYTWO\"}");

        await fixture.Group.RunDomainAsync(
            domain,
            new AgentDomainCall("Work-0001", domain.Key) { Arguments = first.RootElement.Clone() },
            new AgentInjection("<constraints>\nCHAPTERONE\n</constraints>", "MEMORYONE", "DESIGNONE", "TASKONE"),
            TestContext.Current.CancellationToken);

        await fixture.Group.RunDomainAsync(
            domain,
            new AgentDomainCall("Work-0001", domain.Key) { Arguments = second.RootElement.Clone() },
            new AgentInjection("<constraints>\nCHAPTERTWO\n</constraints>", "MEMORYTWO", "DESIGNTWO", "TASKTWO"),
            TestContext.Current.CancellationToken);

        string systemOne = fixture.Scripted.Options[0]?.Instructions ?? string.Empty;
        string systemTwo = fixture.Scripted.Options[1]?.Instructions ?? string.Empty;

        Assert.True(systemOne.Length > 0, "系统提示不该为空");
        Assert.Equal(systemOne, systemTwo);
        Assert.Contains("OUTPUTCONTRACTMARK", systemOne, StringComparison.Ordinal);

        foreach (string carried in new[] { "CHAPTERONE", "MEMORYONE", "DESIGNONE", "TASKONE", "CHAPTERTWO", "TASKTWO" })
        {
            Assert.DoesNotContain(carried, systemOne, StringComparison.Ordinal);
            Assert.DoesNotContain(carried, systemTwo, StringComparison.Ordinal);
        }

        Assert.Contains("CHAPTERONE", fixture.Scripted.Tails[0], StringComparison.Ordinal);
        Assert.Contains("CHAPTERTWO", fixture.Scripted.Tails[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task EachDomainCallResendsThePreviousCallUnchangedAsItsPrefixSoTheProviderCacheCanHit()
    {
        SampleDomain domain = new();
        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Says("{\"generated\":\"x\"}")
            .Turn()
            .Says("{\"generated\":\"y\"}")
            .Turn()
            .Says("{\"generated\":\"z\"}");

        for (int round = 0; round < 3; round++)
        {
            using JsonDocument body = JsonDocument.Parse($"{{\"query\":\"BODY{round}\"}}");

            await fixture.Group.RunDomainAsync(
                domain,
                new AgentDomainCall("Work-0001", domain.Key) { Arguments = body.RootElement.Clone() },
                new AgentInjection($"<constraints>\nCTX{round}\n</constraints>", $"MEM{round}", string.Empty, $"TASK{round}"),
                TestContext.Current.CancellationToken);
        }

        Assert.Equal(3, fixture.Scripted.Sent.Count);

        for (int round = 1; round < 3; round++)
        {
            IReadOnlyList<string> before = fixture.Scripted.Sent[round - 1];
            IReadOnlyList<string> after = fixture.Scripted.Sent[round];

            Assert.Equal(fixture.Scripted.Options[0]?.Instructions, fixture.Scripted.Options[round]?.Instructions);
            Assert.True(after.Count > before.Count, $"第 {round + 1} 轮历史没有增长");

            for (int index = 0; index < before.Count - 1; index++)
            {
                Assert.Equal(before[index], after[index]);
            }

            Assert.DoesNotContain($"CTX{round - 1}", string.Concat(after), StringComparison.Ordinal);
            Assert.Contains($"CTX{round}", after[^1], StringComparison.Ordinal);
            Assert.Contains($"BODY{round - 1}", after[before.Count - 1], StringComparison.Ordinal);
        }
    }
}
