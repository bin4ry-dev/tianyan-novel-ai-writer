using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Assistant.Agents;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksPolishTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private const string Original =
        "剑光过后，山门只剩雪。林昭在雪里站了很久，才想起该走了。他没有回头，雪把脚印一寸一寸填平。";

    private const string Polished =
        "剑光过去了之后，那个山门就只剩下了雪。林昭在雪里头站了很久很久，才想起来该走了。他也没有回头，雪就把脚印给一寸一寸地填平了。";

    [Fact]
    public void ThePolishDomainIsCallableAndShapedLikeTheManuscriptDomain()
    {
        using WorksFixture fixture = new();

        WorkSchemas schemas = fixture.Schemas;

        Assert.True(((IAgentDomain)fixture.Domain(WorkDomains.PolishKey)).Callable);

        JsonElement input = schemas.Input(WorkDomains.PolishKey);

        Assert.Equal(JsonValueKind.Object, input.ValueKind);
        Assert.Equal(
            [WorkArguments.Query, WorkArguments.Scope],
            Required(input));

        Assert.Equal(JsonValueKind.Undefined, schemas.Output(WorkDomains.PolishKey).ValueKind);

        Assert.NotEmpty(schemas.Instructions(WorkDomains.PolishKey));
        Assert.NotEmpty(schemas.OutputContract(WorkDomains.PolishKey));

        Assert.DoesNotContain(
            "{0}",
            schemas.OutputContract(WorkDomains.PolishKey),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePolishDomainTakesTheProseOffTheChapterItself()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(await fixture.Manuscript.TryWriteAsync(book.WorkId, book.ChapterId, Original, Token));

        WorkDomainAgent polish = fixture.Domain(WorkDomains.PolishKey);

        AgentPreparation prepared = await polish.PrepareAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.PolishKey)
            {
                ScopeId = book.ChapterId,
                Arguments = Query()
            },
            Token);

        string request = polish.ComposeRequest(prepared.Call.Arguments);

        Assert.DoesNotContain(Original, request, StringComparison.Ordinal);
        Assert.DoesNotContain("林昭", request, StringComparison.Ordinal);
        Assert.DoesNotContain(WorkArguments.Source, request, StringComparison.Ordinal);
        Assert.DoesNotContain(WorkArguments.Keep, request, StringComparison.Ordinal);
        Assert.Contains(book.ChapterId, request, StringComparison.Ordinal);

        Assert.Equal(1, Counted(prepared.Injection.Task, Original));
        Assert.Contains("林昭", prepared.Injection.Task, StringComparison.Ordinal);
        Assert.Contains("<source>", prepared.Injection.Task, StringComparison.Ordinal);

        Assert.Equal(
            Original,
            WorkInjection.Named(prepared.Call.Arguments, WorkArguments.Source));
    }

    [Fact]
    public async Task ThePolishDomainTakesTheDirectInjectSeedThatCarriesOnlyTheEntryId()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(await fixture.Manuscript.TryWriteAsync(book.WorkId, book.ChapterId, Original, Token));

        WorkDomainAgent polish = fixture.Domain(WorkDomains.PolishKey);

        AgentPreparation prepared = await polish.PrepareAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.PolishKey)
            {
                ScopeId = book.ChapterId,
                Arguments = Json(
                    "{\"" + WorkArguments.Entry + "\":\"" + book.ChapterId + "\","
                    + "\"" + WorkArguments.Title + "\":\"第一章\"}")
            },
            Token);

        Assert.NotEqual(AgentInjection.None, prepared.Injection);
        Assert.Equal(book.ChapterId, prepared.Call.ScopeId);
        Assert.Equal(
            book.ChapterId,
            WorkInjection.Named(prepared.Call.Arguments, WorkArguments.Scope));

        Assert.Null(WorkInjection.Named(prepared.Call.Arguments, WorkArguments.Entry));

        Assert.Contains(Original, prepared.Injection.Task, StringComparison.Ordinal);

        string request = polish.ComposeRequest(prepared.Call.Arguments);

        Assert.DoesNotContain(Original, request, StringComparison.Ordinal);
        Assert.Contains(book.ChapterId, request, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AChapterWithNoProseStopsThePolishBeforeTheModelIsCalled()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        AgentPreparation prepared = await fixture.Domain(WorkDomains.PolishKey).PrepareAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.PolishKey)
            {
                ScopeId = book.ChapterId,
                Arguments = Query()
            },
            Token);

        Assert.Equal(AgentInjection.None, prepared.Injection);
        Assert.Contains(
            book.ChapterId,
            WorkInjection.Named(prepared.Call.Arguments, WorkArguments.Notice)!,
            StringComparison.Ordinal);

        prepared = await fixture.Domain(WorkDomains.PolishKey).PrepareAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.PolishKey) { Arguments = Query() },
            Token);

        Assert.Equal(AgentInjection.None, prepared.Injection);
        Assert.NotEmpty(WorkInjection.Named(prepared.Call.Arguments, WorkArguments.Notice)!);
    }

    [Fact]
    public async Task AnEmptyPolishIsReportedAsAnEmptyChapterRatherThanABrokenShape()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        foreach (string blank in new[] { string.Empty, "  \n\t " })
        {
            AgentReview empty = fixture.Review.Polished(book.WorkId, book.ChapterId, Original, blank, []);

            Assert.False(empty.Passed);
            Assert.Equal(WorkLedgerRules.ProseEmpty, Assert.Single(empty.Issues).RuleKey);
        }
    }

    [Fact]
    public async Task ASecondPolishRoundCarriesNoProseOfItsOwnBecauseTheRevisionReplacesTheRequest()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        WorkDomainAgent polish = fixture.Domain(WorkDomains.PolishKey);

        AgentReview failed = fixture.Review.Polished(
            book.WorkId,
            book.ChapterId,
            Original,
            Original.Replace("林昭", "那个人", StringComparison.Ordinal),
            ["林昭"]);

        string asked = await polish.RetryAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.PolishKey)
            {
                ScopeId = book.ChapterId,
                Arguments = WorkPlaceholders.Polish(Query(), book.ChapterId, Original, ["林昭"])
            },
            failed,
            Token);

        Assert.NotEmpty(asked);
        Assert.Contains(WorkLedgerRules.PolishDropped, asked, StringComparison.Ordinal);
        Assert.DoesNotContain(Original, asked, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheProtectedNamesComeOutOfTheWorksOwnIndexNotJustTheDeclaredChanges()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkIndexEntry faction = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.FactionKey,
            null,
            null,
            Token))!;

        await fixture.Structure.RenameAsync(
            book.WorkId,
            WorkDomains.FactionKey,
            faction.Id,
            "御剑宗",
            Token);

        WorkIndexEntry place = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.PlaceKey,
            null,
            null,
            Token))!;

        await fixture.Structure.RenameAsync(book.WorkId, WorkDomains.PlaceKey, place.Id, "寒山", Token);

        string prose = string.Concat(Original, "御剑宗的人来过，林昭没提寒山。");

        IReadOnlyList<string> guarded = fixture.Review.Guarded(book.WorkId, prose);

        Assert.Contains("林昭", guarded);
        Assert.Contains("御剑宗", guarded);
        Assert.Contains("寒山", guarded);

        Assert.Empty(fixture.Review.Guarded(book.WorkId, "一段与谁都无关的正文"));
        Assert.Empty(fixture.Review.Guarded(book.WorkId, string.Empty));
    }

    [Fact]
    public async Task ANameTheProseUsesButNeverDeclaredStillGetsHandedToThePolishAsProtected()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkIndexEntry place = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.PlaceKey,
            null,
            null,
            Token))!;

        await fixture.Structure.RenameAsync(book.WorkId, WorkDomains.PlaceKey, place.Id, "寒山", Token);

        string prose = string.Concat(Original, "寒山的雪下了一整夜。");

        Assert.True(await fixture.Manuscript.TryWriteAsync(book.WorkId, book.ChapterId, prose, Token));

        AgentPreparation asked = await fixture.Domain(WorkDomains.PolishKey).PrepareAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.PolishKey)
            {
                ScopeId = book.ChapterId,
                Arguments = Query()
            },
            Token);

        string keep = WorkInjection.Named(asked.Call.Arguments, WorkArguments.Keep)!;

        Assert.Contains("寒山", keep, StringComparison.Ordinal);
        Assert.Contains("林昭", keep, StringComparison.Ordinal);

        Assert.False(fixture.Review
            .Polished(
                book.WorkId,
                book.ChapterId,
                prose,
                prose.Replace("寒山的雪", "那边的雪", StringComparison.Ordinal),
                [.. keep.Split('、')])
            .Passed);
    }

    [Fact]
    public void AProperNounThatSurvivesButGetsThinnedOutIsStillRefused()
    {
        using WorksFixture fixture = new();

        string original = string.Concat(Original, "林昭又说了一句，林昭还是没回头。");
        string thinned = original.Replace("林昭还是没回头", "他还是没回头", StringComparison.Ordinal);

        Assert.Contains("林昭", thinned, StringComparison.Ordinal);

        AgentReview judged = fixture.Review.Polished(
            "Work-0001",
            "Chapter-0001",
            original,
            thinned,
            ["林昭"]);

        Assert.False(judged.Passed);

        AgentIssue dropped = Assert.Single(
            judged.Issues,
            issue => issue.RuleKey == WorkLedgerRules.PolishDropped);

        Assert.Equal(["林昭", WorkAllocation.Count(2), WorkAllocation.Count(3)], dropped.Arguments);

        string kept = original.Replace("又说了一句", "又道了一句", StringComparison.Ordinal);

        Assert.NotEqual(original, kept);
        Assert.Equal(3, Counted(kept, "林昭"));

        Assert.True(fixture.Review
            .Polished("Work-0001", "Chapter-0001", original, kept, ["林昭"])
            .Passed);
    }

    [Fact]
    public void ANameThatWasNeverInTheSourceIsNotDemandedOfThePolish()
    {
        using WorksFixture fixture = new();

        Assert.True(fixture.Review
            .Polished("Work-0001", "Chapter-0001", Original, Polished, ["从未出现的人"])
            .Passed);
    }

    private static int Counted(string body, string name)
    {
        return WorkManuscript.Occurrences(body, name);
    }

    [Fact]
    public void ThePolishDomainNeverGetsAContentDirectory()
    {
        using WorksFixture fixture = new();

        Assert.Throws<ArgumentException>(
            () => fixture.Layout.DomainDirectory("Work-0001", WorkDomains.PolishKey));

        Assert.Throws<ArgumentException>(
            () => fixture.Layout.DomainDirectory("Work-0001", WorkDomains.ManuscriptKey));

        Assert.NotNull(fixture.Layout.DomainDirectory("Work-0001", WorkDomains.CharacterKey));
    }

    [Fact]
    public void ThePolishDomainAsksForTheProseAndGetsOneRetryForOverrunningTheBudget()
    {
        using WorksFixture fixture = new();

        Assert.Equal([WorkDomains.ManuscriptKey], WorkAgentDomains.Requires(WorkDomains.PolishKey));
        Assert.Equal(WorkAgentDomains.Single, WorkAgentDomains.Batch(WorkDomains.PolishKey));
        Assert.Empty(WorkFields.Filled(WorkDomains.PolishKey, WorkFieldFill.Generated));

        Assert.Equal(WorkLedgerThresholds.PolishRounds, fixture.Domain(WorkDomains.PolishKey).Retries);
    }

    [Fact]
    public void ThePolishDomainSitsBesideTheManuscriptDomainNotUnderIt()
    {
        Assert.Equal(WorkDomains.ChapterKey, WorkDomains.Find(WorkDomains.PolishKey)!.ParentKey);
        Assert.Equal(WorkDomains.ChapterKey, WorkDomains.Find(WorkDomains.ManuscriptKey)!.ParentKey);

        Assert.Equal(
            WorkDomainShape.Attached,
            WorkDomains.Find(WorkDomains.PolishKey)!.Shape);

        Assert.Equal([WorkDomains.ManuscriptKey, WorkDomains.PolishKey], WorkDomains.Prose);
        Assert.True(WorkDomains.WritesProse(WorkDomains.PolishKey));
        Assert.Equal(11, WorkDomains.Indexed.Count);
    }

    [Fact]
    public void WhateverTheModelWrapsAroundTheProseGetsCutOff()
    {
        Assert.Equal("一段正文", WorkPolish.Strip(Json("\"一段正文\"")));
        Assert.Equal("一段正文", WorkPolish.Strip(Json("\"```\\n一段正文\\n```\"")));
        Assert.Equal("一段正文", WorkPolish.Strip(Json("\"```json\\n一段正文\\n```\"")));
        Assert.Equal("一段正文", WorkPolish.Strip(Json("{\"text\":\"一段正文\"}")));

        Assert.Equal("一段正文", WorkPolish.Strip(Json("\"一段正文\\n<changes>{}</changes>\"")));
        Assert.Equal("一段正文", WorkPolish.Strip(Json("\"一段正文\\nchanges：{}\"")));
    }

    [Fact]
    public void TheHumanizeTableIsAnEmptySlotThatChangesNothingUntilItIsFilled()
    {
        Assert.Empty(WorkHumanize.Rules);
        Assert.Equal(Original, WorkHumanize.Apply(Original));
    }

    [Fact]
    public async Task TheManuscriptDomainLandsItsOwnProseAndCallsNoPolishOfItsOwn()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        IAgentDomain manuscript = Domains(fixture).Find(WorkDomains.ManuscriptKey)!;

        List<string> keys = [];

        RecordingDomainHost host = new((domain, _, _, _) =>
        {
            keys.Add(domain.Key);

            return ValueTask.FromResult<AgentDomainRun?>(
                new AgentDomainRun(Produced(Original, Declared(book)), 0, 0, 0));
        });

        AgentPreparation prepared = await manuscript.PrepareAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.ManuscriptKey)
            {
                ScopeId = book.ChapterId,
                Arguments = Query()
            },
            Token);

        AgentAttempt attempt = Assert.IsType<AgentAttempt>(
            await AgentRewrites.RunAsync(manuscript, prepared, host, null, null, Token));

        Assert.Equal([WorkDomains.ManuscriptKey], keys);
        Assert.True(attempt.Review.Passed);

        AgentEntryRef carded = Assert.Single((await manuscript.WriteAsync(attempt.Call, Token)).Entries);

        Assert.Equal(WorkDomains.ManuscriptKey, carded.DomainKey);
        Assert.Equal(book.ChapterId, carded.EntryId);

        Assert.Equal(Original, fixture.Manuscript.Read(book.WorkId, book.ChapterId));
        Assert.Equal(WorkLedgerStanding.Booked, fixture.Manuscript.Standing(book.WorkId, book.ChapterId));
        Assert.Equal(WorkManuscript.Words(Original), Words(fixture, book));

        Assert.Equal(
            book.CharacterId,
            WorkLedgerStore.Text(
                Assert.Single(fixture.Ledger.State(book.WorkId, WorkLedger.CharacterStatesKey).History),
                WorkLedger.CharacterField));
    }

    [Fact]
    public async Task ThePolishDomainRunsOnItsOwnAndLandsThePolishedProseOverTheChapter()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        await BookAsync(fixture, book);

        IAgentDomain polish = Domains(fixture).Find(WorkDomains.PolishKey)!;

        List<string> keys = [];

        RecordingDomainHost host = new((domain, _, _, _) =>
        {
            keys.Add(domain.Key);

            return ValueTask.FromResult<AgentDomainRun?>(new AgentDomainRun(Text(Polished), 0, 0, 0));
        });

        AgentPreparation prepared = await polish.PrepareAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.PolishKey)
            {
                ScopeId = book.ChapterId,
                Arguments = Query()
            },
            Token);

        AgentAttempt attempt = Assert.IsType<AgentAttempt>(
            await AgentRewrites.RunAsync(polish, prepared, host, null, null, Token));

        Assert.Equal([WorkDomains.PolishKey], keys);
        Assert.True(attempt.Review.Passed);

        AgentEntryRef carded = Assert.Single((await polish.WriteAsync(attempt.Call, Token)).Entries);

        Assert.Equal(WorkDomains.PolishKey, carded.DomainKey);
        Assert.Equal(book.ChapterId, carded.EntryId);

        Assert.Equal(Polished, fixture.Manuscript.Read(book.WorkId, book.ChapterId));
        Assert.Equal(WorkManuscript.Words(Polished), Words(fixture, book));

        Assert.Equal(WorkLedgerStanding.Booked, fixture.Manuscript.Standing(book.WorkId, book.ChapterId));

        Assert.Equal(1, fixture.Vectors.Count(book.WorkId));
        Assert.Empty(fixture.Vectors.Absent(book.WorkId));
    }

    [Fact]
    public async Task APolishThatDropsANameIsRefusedAndTheProseOnDiskNeverMoves()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        await BookAsync(fixture, book);

        IAgentDomain polish = Domains(fixture).Find(WorkDomains.PolishKey)!;

        RecordingDomainHost host = new((_, _, _, _) => ValueTask.FromResult<AgentDomainRun?>(
            new AgentDomainRun(
                Text(Original.Replace("林昭", "那个人", StringComparison.Ordinal)),
                0,
                0,
                0)));

        AgentPreparation prepared = await polish.PrepareAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.PolishKey)
            {
                ScopeId = book.ChapterId,
                Arguments = Query()
            },
            Token);

        AgentAttempt attempt = Assert.IsType<AgentAttempt>(
            await AgentRewrites.RunAsync(polish, prepared, host, null, null, Token));

        Assert.False(attempt.Review.Passed);

        Assert.Empty((await polish.WriteAsync(attempt.Call, Token)).Entries);

        Assert.Equal(Original, fixture.Manuscript.Read(book.WorkId, book.ChapterId));
        Assert.Equal(Original, Digest(fixture, book).Opening);

        WorkPolishMark mark = Assert.IsType<WorkPolishMark>(fixture.Manuscript.Polish(book.WorkId, book.ChapterId));

        Assert.Equal(WorkPolishState.Rejected, mark.State);
        Assert.Contains(mark.Issues, issue => issue.RuleKey == WorkLedgerRules.PolishDropped);
    }

    [Fact]
    public void TheWordCountGatesCatchARefusalAndAPaddedRewrite()
    {
        using WorksFixture fixture = new();

        string whole = string.Concat(Enumerable.Repeat(Original, 6));

        AgentReview shrunk = fixture.Review.Polished(
            "Work-0001",
            "Chapter-0001",
            whole,
            Original,
            []);

        Assert.False(shrunk.Passed);
        Assert.Contains(shrunk.Issues, issue => issue.RuleKey == WorkLedgerRules.PolishShrunk);

        AgentReview overflowed = fixture.Review.Polished(
            "Work-0001",
            "Chapter-0001",
            whole,
            string.Concat(whole, whole),
            []);

        Assert.False(overflowed.Passed);
        Assert.Contains(overflowed.Issues, issue => issue.RuleKey == WorkLedgerRules.PolishOverflow);

        Assert.DoesNotContain(
            fixture.Review.Polished("Work-0001", "Chapter-0001", Original, "短了很多", []).Issues,
            issue => issue.RuleKey == WorkLedgerRules.PolishShrunk);

        AgentReview dropped = fixture.Review.Polished(
            "Work-0001",
            "Chapter-0001",
            Original,
            Original.Replace("林昭", "那个人", StringComparison.Ordinal),
            ["林昭"]);

        Assert.False(dropped.Passed);
        Assert.Contains(dropped.Issues, issue => issue.RuleKey == WorkLedgerRules.PolishDropped);

        Assert.True(fixture.Review.Polished("Work-0001", "Chapter-0001", Original, Polished, ["林昭"]).Passed);
    }

    [Fact]
    public void ThePolishGateRunsFromNinetyThreeToOneHundredSevenPercentOfTheSourceWithBothEndsInside()
    {
        using WorksFixture fixture = new();

        Assert.Equal(2790, WorkLedgerThresholds.PolishWordFloor(3000));
        Assert.Equal(3210, WorkLedgerThresholds.PolishWordCeiling(3000));

        string original = Filler(3000);

        Assert.Equal(3000, WorkManuscript.Words(original));

        Assert.False(Drifted(fixture, original, 2790));
        Assert.False(Drifted(fixture, original, 3210));
        Assert.True(Drifted(fixture, original, 2789));
        Assert.True(Drifted(fixture, original, 3211));
    }

    [Fact]
    public void APolishThatHoldsTheSourceRatioStillHasToLandInsideTheChapterTarget()
    {
        using WorksFixture fixture = new();

        fixture.Prompts.Words = 3000;

        string original = Filler(1000);

        AgentReview drifted = fixture.Review.Polished(
            "Work-0001",
            "Chapter-0001",
            original,
            Filler(1010),
            []);

        Assert.False(drifted.Passed);
        Assert.Contains(drifted.Issues, issue => issue.RuleKey == WorkLedgerRules.WordCountOff);
        Assert.DoesNotContain(drifted.Issues, issue => issue.RuleKey == WorkLedgerRules.PolishShrunk);
        Assert.DoesNotContain(drifted.Issues, issue => issue.RuleKey == WorkLedgerRules.PolishOverflow);
    }

    [Fact]
    public void APolishInsideTheChapterTargetStillHasToHoldTheSourceRatio()
    {
        using WorksFixture fixture = new();

        fixture.Prompts.Words = 3000;

        AgentReview shrunk = fixture.Review.Polished(
            "Work-0001",
            "Chapter-0001",
            Filler(3000),
            Filler(2000),
            []);

        Assert.False(shrunk.Passed);
        Assert.Contains(shrunk.Issues, issue => issue.RuleKey == WorkLedgerRules.PolishShrunk);
        Assert.DoesNotContain(shrunk.Issues, issue => issue.RuleKey == WorkLedgerRules.WordCountOff);

        Assert.True(fixture.Review
            .Polished("Work-0001", "Chapter-0001", Filler(3000), Filler(2900), [])
            .Passed);
    }

    [Fact]
    public void AShortSourceOnlyEscapesTheDriftGateAndStillAnswersToTheTarget()
    {
        using WorksFixture fixture = new();

        string original = Filler(WorkLedgerThresholds.PolishGuardChars);

        fixture.Prompts.Words = 0;

        Assert.True(fixture.Review
            .Polished("Work-0001", "Chapter-0001", original, Filler(20), [])
            .Passed);

        fixture.Prompts.Words = 3000;

        AgentReview judged = fixture.Review.Polished(
            "Work-0001",
            "Chapter-0001",
            original,
            Filler(20),
            []);

        Assert.False(judged.Passed);
        Assert.Contains(judged.Issues, issue => issue.RuleKey == WorkLedgerRules.WordCountOff);
        Assert.DoesNotContain(judged.Issues, issue => issue.RuleKey == WorkLedgerRules.PolishShrunk);
    }

    [Fact]
    public void BothGatesCanFailAtOnceAndTheProseThatLandsIsStillTheOriginal()
    {
        using WorksFixture fixture = new();

        fixture.Prompts.Words = 3000;

        string original = Filler(3000);

        AgentReview judged = fixture.Review.Polished(
            "Work-0001",
            "Chapter-0001",
            original,
            Filler(1000),
            []);

        Assert.False(judged.Passed);
        Assert.Contains(judged.Issues, issue => issue.RuleKey == WorkLedgerRules.PolishShrunk);
        Assert.Contains(judged.Issues, issue => issue.RuleKey == WorkLedgerRules.WordCountOff);

        WorkPolishResult landed = fixture.Polish.Run(
            "Work-0001",
            "Chapter-0001",
            original,
            [],
            Text(Filler(1000)));

        Assert.False(landed.Landed);
        Assert.Equal(string.Empty, landed.Prose);
        Assert.Contains(landed.Issues, issue => issue.RuleKey == WorkLedgerRules.PolishShrunk);
    }

    [Fact]
    public void APolishThatMergesTheParagraphsIsRefusedEvenWhenEveryOtherGateHolds()
    {
        using WorksFixture fixture = new();

        fixture.Prompts.Words = 0;

        string[] paragraphs =
        [
            "剑光过后，山门只剩雪。",
            "林昭在雪里站了很久，才想起该走了。",
            "他没有回头，雪把脚印一寸一寸填平。"
        ];

        string original = string.Join("\n", paragraphs);

        Assert.Equal(3, WorkReview.Paragraphs(original));

        AgentReview merged = fixture.Review.Polished(
            "Work-0001",
            "Chapter-0001",
            original,
            string.Concat(paragraphs),
            []);

        Assert.False(merged.Passed);

        AgentIssue issue = Assert.Single(
            merged.Issues,
            candidate => candidate.RuleKey == WorkLedgerRules.PolishMerged);

        Assert.Equal([WorkAllocation.Count(1), WorkAllocation.Count(3)], issue.Arguments);

        Assert.Contains(merged.Issues, candidate => candidate.RuleKey == WorkLedgerRules.PolishUnchanged);
        Assert.DoesNotContain(merged.Issues, candidate => candidate.RuleKey == WorkLedgerRules.PolishShrunk);
        Assert.DoesNotContain(merged.Issues, candidate => candidate.RuleKey == WorkLedgerRules.WordCountOff);

        Assert.True(fixture.Review
            .Polished(
                "Work-0001",
                "Chapter-0001",
                original,
                string.Join("\n", paragraphs.Select(line => line + "了")),
                [])
            .Passed);
    }

    [Fact]
    public void BlankLinesAndTrailingNewlinesNeverCountAsParagraphsOfTheirOwn()
    {
        using WorksFixture fixture = new();

        fixture.Prompts.Words = 0;

        Assert.Equal(0, WorkReview.Paragraphs(string.Empty));
        Assert.Equal(0, WorkReview.Paragraphs("\n\n　 \n"));
        Assert.Equal(1, WorkReview.Paragraphs("只有一段"));
        Assert.Equal(1, WorkReview.Paragraphs("只有一段\n"));
        Assert.Equal(2, WorkReview.Paragraphs("第一段\r\n\r\n第二段"));
        Assert.Equal(2, WorkReview.Paragraphs("\n第一段\n　\n第二段\n\n"));

        string original = "第一段\n第二段";

        Assert.True(fixture.Review
            .Polished("Work-0001", "Chapter-0001", original, "第一段了\r\n\r\n第二段了", [])
            .Passed);
    }

    [Fact]
    public void ASinglePararaphSourceIsNeverJudgedAgainstTheParagraphGate()
    {
        using WorksFixture fixture = new();

        fixture.Prompts.Words = 0;

        Assert.DoesNotContain(
            fixture.Review.Polished("Work-0001", "Chapter-0001", Original, Polished, []).Issues,
            issue => issue.RuleKey == WorkLedgerRules.PolishMerged);
    }

    [Fact]
    public void TheToleranceGatesHaveExactlyOneHomeAndThatHomeIsTheConstantsFile()
    {
        string root = SourceRoot();

        string[] owners =
        [
            Path.Combine("Modules", "Works", "Shared", "Tables", "Ledger", "Works.Ledger.Thresholds.cs")
        ];

        (string Needle, string Why)[] watched =
        [
            ("WordCountFloorPercent = ", "正文下限"),
            ("WordCountCeilingPercent = ", "正文上限"),
            ("PolishFloorPercent = ", "润色下限"),
            ("PolishCeilingPercent = ", "润色上限"),
            ("PolishGuardChars = ", "短文豁免")
        ];

        List<string> offenders = [];

        foreach (string path in Directory.EnumerateFiles(
            Path.Combine(root, "Modules"),
            "*.cs",
            SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, path);

            if (owners.Contains(relative, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            string body = File.ReadAllText(path);

            foreach ((string needle, string why) in watched)
            {
                if (body.Contains(needle, StringComparison.Ordinal))
                {
                    offenders.Add($"{relative} 自己写了一份{why}");
                }
            }
        }

        Assert.Empty(offenders);

        string home = File.ReadAllText(Path.Combine(root, owners[0]));

        foreach ((string needle, string why) in watched)
        {
            Assert.Contains(needle, home, StringComparison.Ordinal);
            Assert.NotEqual(string.Empty, why);
        }
    }

    [Fact]
    public void NoPromptBodyEverWritesAGateNumberOfItsOwn()
    {
        string root = Path.Combine(
            SourceRoot(),
            "Modules",
            "Assistant",
            "Prompts",
            "Resources",
            "Prompts");

        string[] numbers =
        [
            WorkLedgerThresholds.WordCountFloorPercent.ToString(CultureInfo.InvariantCulture) + "%",
            WorkLedgerThresholds.WordCountCeilingPercent.ToString(CultureInfo.InvariantCulture) + "%",
            WorkLedgerThresholds.PolishFloorPercent.ToString(CultureInfo.InvariantCulture) + "%",
            WorkLedgerThresholds.PolishCeilingPercent.ToString(CultureInfo.InvariantCulture) + "%",
            "±5%"
        ];

        List<string> offenders = [];

        foreach (string path in Directory.EnumerateFiles(root, "*.txt", SearchOption.AllDirectories))
        {
            string body = File.ReadAllText(path);

            foreach (string number in numbers)
            {
                if (body.Contains(number, StringComparison.Ordinal))
                {
                    offenders.Add($"{Path.GetFileName(path)} 的正文里写着闸的数字 {number}");
                }
            }
        }

        Assert.Empty(offenders);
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

    [Fact]
    public void TheParagraphRuleTheModelReadsIsTheOneTheCodeEnforces()
    {
        Assert.Contains(
            "保持原文完全相同的情节走向、人物关系、叙事人称和段落划分",
            BuiltIn("Polish"),
            StringComparison.Ordinal);

        Assert.Equal(
            WorkLedgerRules.ProseFamily,
            WorkLedgerRules.Find(WorkLedgerRules.PolishMerged)!.Family);

        Assert.Equal(
            AgentIssueSeverity.Error,
            WorkLedgerRules.Find(WorkLedgerRules.PolishMerged)!.Severity);

        Assert.DoesNotContain(
            "{0}",
            WorkLedgerRules.Message(WorkLedgerRules.Issue(
                WorkLedgerRules.PolishMerged,
                WorkAllocation.Count(1),
                WorkAllocation.Count(9))),
            StringComparison.Ordinal);
    }

    private static readonly global::TY.Modules.Assistant.Prompts.PromptBuiltIns Library =
        new(Microsoft.Extensions.Logging.Abstractions.NullLogger<
            global::TY.Modules.Assistant.Prompts.PromptBuiltIns>.Instance);

    private static string BuiltIn(string key)
    {
        string body = Library.Body(key);

        Assert.NotEmpty(body);

        return body;
    }

    [Fact]
    public void TheGateNumbersTheModelSeesComeOutOfTheSameConstants()
    {
        using WorksFixture fixture = new();

        string polishFloor = WorkLedgerThresholds.PolishFloorPercent.ToString(CultureInfo.InvariantCulture);
        string polishCeiling = WorkLedgerThresholds.PolishCeilingPercent.ToString(CultureInfo.InvariantCulture);
        string floor = WorkLedgerThresholds.WordCountFloorPercent.ToString(CultureInfo.InvariantCulture);
        string ceiling = WorkLedgerThresholds.WordCountCeilingPercent.ToString(CultureInfo.InvariantCulture);

        string words = WorkInjectionTask.Gated(fixture.Schemas.Labels.PolishWords);
        string target = WorkInjectionTask.Gated(fixture.Schemas.Labels.PolishTarget);

        Assert.Contains(polishFloor + "%", words, StringComparison.Ordinal);
        Assert.Contains(polishCeiling + "%", words, StringComparison.Ordinal);
        Assert.Contains(floor + "%", target, StringComparison.Ordinal);
        Assert.Contains(ceiling + "%", target, StringComparison.Ordinal);

        string summary = fixture.Schemas.Summarize(WorkDomains.PolishKey);

        Assert.Contains(polishFloor + "%", summary, StringComparison.Ordinal);
        Assert.Contains(polishCeiling + "%", summary, StringComparison.Ordinal);
        Assert.Contains(floor + "%", summary, StringComparison.Ordinal);
        Assert.Contains(ceiling + "%", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("±5%", summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePolishTaskNamesTheTargetOnlyWhenTheGenrePromptHasOne()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.True(await fixture.Manuscript.TryWriteAsync(book.WorkId, book.ChapterId, Original, Token));

        fixture.Prompts.Words = 0;

        Assert.DoesNotContain(
            fixture.Schemas.Labels.PolishTarget![..6],
            Polishing(fixture, book),
            StringComparison.Ordinal);

        fixture.Prompts.Words = 3500;

        string asked = Polishing(fixture, book);

        Assert.Contains(fixture.Schemas.Labels.PolishTarget![..6], asked, StringComparison.Ordinal);
        Assert.Contains("3500", asked, StringComparison.Ordinal);
    }

    private static string Polishing(WorksFixture fixture, Book book)
    {
        return fixture.InjectionTask.Polishing(
            new AgentDomainCall(book.WorkId, WorkDomains.PolishKey)
            {
                ScopeId = book.ChapterId,
                Arguments = Query()
            }).Injection.Task;
    }

    private static bool Drifted(WorksFixture fixture, string original, int words)
    {
        return fixture.Review
            .Polished("Work-0001", "Chapter-0001", original, Filler(words), [])
            .Issues
            .Any(issue => issue.RuleKey is WorkLedgerRules.PolishShrunk or WorkLedgerRules.PolishOverflow);
    }

    private static string Filler(int words)
    {
        char[] written = new char[words];

        for (int index = 0; index < words; index++)
        {
            written[index] = (char)('一' + (index % 2000));
        }

        return new string(written);
    }

    [Fact]
    public void APolishThatFailsReviewLandsNothingInsteadOfFallingBackToTheOriginal()
    {
        using WorksFixture fixture = new();

        WorkPolishResult refused = fixture.Polish.Run(
            "Work-0001",
            "Chapter-0001",
            Original,
            ["林昭"],
            Text(Original.Replace("林昭", "那个人", StringComparison.Ordinal)));

        Assert.Empty(WorkHumanize.Rules);
        Assert.False(refused.Landed);
        Assert.Equal(string.Empty, refused.Prose);
        Assert.Contains(refused.Issues, issue => issue.RuleKey == WorkLedgerRules.PolishDropped);

        WorkPolishResult taken = fixture.Polish.Run(
            "Work-0001",
            "Chapter-0001",
            Original,
            ["林昭"],
            Text(Polished));

        Assert.True(taken.Landed);
        Assert.Equal(Polished, taken.Prose);

        Assert.False(fixture.Polish.Run("Work-0001", "Chapter-0001", string.Empty, [], Text(Polished)).Landed);
    }

    [Fact]
    public async Task APolishWithNoSourcePreparedWritesNothingAndStillReportsNoCard()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        AgentDomainCall written = await fixture.Domain(WorkDomains.PolishKey).WriteAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.PolishKey)
            {
                ScopeId = book.ChapterId,
                Arguments = fixture.Stamped(new AgentDomainCall(book.WorkId, WorkDomains.ManuscriptKey)).Arguments,
                Generated = Text(Polished)
            },
            Token);

        Assert.Empty(written.Entries);
        Assert.Equal(string.Empty, fixture.Manuscript.Read(book.WorkId, book.ChapterId));
    }

    [Fact]
    public async Task APolishThatChangesNothingLandsNoCardAndLeavesTheChapterRejected()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        await BookAsync(fixture, book);

        IAgentDomain polish = Domains(fixture).Find(WorkDomains.PolishKey)!;

        AgentPreparation prepared = await polish.PrepareAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.PolishKey)
            {
                ScopeId = book.ChapterId,
                Arguments = Query()
            },
            Token);

        AgentDomainCall written = await polish.WriteAsync(
            prepared.Call with { Generated = Text("  " + Original.Replace("，", "， ", StringComparison.Ordinal)) },
            Token);

        Assert.Empty(written.Entries);
        Assert.Equal(Original, fixture.Manuscript.Read(book.WorkId, book.ChapterId));

        WorkPolishMark mark = Assert.IsType<WorkPolishMark>(fixture.Manuscript.Polish(book.WorkId, book.ChapterId));

        Assert.Equal(WorkPolishState.Rejected, mark.State);
        Assert.Contains(mark.Issues, issue => issue.RuleKey == WorkLedgerRules.PolishUnchanged);
    }

    [Fact]
    public async Task APolishRecordsItsStatusAtEveryStepAndTheReaderSeesThatStatusNotTheProse()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        await BookAsync(fixture, book);

        IAgentDomain polish = Domains(fixture).Find(WorkDomains.PolishKey)!;

        JsonElement untouched = Assert.IsType<JsonElement>(await polish.ReadAsync(book.WorkId, book.ChapterId, Token));

        Assert.Equal(nameof(WorkPolishState.None), untouched.GetProperty("state").GetString());
        Assert.Equal(fixture.Schemas.Notices.PolishNone, untouched.GetProperty("meaning").GetString());

        AgentPreparation prepared = await polish.PrepareAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.PolishKey)
            {
                ScopeId = book.ChapterId,
                Arguments = Query()
            },
            Token);

        WorkPolishMark started = Assert.IsType<WorkPolishMark>(fixture.Manuscript.Polish(book.WorkId, book.ChapterId));

        Assert.Equal(WorkPolishState.Running, started.State);
        Assert.Equal(WorkManuscript.Words(Original), started.Before);
        Assert.Equal(fixture.Clock.GetUtcNow(), started.At);

        RecordingDomainHost host = new((_, _, _, _) => ValueTask.FromResult<AgentDomainRun?>(
            new AgentDomainRun(Text(Polished), 0, 0, 0)));

        AgentAttempt attempt = Assert.IsType<AgentAttempt>(
            await AgentRewrites.RunAsync(polish, prepared, host, null, null, Token));

        Assert.True(attempt.Review.Passed);

        WorkPolishMark reviewed = Assert.IsType<WorkPolishMark>(fixture.Manuscript.Polish(book.WorkId, book.ChapterId));

        Assert.Equal(WorkPolishState.Running, reviewed.State);
        Assert.Equal(WorkManuscript.Words(Polished), reviewed.After);

        Assert.Single((await polish.WriteAsync(attempt.Call, Token)).Entries);

        WorkPolishMark landed = Assert.IsType<WorkPolishMark>(fixture.Manuscript.Polish(book.WorkId, book.ChapterId));

        Assert.Equal(WorkPolishState.Polished, landed.State);
        Assert.Equal(WorkManuscript.Words(Original), landed.Before);
        Assert.Equal(WorkManuscript.Words(Polished), landed.After);
        Assert.Empty(landed.Issues);

        JsonElement report = Assert.IsType<JsonElement>(await polish.ReadAsync(book.WorkId, book.ChapterId, Token));

        Assert.Equal(JsonValueKind.Object, report.ValueKind);
        Assert.Equal(nameof(WorkPolishState.Polished), report.GetProperty("state").GetString());
        Assert.Equal(fixture.Schemas.Notices.PolishDone, report.GetProperty("meaning").GetString());
        Assert.Equal(WorkManuscript.Words(Polished), report.GetProperty("words").GetInt32());
        Assert.Equal(WorkManuscript.Words(Original), report.GetProperty("before").GetInt32());
        Assert.Equal(WorkManuscript.Words(Polished), report.GetProperty("after").GetInt32());
        Assert.Equal(
            ["state", "meaning", "words", "at", "before", "after"],
            report.EnumerateObject().Select(property => property.Name));

        AgentEntryRef listed = Assert.Single(
            await polish.ListAsync(book.WorkId, null, Token),
            entry => entry.EntryId == book.ChapterId);

        Assert.Equal(WorkDomains.PolishKey, listed.DomainKey);
        Assert.Equal(nameof(WorkPolishState.Polished), listed.Category);

        Assert.Null(await polish.ReadAsync(book.WorkId, "Chapter-0404", Token));
    }

    [Fact]
    public async Task ARejectedPolishTellsTheReaderWhyItFailed()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        await BookAsync(fixture, book);

        IAgentDomain polish = Domains(fixture).Find(WorkDomains.PolishKey)!;

        RecordingDomainHost host = new((_, _, _, _) => ValueTask.FromResult<AgentDomainRun?>(
            new AgentDomainRun(
                Text(Original.Replace("林昭", "那个人", StringComparison.Ordinal)),
                0,
                0,
                0)));

        AgentPreparation prepared = await polish.PrepareAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.PolishKey)
            {
                ScopeId = book.ChapterId,
                Arguments = Query()
            },
            Token);

        AgentAttempt attempt = Assert.IsType<AgentAttempt>(
            await AgentRewrites.RunAsync(polish, prepared, host, null, null, Token));

        Assert.Empty((await polish.WriteAsync(attempt.Call, Token)).Entries);

        WorkPolishIssue dropped = Assert.Single(
            Assert.IsType<WorkPolishMark>(fixture.Manuscript.Polish(book.WorkId, book.ChapterId)).Issues,
            issue => issue.RuleKey == WorkLedgerRules.PolishDropped);

        JsonElement report = Assert.IsType<JsonElement>(await polish.ReadAsync(book.WorkId, book.ChapterId, Token));

        Assert.Equal(nameof(WorkPolishState.Rejected), report.GetProperty("state").GetString());
        Assert.Equal(fixture.Schemas.Notices.PolishRejected, report.GetProperty("meaning").GetString());
        Assert.Contains(
            WorkLedgerRules.Message(WorkLedgerRules.Issue(dropped.RuleKey, [.. dropped.Arguments])),
            report.GetProperty("reasons").EnumerateArray().Select(reason => reason.GetString()));

        Assert.Equal(
            nameof(WorkPolishState.Rejected),
            Assert.Single(await polish.ListAsync(book.WorkId, null, Token), entry => entry.EntryId == book.ChapterId)
                .Category);
    }

    [Fact]
    public async Task APolishThatPassesReviewButCannotBeWrittenSaysSoInsteadOfLookingUnfinished()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        await BookAsync(fixture, book);

        IAgentDomain polish = Domains(fixture).Find(WorkDomains.PolishKey)!;

        AgentPreparation prepared = await polish.PrepareAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.PolishKey)
            {
                ScopeId = book.ChapterId,
                Arguments = Query()
            },
            Token);

        Directory.CreateDirectory(
            fixture.Layout.ManuscriptFile(book.WorkId, book.ChapterId) + WorkManuscript.TempSuffix);

        AgentDomainCall written = await polish.WriteAsync(prepared.Call with { Generated = Text(Polished) }, Token);

        Assert.Empty(written.Entries);
        Assert.Equal(WorkLedgerRules.PolishWriteFailed, Assert.Single(written.Issues).RuleKey);
        Assert.Equal(Original, fixture.Manuscript.Read(book.WorkId, book.ChapterId));

        WorkPolishMark mark = Assert.IsType<WorkPolishMark>(fixture.Manuscript.Polish(book.WorkId, book.ChapterId));

        Assert.Equal(WorkPolishState.Rejected, mark.State);
        Assert.Equal(WorkLedgerRules.PolishWriteFailed, Assert.Single(mark.Issues).RuleKey);

        JsonElement report = Assert.IsType<JsonElement>(await polish.ReadAsync(book.WorkId, book.ChapterId, Token));

        Assert.Contains(
            WorksLedgerText.NoticePolishWriteFailed,
            report.GetProperty("reasons").EnumerateArray().Select(reason => reason.GetString()));
    }

    [Fact]
    public async Task RewritingTheProseClearsTheLastPolishButSavingTheSameProseKeepsIt()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        await BookAsync(fixture, book);

        IAgentDomain manuscript = Domains(fixture).Find(WorkDomains.ManuscriptKey)!;

        fixture.Manuscript.Judged(book.WorkId, book.ChapterId, WorkPolishState.Polished, 10, []);

        await manuscript.WriteAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.ManuscriptKey)
            {
                ScopeId = book.ChapterId,
                Arguments = fixture.Stamped(new AgentDomainCall(book.WorkId, WorkDomains.ManuscriptKey)).Arguments,
                Generated = Text(Original)
            },
            Token);

        Assert.Equal(
            WorkPolishState.Polished,
            Assert.IsType<WorkPolishMark>(fixture.Manuscript.Polish(book.WorkId, book.ChapterId)).State);

        await manuscript.WriteAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.ManuscriptKey)
            {
                ScopeId = book.ChapterId,
                Arguments = fixture.Stamped(new AgentDomainCall(book.WorkId, WorkDomains.ManuscriptKey)).Arguments,
                Generated = Text(Polished)
            },
            Token);

        Assert.Equal(Polished, fixture.Manuscript.Read(book.WorkId, book.ChapterId));
        Assert.Null(fixture.Manuscript.Polish(book.WorkId, book.ChapterId));
    }

    [Fact]
    public void OnlyWhitespaceDifferencesStillCountAsAnUnchangedPolish()
    {
        Assert.True(WorkReview.Unchanged("剑光过后，山门只剩雪。\n林昭站着。", "  剑光过后， 山门只剩雪。\r\n\r\n林昭站着。 "));
        Assert.True(WorkReview.Unchanged(string.Empty, " \n "));
        Assert.False(WorkReview.Unchanged("剑光过后，山门只剩雪。", "剑光过后，山门只剩下雪。"));
        Assert.False(WorkReview.Unchanged("剑光过后", "剑光过后。"));
        Assert.False(WorkReview.Unchanged("剑光过后。", "剑光过后"));
    }

    private static string Declared(Book book)
    {
        return $"\"CharacterStates\":[{{\"Character\":\"{book.CharacterId}\",\"Level\":\"筑基\"}}]";
    }

    private static async Task BookAsync(WorksFixture fixture, Book book)
    {
        IAgentDomain manuscript = Domains(fixture).Find(WorkDomains.ManuscriptKey)!;

        AgentDomainCall produced = new(book.WorkId, WorkDomains.ManuscriptKey)
        {
            ScopeId = book.ChapterId,
            Generated = Produced(Original, Declared(book))
        };

        Assert.True((await manuscript.ReviewAsync(produced, Token)).Passed);

        Assert.Single((await manuscript.WriteAsync(fixture.Stamped(produced), Token)).Entries);
        Assert.Equal(Original, fixture.Manuscript.Read(book.WorkId, book.ChapterId));
        Assert.Equal(WorkLedgerStanding.Booked, fixture.Manuscript.Standing(book.WorkId, book.ChapterId));
    }

    private static IReadOnlyList<string> Required(JsonElement schema)
    {
        return
        [
            .. schema.GetProperty("required")
                .EnumerateArray()
                .Select(value => value.GetString() ?? string.Empty)
        ];
    }

    private static WorkDigestRow Digest(WorksFixture fixture, Book book)
    {
        return Assert.Single(fixture.Memory.Digests(book.WorkId, book.VolumeId));
    }

    private static int Words(WorksFixture fixture, Book book)
    {
        return fixture.Storage
            .Entries(book.WorkId, WorkDomains.ChapterKey)
            .First(entry => entry.Id == book.ChapterId)
            .Words;
    }

    private static AgentDomains Domains(WorksFixture fixture)
    {
        return new AgentDomains(
            WorkAgentDomains.Keys.Select(key => (IAgentDomain)fixture.Domain(key)),
            new RecordingLogger<AgentDomains>());
    }

    private static JsonElement Query()
    {
        return Json("{\"" + WorkArguments.Query + "\":\"写这一章\"}");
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

        await fixture.Structure.RenameAsync(work.Id, WorkDomains.CharacterKey, character.Id, "林昭", Token);

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.ChapterKey,
            chapter.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(1),
                ["Characters"] = WorkPlaceholders.Words([character.Id])
            },
            null,
            null,
            Token);

        await fixture.PackAsync(work.Id, Token);

        return new Book(work.Id, volume.Id, chapter.Id, character.Id);
    }

    private static JsonElement Json(string body)
    {
        using JsonDocument document = JsonDocument.Parse(body);

        return document.RootElement.Clone();
    }

    private static JsonElement Text(string body)
    {
        return Json(JsonSerializer.Serialize(body));
    }

    private static JsonElement Produced(string prose, string body)
    {
        string filled = string.Join(
            ",",
            WorkLedger.All
                .Where(partition => !body.Contains("\"" + partition.Key + "\"", StringComparison.Ordinal))
                .Select(partition => "\"" + partition.Key + "\":" + (partition.Single ? "{}" : "[]")));

        return Json("{\"text\":" + JsonSerializer.Serialize(prose) + ",\"changes\":{" + body + "," + filled + "}}");
    }
}
