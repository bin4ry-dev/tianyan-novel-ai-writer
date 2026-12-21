using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentPromptEncodingTests
{
    private const string Author = "佛前献花";

    private const string Query = "《恐怖复苏》拆书笔记";

    [Fact]
    public async Task TheRequestReachesTheDomainModelAsRealCharactersNotUnicodeEscapes()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"x\"}");

        AgentDomainCall call = new("Work-0001", domain.Key) { Arguments = Escaped() };

        await fixture.Group.RunDomainAsync(
            domain,
            call,
            AgentInjection.None,
            TestContext.Current.CancellationToken);

        string prompt = fixture.Scripted.Prompts[0];

        Assert.Contains("<request>", prompt, StringComparison.Ordinal);
        Assert.Contains(Author, prompt, StringComparison.Ordinal);
        Assert.Contains(Query, prompt, StringComparison.Ordinal);

        Assert.DoesNotContain("\\u", prompt, StringComparison.Ordinal);
    }

    private static JsonElement Escaped()
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("Author", Author);
            writer.WriteString(SampleDomain.QueryField, Query);
            writer.WriteEndObject();
        }

        string raw = Encoding.UTF8.GetString(buffer.ToArray());

        Assert.Contains("\\u4F5B", raw, StringComparison.Ordinal);

        using JsonDocument document = JsonDocument.Parse(raw);

        return document.RootElement.Clone();
    }
}
