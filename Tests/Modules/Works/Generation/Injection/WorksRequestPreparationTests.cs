using System.Text.Json;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public sealed class WorksRequestPreparationTests(ITestOutputHelper output)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void LazyMemoryStopsAtTheChosenTierAndRetainsTheFullPreview()
    {
        WorkBudget budget = new(new WorkSchemas(new RecordingLogger<WorkSchemas>()));
        List<WorkRecallTier> requested = [];
        WorkBudgetSource source = Source() with
        {
            Recall = tier =>
            {
                requested.Add(tier);

                return tier == WorkRecallTier.Full ? new string('忆', 4000) : tier == WorkRecallTier.Lean ? "摘要" : "简";
            }
        };

        WorkBudgetResult full = budget.Fit(source, WorkBudgetPlan.Unbounded);
        Assert.Equal([WorkRecallTier.Full], requested);
        Assert.Equal(WorkBudgetTier.Full, full.Tier);
        requested.Clear();

        WorkBudgetResult lean = budget.Fit(source, new WorkBudgetPlan(full.Tokens - 1));
        Assert.Equal([WorkRecallTier.Full, WorkRecallTier.Lean], requested);
        Assert.Equal(WorkBudgetTier.LeanMemory, lean.Tier);
        Assert.Equal(full.Injection.Memory, lean.Sections[WorkBudgetSections.Memory].Full);
        Assert.Equal("摘要", lean.Injection.Memory);
    }

    [Fact]
    public void EveryBudgetBoundaryMatchesTheOriginalEagerTierOrderAndFullPreview()
    {
        WorkSchemas schemas = new(new RecordingLogger<WorkSchemas>());
        WorkBudget budget = new(schemas);
        WorkBudgetSource source = Source() with { Memory = new string('全', 4000), MemoryLean = new string('简', 500), MemoryDigest = "摘要" };
        WorkBudgetResult full = budget.Fit(source, WorkBudgetPlan.Unbounded);
        string design = full.Injection.Design;
        var tiers = new (string Memory, string Design, WorkBudgetTier Tier)[]
        {
            (source.Memory, design, WorkBudgetTier.Full),
            (source.MemoryLean, design, WorkBudgetTier.LeanMemory),
            (source.MemoryDigest, design, WorkBudgetTier.DigestMemory),
            (string.Empty, design, WorkBudgetTier.NoMemory),
            (string.Empty, WorkBudgetDesign.Render(source, schemas.Labels, true, false), WorkBudgetTier.LeanDesign),
            (string.Empty, WorkBudgetDesign.Render(source, schemas.Labels, true, true), WorkBudgetTier.TrimmedDesign)
        };
        int[] limits = [0, int.MaxValue, .. tiers.SelectMany(tier =>
        {
            int tokens = WorkTokens.Estimate(full.Injection.Baseline, tier.Memory, tier.Design, full.Injection.Task);
            return new[] { tokens - 1, tokens, tokens + 1 };
        })];

        foreach (int limit in limits)
        {
            WorkBudgetResult actual = budget.Fit(source, new WorkBudgetPlan(limit));
            var expected = tiers.FirstOrDefault(tier => WorkTokens.Estimate(full.Injection.Baseline, tier.Memory, tier.Design, full.Injection.Task) <= limit);
            bool blocked = expected.Memory is null;
            Assert.Equal(blocked, actual.Blocked);
            Assert.Equal(blocked ? WorkBudgetTier.Blocked : expected.Tier, actual.Tier);
            Assert.Equal(expected.Memory ?? string.Empty, actual.Injection.Memory);
            Assert.Equal(expected.Design ?? string.Empty, actual.Injection.Design);
            Assert.Equal(full.Injection.Baseline, actual.Injection.Baseline);
            Assert.Equal(full.Injection.Task, actual.Injection.Task);
            Assert.Equal(WorkTokens.Estimate(full.Injection.Baseline, actual.Injection.Memory, actual.Injection.Design, full.Injection.Task), actual.Tokens);
            Assert.Equal(source.Memory, actual.Sections[WorkBudgetSections.Memory].Full);
            Assert.Equal(design, actual.Sections[WorkBudgetSections.Background].Full);
        }
    }

    [Fact]
    public async Task ReferenceLookupIsLocalToOneOperationAndFreshAfterRenameOrNewAmbiguity()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry row = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "原名")!;
        WorkReferenceResolver resolver = new(fixture.Storage);
        WorkReferenceResolver batch = resolver.ForBatch();
        Assert.Equal(row.Id, batch.Canonical(work.Id, WorkDomains.CharacterKey, "原名"));

        fixture.Storage.Mutate(work.Id, WorkDomains.CharacterKey, index =>
        {
            index.Single(item => item.Id == row.Id).Title = "新名";

            return true;
        });

        Assert.Equal(row.Id, batch.Canonical(work.Id, WorkDomains.CharacterKey, "原名"));
        Assert.Null(resolver.Canonical(work.Id, WorkDomains.CharacterKey, "原名"));
        Assert.Equal(row.Id, resolver.Canonical(work.Id, WorkDomains.CharacterKey, "新名"));
        fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "新名");
        Assert.Equal(WorkReferenceKind.Ambiguous, resolver.ForBatch().Resolve(work.Id, WorkDomains.CharacterKey, "新名", false).Kind);
    }

    [Fact(Explicit = true)]
    public async Task ReportReferenceTablesAndBudgetTiers()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        for (int index = 0; index < 250; index++)
        {
            fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "角色" + index);
        }

        WorkReferenceResolver resolver = new(fixture.Storage);
        string[] values = Enumerable.Range(0, 100).Select(index => "角色" + index).ToArray();
        WorkBudget budget = new(fixture.Schemas);
        WorkBudgetSource source = Source();
        WorkSchemaInjection labels = fixture.Schemas.Labels;
        ProbeReport report = new("请求准备查找表与分档");

        for (int round = 0; round < report.Repeat + 3; round++)
        {
            report.Warming = round < 3;
            string[] before = report.Measure("C22 原逐值建表", () => values.Select(value => resolver.Canonical(work.Id, WorkDomains.CharacterKey, value)!).ToArray());
            string[] after = report.Measure("C22 调用内共用查找表", () =>
            {
                WorkReferenceResolver operation = resolver.ForBatch();
                return values.Select(value => operation.Canonical(work.Id, WorkDomains.CharacterKey, value)!).ToArray();
            });
            Assert.Equal(before, after);
            report.Output("C22 引用结果", string.Join("|", after));

            WorkBudgetResult eager = report.Measure("C8 原三档设定预渲染", () =>
            {
                WorkBudgetDesign.Render(source, labels, true, false);
                WorkBudgetDesign.Render(source, labels, true, true);

                return budget.Fit(source, WorkBudgetPlan.Unbounded);
            });
            WorkBudgetResult lazy = report.Measure("C8 首档命中按需渲染", () => budget.Fit(source, WorkBudgetPlan.Unbounded));
            Assert.Equal(eager.Injection, lazy.Injection);
            Assert.Equal(eager.Tokens, lazy.Tokens);
            report.Output("C8 完整注入", JsonSerializer.Serialize(lazy.Injection));
        }

        report.Write(output);
    }

    private static WorkBudgetSource Source()
    {
        return new WorkBudgetSource
        {
            Chapter = "Chapter-0001",
            Title = "第一章",
            Design = new WorkPackageDesign
            {
                Characters = Enumerable.Range(0, 100).Select(index => new WorkPackageRow
                {
                    Id = "Character-" + (index + 1).ToString("D4"),
                    Name = "角色" + index,
                    Fields = new Dictionary<string, string> { ["Identity"] = new string('设', 500), ["Want"] = "保持目标" }
                }).ToList()
            }
        };
    }
}
