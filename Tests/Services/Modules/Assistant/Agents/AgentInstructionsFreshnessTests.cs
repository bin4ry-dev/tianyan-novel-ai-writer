using System;
using System.Text.Json;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentInstructionsFreshnessTests
{
    [Fact]
    public async Task AChangedOutputContractRebuildsTheDomainAgentSoTheModelReadsTheNewNumbers()
    {
        SampleDomain before = new() { OutputContract = "GATEFLOOR62" };
        SampleDomain after = new() { OutputContract = "GATEFLOOR50" };

        using AgentsFixture fixture = new(before);

        fixture.Scripted.Says("{\"generated\":\"一\"}").Turn().Says("{\"generated\":\"二\"}");

        await Run(fixture, before, "第一章");
        await Run(fixture, after, "第二章");

        string first = fixture.Scripted.Options[0]?.Instructions ?? string.Empty;
        string second = fixture.Scripted.Options[1]?.Instructions ?? string.Empty;

        Assert.Contains("GATEFLOOR62", first, StringComparison.Ordinal);
        Assert.Contains("GATEFLOOR50", second, StringComparison.Ordinal);
        Assert.DoesNotContain("GATEFLOOR62", second, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnchangedOutputContractKeepsTheSameDomainAgentAndItsClient()
    {
        SampleDomain domain = new() { OutputContract = "GATEFLOOR62" };

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"一\"}").Turn().Says("{\"generated\":\"二\"}");

        await Run(fixture, domain, "第一章");

        int handouts = fixture.Clients.Handouts;

        await Run(fixture, domain, "第二章");

        Assert.Equal(handouts, fixture.Clients.Handouts);
        Assert.Equal(fixture.Scripted.Options[0]?.Instructions, fixture.Scripted.Options[1]?.Instructions);
    }

    private static async Task Run(AgentsFixture fixture, SampleDomain domain, string query)
    {
        using JsonDocument arguments = JsonDocument.Parse(
            "{\"query\":" + JsonSerializer.Serialize(query) + "}");

        await fixture.Group.RunDomainAsync(
            domain,
            new AgentDomainCall("Work-0001", domain.Key) { Arguments = arguments.RootElement.Clone() },
            AgentInjection.None,
            TestContext.Current.CancellationToken);
    }
}
