using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Assistant.Prompts;

public class PromptsBuiltInTests
{
    [Fact]
    public void TheBuiltInTableIsInTheAssembly()
    {
        PromptBuiltIns builtIns = Create();

        Assert.True(builtIns.Entries.Count >= 12, $"内置提示词只读出 {builtIns.Entries.Count} 条");
        Assert.Contains(builtIns.Entries, entry => entry.Key == "Character");
    }

    [Fact]
    public void EveryRowInTheTableHasABodyThatCanBeRead()
    {
        PromptBuiltIns builtIns = Create();

        foreach (PromptEntry entry in builtIns.Entries)
        {
            Assert.NotEqual(string.Empty, entry.BodyFile);

            string body = builtIns.Body(entry.Key);

            Assert.False(string.IsNullOrWhiteSpace(body), $"内置提示词 {entry.Key} 的正文取不到");
        }
    }

    [Fact]
    public void EveryEmbeddedBodyIsDeclaredInTheTable()
    {
        PromptBuiltIns builtIns = Create();

        string[] declared = [.. builtIns.Entries.Select(entry => entry.BodyFile)];

        string[] embedded =
        [
            .. typeof(PromptBuiltIns).Assembly
                .GetManifestResourceNames()
                .Where(name => name.StartsWith("TY.Modules.Assistant.Prompts.Resources.Prompts.", StringComparison.Ordinal))
                .Where(name => name.EndsWith(".txt", StringComparison.Ordinal))
                .Select(name => name["TY.Modules.Assistant.Prompts.Resources.Prompts.".Length..])
        ];

        Assert.NotEmpty(embedded);

        foreach (string file in embedded)
        {
            Assert.Contains(file, declared);
        }

        Assert.Equal(declared.Length, embedded.Length);
    }

    [Fact]
    public void KeysAndBodyFileNamesStayAsciiSoTheResourceLookupNeverUsesChineseLiterals()
    {
        PromptBuiltIns builtIns = Create();

        foreach (PromptEntry entry in builtIns.Entries)
        {
            Assert.All(entry.Key, character => Assert.True(char.IsAscii(character)));
            Assert.All(entry.BodyFile, character => Assert.True(char.IsAscii(character)));
        }
    }

    [Fact]
    public void EveryScopeIsOneTheTableKnows()
    {
        PromptBuiltIns builtIns = Create();

        foreach (PromptEntry entry in builtIns.Entries)
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Scope), $"{entry.Key} 的适用域是空的");
        }
    }

    [Fact]
    public void KeysAreUniqueAndTheTableIsOrdered()
    {
        PromptBuiltIns builtIns = Create();

        string[] keys = [.. builtIns.Entries.Select(entry => entry.Key)];

        Assert.Equal(keys.Length, keys.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        int[] orders = [.. builtIns.Entries.Select(entry => entry.Order)];

        Assert.Equal(orders.OrderBy(order => order), orders);
    }

    [Fact]
    public void AMissingKeyReturnsNothingInsteadOfThrowing()
    {
        PromptBuiltIns builtIns = Create();

        Assert.Null(builtIns.Find("根本不存在的键"));
        Assert.Equal(string.Empty, builtIns.Body("根本不存在的键"));
    }

    [Fact]
    public void ThePolishBuiltInCarriesTheStyleRules()
    {
        PromptBuiltIns builtIns = Create();

        PromptEntry? polish = builtIns.Find("Polish");

        Assert.NotNull(polish);
        Assert.Equal("Polish", polish!.Scope);

        string body = builtIns.Body("Polish");

        Assert.Contains("资深网文精修编辑", body, StringComparison.Ordinal);
        Assert.Contains("<polish_rules", body, StringComparison.Ordinal);
        Assert.Contains("<strict_rules>", body, StringComparison.Ordinal);
    }

    private static PromptBuiltIns Create()
    {
        return new PromptBuiltIns(new RecordingLogger<PromptBuiltIns>());
    }
}

public class PromptsVariablesTests
{
    [Fact]
    public void PlaceholdersAreFoundOnceEachInOrder()
    {
        IReadOnlyList<string> names = PromptVariables.Names("写 {{角色名}}，参考 {{素材}}，再看 {{角色名}}");

        Assert.Equal(["角色名", "素材"], names);
    }

    [Fact]
    public void RenderingLeavesUnknownPlaceholdersAlone()
    {
        string rendered = PromptVariables.Render(
            "{{角色名}} 与 {{未知}}",
            new Dictionary<string, string> { ["角色名"] = "陆青" });

        Assert.Equal("陆青 与 {{未知}}", rendered);
    }

    [Fact]
    public void ThePreviewReplacesEveryPlaceholder()
    {
        string preview = PromptVariables.Preview("{{角色名}} 在 {{地点}}");

        Assert.DoesNotContain(PromptVariables.Open, preview, StringComparison.Ordinal);
        Assert.Contains("角色名", preview, StringComparison.Ordinal);
    }

    [Fact]
    public void TextWithoutPlaceholdersComesBackUnchanged()
    {
        Assert.Empty(PromptVariables.Names("一段没有变量的正文"));
        Assert.Equal("一段没有变量的正文", PromptVariables.Preview("一段没有变量的正文"));
    }
}
