using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Structure;

public class LayeringTests
{
    private static readonly string AgentsContract =
        Path.Combine("Framework", "Common", "Contracts", "Agents.cs");

    private static readonly string GenerationContract =
        Path.Combine("Framework", "Common", "Contracts", "Generation.cs");

    private static readonly string SessionsFile =
        Path.Combine("Modules", "Works", "Shared", "Store", "Sessions", "Works.Sessions.cs");

    private static readonly string SessionStoreFile =
        Path.Combine("Modules", "Works", "Shared", "Store", "Sessions", "Works.SessionStore.cs");

    private static readonly string OrchestrationArea =
        Path.Combine("Services", "Modules", "Assistant");

    private static readonly string GroupFile =
        Path.Combine("Services", "Modules", "Assistant", "Agents", "AgentGroup.cs");

    private static readonly string FactoryFile =
        Path.Combine("Modules", "Assistant", "Models", "Shared", "Clients", "Models.Factory.cs");

    private static readonly string StructureFile =
        Path.Combine("Modules", "Works", "Shared", "Skeleton", "Works.Structure.cs");

    private static readonly string CanonicalFile =
        Path.Combine("Modules", "Works", "Generation", "Review", "Works.Canonical.cs");

    private static readonly string ReviewFile =
        Path.Combine("Modules", "Works", "Generation", "Review", "Works.Review.cs");

    private static readonly string DispatchFile =
        Path.Combine("Modules", "Works", "Generation", "Agents", "Works.Dispatch.cs");

    private static readonly string EntitiesFile =
        Path.Combine("Modules", "Works", "Shared", "Store", "Ledger", "Works.Entities.cs");

    private static readonly string LedgerStoreFile =
        Path.Combine("Modules", "Works", "Shared", "Store", "Ledger", "Works.LedgerStore.cs");

    private static readonly string ConversationFile =
        Path.Combine("Modules", "Works", "Pages", "Conversation", "Stream", "Conversation.Transcript.cs");

    [Fact]
    public void TheTwoContractsStayFreeOfThirdPartyAndBusinessNamespaces()
    {
        string[] banned = ["Microsoft.Agents.AI", "Microsoft.Extensions.AI", "TY.Modules."];

        List<string> offenders = [];

        foreach (string suffix in new[] { AgentsContract, GenerationContract })
        {
            string path = Path.Combine(SourceRoot(), suffix);

            Assert.True(File.Exists(path), $"{suffix} 不在");

            foreach (string line in File.ReadAllLines(path))
            {
                if (!line.TrimStart().StartsWith("using ", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (string name in banned.Where(name => line.Contains(name, StringComparison.Ordinal)))
                {
                    offenders.Add($"{suffix}  {line.Trim()}  命中 {name}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void TheGenerationContractNeverCarriesSessionState()
    {
        string body = File.ReadAllText(Path.Combine(SourceRoot(), GenerationContract));

        Assert.DoesNotContain("JsonElement", body, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOrchestrationNeverReachesIntoTheWorksBusiness()
    {
        Assert.Empty(Offenders(OrchestrationArea, ["TY.Modules.Works"]));
    }

    [Fact]
    public void TheOrchestrationTouchesNeitherFilesNorTheActiveWorkDirectly()
    {
        Assert.Empty(Offenders(OrchestrationArea, ["File.", "Path.Combine", "WorkScope"]));
    }

    [Fact]
    public void PreviewAgentTypesNeverLeakIntoTheBusinessLayer()
    {
        Assert.Empty(Offenders("Modules", ["Microsoft.Agents.AI", "MAAI001"]));
    }

    [Fact]
    public void TheSessionStoreOwnsNoPathsAndScansNoDirectories()
    {
        List<string> offenders = [];

        foreach (string suffix in new[] { SessionsFile, SessionStoreFile })
        {
            string path = Path.Combine(SourceRoot(), suffix);

            Assert.True(File.Exists(path), $"{suffix} 不在");

            string body = File.ReadAllText(path);

            foreach (string name in new[] { "Path.Combine", "Directory.Enumerate" })
            {
                if (body.Contains(name, StringComparison.Ordinal))
                {
                    offenders.Add($"{suffix}  命中 {name}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void EveryAgentKeepsTheProvidedClientStackAndTurnsConcurrencyOff()
    {
        string body = File.ReadAllText(Path.Combine(SourceRoot(), GroupFile));

        int agents = Occurrences(body, "ChatClientAgentOptions");

        Assert.True(agents > 0, "AgentGroup.cs 里没有装配任何 agent");
        Assert.Equal(agents, Occurrences(body, "UseProvidedChatClientAsIs = true"));
        Assert.Equal(agents, Occurrences(body, "AllowConcurrentInvocation = false"));
    }

    [Fact]
    public void OnlyTheFactoryWiresFunctionInvocationAndItDoesSoExactlyOnce()
    {
        string factory = File.ReadAllText(Path.Combine(SourceRoot(), FactoryFile));

        Assert.Equal(1, Occurrences(factory, ".UseFunctionInvocation("));
        Assert.Contains("AllowConcurrentInvocation = false", factory, StringComparison.Ordinal);

        Assert.Empty(Offenders(OrchestrationArea, ["UseFunctionInvocation"]));
    }

    [Fact]
    public void TheChatBucketNeverReachesIntoAnyBusiness()
    {
        Assert.Empty(Offenders(Path.Combine("Framework", "UI", "Chat"), ["TY.Modules."]));
    }

    [Fact]
    public void TheModelFacingTextNeverComesOutOfATextTable()
    {
        Assert.Empty(Offenders(
            Path.Combine("Modules", "Works", "Generation"),
            ["WorksText.", "WorksFieldsText."]));
    }

    [Fact]
    public void TheSharedBucketsNeverReachUpIntoTheGenerationPipeline()
    {
        string pipeline = Path.Combine(SourceRoot(), "Modules", "Works", "Generation");

        List<string> declared = [];

        foreach (string path in Directory.GetFiles(pipeline, "*.cs", SearchOption.AllDirectories))
        {
            foreach (Match match in Regex.Matches(
                File.ReadAllText(path),
                @"^\s*(?:public|internal)\s+(?:static\s+|sealed\s+|abstract\s+|partial\s+|readonly\s+)*(?:class|record|struct|interface|enum)\s+(\w+)",
                RegexOptions.Multiline))
            {
                declared.Add(match.Groups[1].Value);
            }
        }

        Assert.NotEmpty(declared);

        Regex banned = new(
            @"(?<![\w.])(?:" + string.Join('|', declared.Distinct(StringComparer.Ordinal)) + @")\b",
            RegexOptions.None);

        List<string> offenders = [];

        foreach (string path in Files(Path.Combine("Modules", "Works", "Shared")))
        {
            if (Path.GetDirectoryName(path) == Path.Combine(SourceRoot(), "Modules", "Works", "Shared"))
            {
                continue;
            }

            string[] lines = File.ReadAllLines(path);

            for (int index = 0; index < lines.Length; index++)
            {
                if (banned.Match(lines[index]) is { Success: true } hit)
                {
                    offenders.Add($"{Relative(path)}:{index + 1}  命中 {hit.Value}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void NoDomainAgentEverDecidesHowManyVolumesOrChaptersThereAre()
    {
        Assert.Empty(Offenders(
            Path.Combine("Services", "Modules", "Assistant"),
            ["WorkAllocation", "ChapterNumber", "TotalVolumeCount"]));

        string body = File.ReadAllText(Path.Combine(SourceRoot(), StructureFile));

        Assert.DoesNotContain("Scaffold", body, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDomainContractCarriesTheInjectionOnItsReturnAndNotOnTheCall()
    {
        string[] call =
        [
            .. typeof(AgentDomainCall)
                .GetProperties()
                .Select(property => property.Name)
        ];

        Assert.Equal(
            [
                "WorkId",
                "DomainKey",
                "ScopeId",
                "Arguments",
                "Generated",
                "Shape",
                "Tokens",
                "Batch",
                "Schema",
                "Revises",
                "Entries",
                "Issues",
                "Attachments"
            ],
            call);

        Assert.Equal(
            typeof(ValueTask<AgentPreparation>),
            typeof(IAgentDomain).GetMethod(nameof(IAgentDomain.PrepareAsync))!.ReturnType);

        Assert.Equal(
            typeof(AgentInjection),
            typeof(AgentPreparation).GetProperty(nameof(AgentPreparation.Injection))!.PropertyType);

        Assert.Equal(
            typeof(ValueTask<AgentReview>),
            typeof(IAgentDomain).GetMethod(nameof(IAgentDomain.ReviewAsync))!.ReturnType);

        Assert.DoesNotContain(
            "Message",
            typeof(AgentIssue).GetProperties().Select(property => property.Name));
    }

    [Fact]
    public void TheCompactionLimitsHaveOneOwnerAndReachTheBusinessLayerThroughTheContract()
    {
        Assert.Contains(
            typeof(IAgentBudgets),
            typeof(WorkRecall)
                .GetConstructors()
                .Single()
                .GetParameters()
                .Select(parameter => parameter.ParameterType));

        Assert.Equal(
            typeof(AgentBudget),
            typeof(IAgentBudgets).GetProperty(nameof(IAgentBudgets.Domains))!.PropertyType);

        Assert.Empty(Offenders("Modules", ["CompactionRounds", "CompactionThreshold", "InputBudgetTokens"]));

        Assert.Single(
            Definitions(Path.Combine("Services", "Modules", "Assistant"), "CompactionRounds ="));

        Assert.Empty(Definitions(Path.Combine("Modules", "Works"), "InjectionTokens"));

        Assert.Equal(
            typeof(WorkBudgetPlan),
            typeof(WorkBudgetPlan)
                .GetMethod(nameof(WorkBudgetPlan.For))!
                .ReturnType);

        Assert.Equal(
            [typeof(AgentBudget), typeof(int), typeof(int)],
            typeof(WorkBudgetPlan)
                .GetMethod(nameof(WorkBudgetPlan.For))!
                .GetParameters()
                .Select(parameter => parameter.ParameterType));
    }

    [Fact]
    public void NeitherTheCanonicalizerNorTheReviewerSpellsAFieldPathOutByHand()
    {
        List<string> keys = [.. WorkLedger.Keys];

        foreach (WorkLedgerRow partition in WorkLedger.All)
        {
            foreach (WorkLedgerField field in partition.Fields)
            {
                keys.Add(field.Key);
                keys.AddRange(field.Children.Select(child => child.Key));
            }
        }

        List<string> offenders = [];

        foreach (string suffix in new[] { CanonicalFile, ReviewFile })
        {
            string body = File.ReadAllText(Path.Combine(SourceRoot(), suffix));

            offenders.AddRange(keys
                .Distinct(StringComparer.Ordinal)
                .Where(key => body.Contains("\"" + key + "\"", StringComparison.Ordinal))
                .Select(key => $"{suffix}  写死了字段路径 {key}"));
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void TheReviewerAndTheDispatcherNeverTouchAPathThemselves()
    {
        List<string> offenders = [];

        foreach (string suffix in new[] { ReviewFile, DispatchFile })
        {
            string body = File.ReadAllText(Path.Combine(SourceRoot(), suffix));

            offenders.AddRange(new[] { "File.", "Path.Combine" }
                .Where(name => body.Contains(name, StringComparison.Ordinal))
                .Select(name => $"{suffix}  命中 {name}"));
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void TheLedgerFilesAreReachedByLayoutAndNeverByScanningAFolder()
    {
        List<string> offenders = [];

        foreach (string suffix in new[] { EntitiesFile, LedgerStoreFile, DispatchFile })
        {
            string path = Path.Combine(SourceRoot(), suffix);

            Assert.True(File.Exists(path), $"{suffix} 不在");

            if (File.ReadAllText(path).Contains("Directory.Enumerate", StringComparison.Ordinal))
            {
                offenders.Add($"{suffix}  命中 Directory.Enumerate");
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void TheOrchestrationNeverLearnsWhatALedgerPartitionIs()
    {
        Assert.Empty(Offenders(OrchestrationArea, ["WorkLedger", .. WorkLedger.Keys]));
    }

    [Fact]
    public void NoDomainIsAllowedToTurnTheWriteGateOff()
    {
        const string gate = nameof(IAgentDomain.DiscardsOnFailedReview);

        string contract = File.ReadAllText(Path.Combine(SourceRoot(), AgentsContract));

        Assert.Contains($"bool {gate} => true;", contract, StringComparison.Ordinal);

        List<string> offenders = [];

        foreach (string area in new[] { "Modules", "Services", "Core", "Framework" })
        {
            foreach (string path in Files(area))
            {
                offenders.AddRange(File
                    .ReadAllLines(path)
                    .Select((line, index) => (Line: line, Number: index + 1))
                    .Where(row => row.Line.Contains(gate, StringComparison.Ordinal))
                    .Where(row => !row.Line.Contains($"bool {gate} => true;", StringComparison.Ordinal))
                    .Where(row => !row.Line.Contains($"domain.{gate}", StringComparison.Ordinal))
                    .Where(row => !row.Line.Contains($"target.{gate}", StringComparison.Ordinal))
                    .Select(row => $"{Relative(path)}:{row.Number}  {row.Line.Trim()}"));
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void EveryDomainWriteInTheOrchestrationSitsBehindThePassedCheck()
    {
        string[] needles = ["domain.WriteAsync(", "target.WriteAsync("];

        List<string> offenders = [];
        int found = 0;

        foreach (string path in Files(OrchestrationArea))
        {
            string[] lines = File.ReadAllLines(path);

            for (int index = 0; index < lines.Length; index++)
            {
                if (!needles.Any(needle => lines[index].Contains(needle, StringComparison.Ordinal)))
                {
                    continue;
                }

                found++;

                if (!Enclosing(lines, index).Contains("Review.Passed", StringComparison.Ordinal))
                {
                    offenders.Add($"{Relative(path)}:{index + 1}  {lines[index].Trim()}");
                }
            }
        }

        Assert.Empty(offenders);
        Assert.True(found >= 3, $"只找到 {found} 处域写盘，扫描范围可能坏了");
    }

    private static string Enclosing(string[] lines, int index)
    {
        int opened = 0;

        for (int walk = index; walk >= 0; walk--)
        {
            opened += lines[walk].Count(letter => letter == '}') - lines[walk].Count(letter => letter == '{');

            if (opened >= 0 || lines[walk].TrimStart().StartsWith('{'))
            {
                continue;
            }

            return string.Join("\n", lines[walk..(index + 1)]);
        }

        return string.Join("\n", lines[..(index + 1)]);
    }

    [Fact]
    public void EveryGenerationUpdateHasABubbleOfItsOwnAndTheSwitchHasABackstop()
    {
        string body = File.ReadAllText(Path.Combine(SourceRoot(), ConversationFile));

        string[] kinds =
        [
            .. typeof(GenerationUpdate)
                .GetNestedTypes()
                .Where(type => type.IsSubclassOf(typeof(GenerationUpdate)))
                .Select(type => type.Name)
        ];

        Assert.True(kinds.Length > 5, $"只找到 {kinds.Length} 档更新，扫描范围可能坏了");

        Assert.Empty(kinds
            .Where(name => !body.Contains(
                "case GenerationUpdate." + name + " ",
                StringComparison.Ordinal))
            .Select(name => $"{name} 这一档没有气泡模板"));

        Assert.Contains("default:", body, StringComparison.Ordinal);
    }

    private static IReadOnlyList<string> Definitions(string area, string needle)
    {
        List<string> found = [];

        foreach (string path in Files(area))
        {
            found.AddRange(File
                .ReadAllLines(path)
                .Where(line => line.Contains(needle, StringComparison.Ordinal))
                .Select(line => $"{path}  {line.Trim()}"));
        }

        return found;
    }

    private static IReadOnlyList<string> Offenders(string area, IReadOnlyList<string> banned)
    {
        List<string> offenders = [];

        foreach (string path in Files(area))
        {
            string[] lines = File.ReadAllLines(path);

            for (int index = 0; index < lines.Length; index++)
            {
                foreach (string name in banned.Where(name =>
                    lines[index].Contains(name, StringComparison.Ordinal)))
                {
                    offenders.Add($"{Relative(path)}:{index + 1}  命中 {name}");
                }
            }
        }

        return offenders;
    }

    private static IReadOnlyList<string> Files(string area)
    {
        string directory = Path.Combine(SourceRoot(), area);

        Assert.True(Directory.Exists(directory), $"{area} 不在");

        string[] files =
        [
            .. Directory
                .GetFiles(directory, "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.Contains(
                    Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar,
                    StringComparison.Ordinal))
                .Where(path => !path.Contains(
                    Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar,
                    StringComparison.Ordinal))
        ];

        Assert.NotEmpty(files);

        return files;
    }

    private static int Occurrences(string body, string name)
    {
        int found = 0;
        int index = body.IndexOf(name, StringComparison.Ordinal);

        while (index >= 0)
        {
            found++;
            index = body.IndexOf(name, index + name.Length, StringComparison.Ordinal);
        }

        return found;
    }

    private static string Relative(string path)
    {
        return path.Replace(SourceRoot() + Path.DirectorySeparatorChar, string.Empty);
    }

    private static string SourceRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Core", "App", "天衍.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("找不到仓库根目录");
    }
}
