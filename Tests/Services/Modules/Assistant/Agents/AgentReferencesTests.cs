using System.Collections.Generic;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentReferencesTests
{
    [Fact]
    public void StrippingPullsOutTheTitlesAndLeavesTheSpokenText()
    {
        string block = AgentReferences.Block(
        [
            ("角色", "林东", "Character-0001"),
            ("地点", "青石镇", "Place-0001")
        ]);

        string body = string.Concat(block, "\n\n@林东 改性格");

        string spoken = AgentReferences.Strip(body, out IReadOnlyList<string> titles);

        Assert.Equal("@林东 改性格", spoken);
        Assert.Equal(["林东", "青石镇"], titles);
    }

    [Fact]
    public void APlainMessageIsLeftUntouchedWithNoTitles()
    {
        string spoken = AgentReferences.Strip("普通的一句话", out IReadOnlyList<string> titles);

        Assert.Equal("普通的一句话", spoken);
        Assert.Empty(titles);
    }

    [Fact]
    public void AReferenceOnlyMessageStripsToEmptyButKeepsTheTitle()
    {
        string body = string.Concat(AgentReferences.Block([("角色", "林东", "Character-0001")]), "\n\n");

        string spoken = AgentReferences.Strip(body, out IReadOnlyList<string> titles);

        Assert.Equal(string.Empty, spoken);
        Assert.Equal(["林东"], titles);
    }
}
