using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksCompositionTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ThePreviewAndTheGenerationReadTheSameFourInjectionLayers()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkComposition composed = await fixture.Composer.ComposeAsync(book.WorkId, book.ChapterId, Token);

        AgentPreparation prepared = await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.ManuscriptKey)!,
            new AgentDomainCall(book.WorkId, WorkDomains.ManuscriptKey) { ScopeId = book.ChapterId },
            Token);

        Assert.Equal(prepared.Injection.Memory, composed.Injection.Memory);
        Assert.Equal(prepared.Injection.Design, composed.Injection.Design);
        Assert.Equal(prepared.Injection.Task, composed.Injection.Task);
        Assert.StartsWith(composed.Injection.Baseline, prepared.Injection.Baseline, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EverySectionBodyIsCarriedByTheInjectionThatGenerationWouldSend()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkComposition composed = await fixture.Composer.ComposeAsync(book.WorkId, book.ChapterId, Token);

        Assert.Equal(WorkCompositionStand.Ready, composed.Stand);
        Assert.Equal(WorkBudgetTier.Full, composed.Tier);

        Assert.Equal(
            WorkBudgetSections.Ordered,
            composed.Sections.Select(section => section.Key));

        foreach (WorkCompositionSection section in composed.Sections)
        {
            if (section.Body.Length == 0 || section.Key == WorkBudgetSections.References)
            {
                continue;
            }

            string carried = section.Key switch
            {
                WorkBudgetSections.Memory => composed.Injection.Memory,
                WorkBudgetSections.Background => composed.Injection.Design,
                WorkBudgetSections.Task => composed.Injection.Task,
                _ => composed.Injection.Baseline
            };

            Assert.Contains(section.Body, carried, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ABoundedBudgetStaysKnownEvenWhenTheModelNeverReportedItsWindow()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Budgets.Domains = new AgentBudget(40_000, 20, 0.8);

        WorkComposition composed = await fixture.Composer.ComposeAsync(book.WorkId, book.ChapterId, Token);

        Assert.True(composed.Budget.IsKnown);
        Assert.False(composed.Budget.IsWindowKnown);
        Assert.Equal(40_000, composed.Budget.InputTokens);
        Assert.True(composed.Budget.BudgetTokens > 0);
    }

    [Fact]
    public async Task TheBudgetChainSubtractsDownToWhatTheAssemblyMayActuallyUse()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkComposition composed = await fixture.Composer.ComposeAsync(book.WorkId, book.ChapterId, Token);
        WorkCompositionBudget budget = composed.Budget;

        Assert.True(budget.IsKnown);
        Assert.Equal(budget.ContextTokens - budget.OutputTokens, budget.InputTokens);
        Assert.Equal(
            budget.InputTokens - budget.HistoryTokens - budget.EnvelopeTokens - budget.SafetyTokens,
            budget.BudgetTokens);

        Assert.Equal(WorkBudgetPlan.SafetyTokens, budget.SafetyTokens);
        Assert.True(budget.FittedTokens <= budget.BudgetTokens);
    }

    [Fact]
    public async Task AStalePackageIsReportedAsAHardStopAndNothingIsAssembled()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await fixture.Entries.WriteAsync(
            book.WorkId,
            WorkDomains.CharacterKey,
            book.CharacterId,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["HairColor"] = WorkPlaceholders.Word("白")
            },
            "林昭",
            null,
            Token);

        WorkComposition composed = await fixture.Composer.ComposeAsync(book.WorkId, book.ChapterId, Token);

        Assert.Equal(WorkCompositionStand.Blocked, composed.Stand);
        Assert.Contains(book.ChapterId, composed.Notice, StringComparison.Ordinal);
        Assert.Empty(composed.Sections);
    }

    [Fact]
    public async Task ComposingNeverMarksTheChapterShakyBecauseItNeverAnswersTheGate()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkIndexEntry third = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            book.VolumeId,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            third.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(3),
                ["Characters"] = List([book.CharacterId])
            },
            "第三章",
            null,
            Token);

        await fixture.PackAsync(book.WorkId, Token);

        WorkComposition composed = await fixture.Composer.ComposeAsync(book.WorkId, third.Id, Token);

        Assert.Equal(WorkCompositionStand.Asks, composed.Stand);
        Assert.NotEqual(string.Empty, composed.Notice);
        Assert.NotEmpty(composed.Sections);
        Assert.Empty(fixture.Manuscript.Shaky(book.WorkId));
    }

    private sealed record Book(string WorkId, string VolumeId, string ChapterId, string CharacterId);

    private static async Task<Book> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        WorkIndexEntry world = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.WorldKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            character.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["HairColor"] = WorkPlaceholders.Word("黑"),
                ["Identity"] = WorkPlaceholders.Word("散修")
            },
            "林昭",
            null,
            Token);

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.WorldKey,
            world.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["HardRules"] = Rows(("Rule", "凡人不可飞行"), ("Reason", "灵气稀薄"))
            },
            "灵气体系",
            null,
            Token);

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.ChapterKey,
            chapter.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(1),
                ["Characters"] = List([character.Id])
            },
            "第一章",
            null,
            Token);

        await fixture.PackAsync(work.Id, Token);

        return new Book(work.Id, volume.Id, chapter.Id, character.Id);
    }

    private static JsonElement List(IReadOnlyList<string> values)
    {
        using JsonDocument document = JsonDocument.Parse(
            "[" + string.Join(",", values.Select(value => "\"" + value + "\"")) + "]");

        return document.RootElement.Clone();
    }

    private static JsonElement Rows(params (string Key, string Value)[] fields)
    {
        string body = string.Join(",", fields.Select(field => "\"" + field.Key + "\":\"" + field.Value + "\""));

        using JsonDocument document = JsonDocument.Parse("[{" + body + "}]");

        return document.RootElement.Clone();
    }
}
