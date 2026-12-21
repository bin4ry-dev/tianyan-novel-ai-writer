using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksReviewTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ProseWithoutItsChangesFailsAtTheProtocolLevelInsteadOfLosingTheLedger()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkReviewResult loose = fixture.Review.Run(book.WorkId, book.ChapterId, Json("\"只是一段文本\""));

        Assert.False(loose.Passed);
        Assert.Equal(
            WorkLedgerRules.ChangesShapeBroken,
            Assert.Single(loose.Review.Issues).RuleKey);

        WorkReviewResult partial = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Json("{\"text\":\"正文\",\"changes\":{\"CharacterStates\":[]}}"));

        Assert.False(partial.Passed);
        Assert.Equal(
            WorkLedgerRules.ChangesPartitionMissing,
            Assert.Single(partial.Review.Issues).RuleKey);
    }

    [Fact]
    public async Task AFullLedgerWithAnEmptyProseIsRefusedNoMatterWhetherAWordTargetWasAsked()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        foreach (int target in new[] { 0, 3500 })
        {
            fixture.Prompts.Words = target;

            foreach (string blank in new[] { string.Empty, "   ", "\n\n\t" })
            {
                WorkReviewResult empty = fixture.Review.Run(
                    book.WorkId,
                    book.ChapterId,
                    Changes(string.Empty, blank));

                Assert.False(empty.Passed, target + "/" + blank.Length);
                Assert.Equal(
                    WorkLedgerRules.ProseEmpty,
                    Assert.Single(empty.Review.Issues).RuleKey);
            }
        }

        fixture.Prompts.Words = 3500;

        Assert.DoesNotContain(
            fixture.Review
                .Run(book.WorkId, book.ChapterId, Changes(string.Empty, Prose(3500)))
                .Review
                .Issues,
            issue => issue.RuleKey == WorkLedgerRules.ProseEmpty);
    }

    [Fact]
    public void AnEmptyProseAsksForAWholeRewriteRatherThanAChangesOnlyRound()
    {
        Assert.True(WorkLedgerRules.Rewrites(WorkLedgerRules.ProseEmpty));
        Assert.True(WorkRewrite.Prose(new AgentReview(
            false,
            [WorkLedgerRules.Issue(WorkLedgerRules.ProseEmpty)])));
    }

    [Fact]
    public async Task ANameIsResolvedIntoItsIdAndAnUnresolvableAnchorDropsTheWholeRow()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkReviewResult result = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes($"\"CharacterStates\":[{{\"Character\":\"林昭\",\"Level\":\"筑基\"}},"
                + "{\"Character\":\"没有这个人\",\"Level\":\"炼气\"}]"));

        IReadOnlyList<WorkLedgerEntry> rows = result.Canonical.Changes[WorkLedger.CharacterStatesKey];

        Assert.Single(rows);
        Assert.Equal(book.CharacterId, WorkLedgerStore.Text(rows[0], "Character"));

        Assert.Contains(result.Canonical.Notes, note => note.Wanted == "林昭" && note.Resolved == book.CharacterId);
        Assert.Contains(result.Canonical.Dropped, note => note.Wanted == "没有这个人");
        Assert.DoesNotContain(
            result.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.ChangesUnknownEntity);
        Assert.Contains(
            result.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.ChangesDropped
                && issue.Severity == AgentIssueSeverity.Notice);
    }

    [Fact]
    public async Task ANameOnlyLandsADraftWhenTheModelSaysWhatItIsCalled()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkReviewResult bare = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes("\"CharacterPlaces\":[{\"Character\":\"林昭\",\"To\":\"街角的面摊\"}]"));

        Assert.Empty(fixture.Entities.All(book.WorkId));
        Assert.Contains(
            bare.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.ChangesDropped);

        WorkReviewResult named = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes("\"CharacterPlaces\":[{\"Character\":\"林昭\",\"To\":\"\",\"ToName\":\"街角的面摊\"}]"));

        Assert.Single(named.Canonical.Appended);
        Assert.Empty(fixture.Entities.All(book.WorkId));
        Assert.Contains(
            named.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.EntityAppended);
    }

    [Fact]
    public async Task AFabricatedIdStaysAnErrorWhileAnUnmatchedNameIsOnlyANotice()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkReviewResult invented = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes("\"PlotPoints\":[{\"Plot\":\"Plot-0404\",\"Context\":\"编的\"}]"));

        Assert.Contains(
            invented.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.ChangesUnknownEntity
                && issue.Severity == AgentIssueSeverity.Error);
        Assert.False(invented.Passed);

        WorkReviewResult spoken = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes("\"PlotPoints\":[{\"Plot\":\"没登记的剧情\",\"Context\":\"提了一句\"}]"));

        Assert.Contains(
            spoken.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.ChangesDropped
                && issue.Severity == AgentIssueSeverity.Notice);
        Assert.DoesNotContain(
            spoken.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.ChangesUnknownEntity);
    }

    [Fact]
    public async Task ARejectedAttemptLeavesNeitherTheDomainIndexNorTheRegistryTouched()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        int places = fixture.Storage.Entries(book.WorkId, WorkDomains.PlaceKey).Count;

        fixture.Store.Writes.Clear();

        WorkReviewResult failed = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes(
                "\"CharacterPlaces\":[{\"Character\":\"林昭\",\"From\":\"没登记的出发地\","
                    + "\"To\":\"\",\"ToName\":\"街角的面摊\"}],"
                    + "\"FactionStates\":[{\"Faction\":\"Faction-0404\",\"Status\":\"覆灭\"}]"));

        Assert.False(failed.Passed);
        Assert.Single(failed.Canonical.Appended);
        Assert.Equal(places, fixture.Storage.Entries(book.WorkId, WorkDomains.PlaceKey).Count);
        Assert.Empty(fixture.Entities.All(book.WorkId));
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task ARewriteKeepsTheDraftIdAndOnlyTheBookingLandsIt()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        JsonElement said = Changes("\"CharacterPlaces\":[{\"Character\":\"林昭\",\"To\":\"\",\"ToName\":\"街角的面摊\"}]");

        WorkReviewResult first = fixture.Review.Run(book.WorkId, book.ChapterId, said);
        WorkReviewResult second = fixture.Review.Run(book.WorkId, book.ChapterId, said);

        WorkEntityRow drafted = Assert.Single(second.Canonical.Appended);

        Assert.Equal(Assert.Single(first.Canonical.Appended).Id, drafted.Id);
        Assert.Empty(fixture.Entities.All(book.WorkId));

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.ChapterId,
            second.Canonical.Changes,
            string.Empty,
            second.Review.Issues,
            second.Canonical.Appended,
            Token);

        WorkEntityRow booked = Assert.Single(fixture.Entities.All(book.WorkId));

        Assert.Equal(drafted.Id, booked.Id);
        Assert.Equal("街角的面摊", booked.Name);
        Assert.Equal(book.ChapterId, booked.FirstChapter);
        Assert.Equal(
            booked.Id,
            WorkLedgerStore.Text(
                Assert.Single(fixture.Ledger.State(book.WorkId, WorkLedger.CharacterPlacesKey).History),
                WorkLedger.ToField));
    }

    [Fact]
    public async Task ADraftWhoseNumberWasTakenMeanwhileIsRenumberedEverywhereAtBooking()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkReviewResult result = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes("\"CharacterPlaces\":[{\"Character\":\"林昭\",\"To\":\"\",\"ToName\":\"街角的面摊\"}]"));

        string provisional = Assert.Single(result.Canonical.Appended).Id;

        WorkEntityRow taken = fixture.Entities.Append(
            book.WorkId,
            WorkLedger.DraftPlaceKind,
            "城隍庙",
            string.Empty,
            WorkEntityOrigin.Authored);

        Assert.Equal(provisional, taken.Id);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.ChapterId,
            result.Canonical.Changes,
            string.Empty,
            result.Review.Issues,
            result.Canonical.Appended,
            Token);

        WorkEntityRow booked = Assert.Single(
            fixture.Entities.All(book.WorkId),
            entity => entity.Name == "街角的面摊");

        Assert.NotEqual(provisional, booked.Id);
        Assert.Equal(
            booked.Id,
            WorkLedgerStore.Text(
                Assert.Single(fixture.Ledger.State(book.WorkId, WorkLedger.CharacterPlacesKey).History),
                WorkLedger.ToField));

        WorkIssueRow told = Assert.Single(
            fixture.Issues.Rows(book.WorkId, book.VolumeId),
            row => row.RuleKey == WorkLedgerRules.EntityAppended);

        Assert.Contains(booked.Id, told.Arguments);
        Assert.DoesNotContain(provisional, told.Arguments);
    }

    [Fact]
    public async Task ReBookingAChapterThatNoLongerMentionsItsDraftClearsTheDraft()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkReviewResult first = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes("\"CharacterPlaces\":[{\"Character\":\"林昭\",\"To\":\"\",\"ToName\":\"街角的面摊\"}]"));

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.ChapterId,
            first.Canonical.Changes,
            string.Empty,
            first.Review.Issues,
            first.Canonical.Appended,
            Token);

        Assert.Single(fixture.Entities.All(book.WorkId));

        WorkReviewResult second = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes($"\"CharacterStates\":[{{\"Character\":\"{book.CharacterId}\",\"Level\":\"筑基\"}}]"));

        Assert.True(second.Passed, string.Join(" / ", second.Review.Issues.Select(issue => issue.RuleKey)));

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.ChapterId,
            second.Canonical.Changes,
            string.Empty,
            second.Review.Issues,
            second.Canonical.Appended,
            Token);

        Assert.Empty(fixture.Entities.All(book.WorkId));
        Assert.Empty(fixture.Ledger.State(book.WorkId, WorkLedger.CharacterPlacesKey).History);
    }

    [Fact]
    public async Task ADraftCanBeMergedIntoAnEntryItsDomainAlreadyHas()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        string drafted = await BookedDraftAsync(fixture, book, "街角的面摊");
        int places = fixture.Storage.Entries(book.WorkId, WorkDomains.PlaceKey).Count;

        Assert.False(fixture.Ledger.Merge(book.WorkId, drafted, book.CharacterId));
        Assert.True(fixture.Ledger.Merge(book.WorkId, drafted, book.PlaceId));

        Assert.Null(fixture.Entities.Find(book.WorkId, drafted));
        Assert.Equal(places, fixture.Storage.Entries(book.WorkId, WorkDomains.PlaceKey).Count);
        Assert.Equal(
            book.PlaceId,
            WorkLedgerStore.Text(
                Assert.Single(fixture.Ledger.State(book.WorkId, WorkLedger.CharacterPlacesKey).History),
                WorkLedger.ToField));
    }

    [Fact]
    public async Task AnIdWhoseNameBelongsToAnotherEntryIsKeptButFlagged()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await fixture.Structure.RenameAsync(book.WorkId, WorkDomains.PlaceKey, book.PlaceId, "环城高架", Token);

        WorkIndexEntry other = Assert.IsType<WorkIndexEntry>(
            fixture.Structure.Declare(book.WorkId, WorkDomains.PlaceKey, "废弃的夜班公交总站"));

        WorkReviewResult crossed = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes($"\"CharacterPlaces\":[{{\"Character\":\"{book.CharacterId}\",\"To\":\"{book.PlaceId}\","
                + "\"ToName\":\"废弃的夜班公交总站\"}]"));

        AgentIssue flagged = Assert.Single(
            crossed.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.ChangesMismatched);

        Assert.Equal(AgentIssueSeverity.Warning, flagged.Severity);
        Assert.Equal([book.PlaceId, "废弃的夜班公交总站", other.Id], flagged.Arguments);
        Assert.Equal(
            book.PlaceId,
            WorkLedgerStore.Text(
                Assert.Single(crossed.Canonical.Changes[WorkLedger.CharacterPlacesKey]),
                WorkLedger.ToField));
        Assert.True(crossed.Passed);

        WorkReviewResult agreed = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes($"\"CharacterPlaces\":[{{\"Character\":\"{book.CharacterId}\",\"To\":\"{book.PlaceId}\","
                + "\"ToName\":\"环城高架\"}]"));

        Assert.DoesNotContain(
            agreed.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.ChangesMismatched);
    }

    private static async Task<string> BookedDraftAsync(WorksFixture fixture, Book book, string name)
    {
        WorkReviewResult result = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes("\"CharacterPlaces\":[{\"Character\":\"林昭\",\"To\":\"\",\"ToName\":\"" + name + "\"}]"));

        Assert.True(result.Passed, string.Join(" / ", result.Review.Issues.Select(issue => issue.RuleKey)));

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.ChapterId,
            result.Canonical.Changes,
            string.Empty,
            result.Review.Issues,
            result.Canonical.Appended,
            Token);

        return WorkLedgerStore.Text(
            Assert.Single(fixture.Ledger.State(book.WorkId, WorkLedger.CharacterPlacesKey).History),
            WorkLedger.ToField);
    }

    [Fact]
    public async Task APlaceThatDoesNotExistYetBecomesADraftAndLeavesThePlaceDomainAlone()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        int before = fixture.Storage.Entries(book.WorkId, WorkDomains.PlaceKey).Count;

        WorkReviewResult result = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes("\"CharacterPlaces\":[{\"Character\":\"林昭\",\"To\":\"\",\"ToName\":\"街角的面摊\"}]"));

        WorkLedgerEntry row = Assert.Single(result.Canonical.Changes[WorkLedger.CharacterPlacesKey]);
        string arrived = WorkLedgerStore.Text(row, WorkLedger.ToField);

        Assert.True(WorkIdentity.IsValid(arrived, WorkLedger.DraftPlaceKind), arrived);

        Assert.Equal(before, fixture.Storage.Entries(book.WorkId, WorkDomains.PlaceKey).Count);
        Assert.Empty(fixture.Entities.All(book.WorkId));

        WorkEntityRow drafted = Assert.Single(result.Canonical.Appended);

        Assert.Equal(arrived, drafted.Id);
        Assert.Equal("街角的面摊", drafted.Name);
        Assert.Equal(WorkLedger.DraftPlaceKind, drafted.Kind);
        Assert.Equal(book.ChapterId, drafted.FirstChapter);
        Assert.Equal(WorkEntityOrigin.Declared, drafted.Origin);

        Assert.Contains(
            result.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.EntityAppended
                && issue.Severity == AgentIssueSeverity.Notice);
        Assert.DoesNotContain(
            result.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.EntityMissing);
        Assert.True(result.Passed);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.ChapterId,
            result.Canonical.Changes,
            string.Empty,
            result.Review.Issues,
            result.Canonical.Appended,
            Token);

        WorkEntityRow booked = Assert.Single(fixture.Entities.All(book.WorkId));

        Assert.Equal(arrived, booked.Id);
        Assert.Equal(book.ChapterId, booked.FirstChapter);
        Assert.Equal(before, fixture.Storage.Entries(book.WorkId, WorkDomains.PlaceKey).Count);
    }

    [Fact]
    public async Task ADraftIsPromotedIntoItsDomainAndTakesItsLedgerRecordsAlong()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        string drafted = await BookedDraftAsync(fixture, book, "街角的面摊");

        WorkIndexEntry created = Assert.IsType<WorkIndexEntry>(
            fixture.Structure.Declare(book.WorkId, WorkDomains.PlaceKey, "街角的面摊"));

        Assert.True(fixture.Ledger.Promote(book.WorkId, drafted, created.Id));

        Assert.Null(fixture.Entities.Find(book.WorkId, drafted));
        Assert.Equal(
            created.Id,
            WorkLedgerStore.Text(
                fixture.Ledger.State(book.WorkId, WorkLedger.CharacterPlacesKey).History[0],
                WorkLedger.ToField));
    }

    [Fact]
    public async Task ANameWithTheIdInBracketsIsAcceptedAndANewPropIsAppendedToTheRegistry()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkReviewResult result = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes($"\"CharacterPlaces\":[{{\"Character\":\"林昭（{book.CharacterId}）\",\"To\":\"{book.PlaceId}\"}}],"
                + "\"Props\":[{\"Prop\":\"玄铁剑\",\"Status\":\"在鞘中\"}]"));

        Assert.Equal(
            book.CharacterId,
            WorkLedgerStore.Text(result.Canonical.Changes[WorkLedger.CharacterPlacesKey][0], "Character"));

        WorkEntityRow appended = Assert.Single(result.Canonical.Appended);

        Assert.Equal("玄铁剑", appended.Name);
        Assert.Equal(WorkLedger.PropKind, appended.Kind);
        Assert.Equal(WorkEntityOrigin.Declared, appended.Origin);
        Assert.Contains(
            result.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.EntityAppended && issue.Arguments.Contains(appended.Id));

        Assert.True(result.Passed, string.Join(" / ", result.Review.Issues.Select(issue => issue.RuleKey)));
    }

    [Fact]
    public async Task TheSameNewNameTwiceInOneChapterLandsOnOneEntity()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkReviewResult result = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes("\"Props\":[{\"Prop\":\"玄铁剑\",\"Status\":\"在鞘中\"},"
                + "{\"Prop\":\"玄铁剑\",\"Status\":\"出鞘\"}]"));

        WorkEntityRow appended = Assert.Single(result.Canonical.Appended);

        Assert.Equal("玄铁剑", appended.Name);
        Assert.All(
            result.Canonical.Changes[WorkLedger.PropsKey],
            row => Assert.Equal(appended.Id, WorkLedgerStore.Text(row, "Prop")));
    }

    [Fact]
    public async Task AnInventedIdIsCaughtByTheWhitelistWhileAForgottenOneOnlyEarnsANotice()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkReviewResult invented = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes("\"FactionStates\":[{\"Faction\":\"Faction-0404\",\"Status\":\"覆灭\"}]"));

        Assert.False(invented.Passed);
        Assert.Contains(
            invented.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.ChangesUnknownEntity);
    }

    [Fact]
    public async Task ASecretThatWalksBackwardIsAnErrorAndARepeatedKnowerIsOnlyANotice()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkEntityRow secret = fixture.Entities.Append(
            book.WorkId,
            WorkLedger.SecretKind,
            "身世",
            book.ChapterId,
            WorkEntityOrigin.Declared);

        WorkLedgerEntry before = new() { Chapter = book.ChapterId };

        before.Fields["Secret"] = WorkPlaceholders.Word(secret.Id);
        before.Fields["Status"] = WorkPlaceholders.Word("Revealed");
        before.Fields["Knowers"] = WorkPlaceholders.Words([book.CharacterId]);

        fixture.Ledger.Commit(
            book.WorkId,
            book.VolumeId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.SecretsKey] = [before]
            });

        string next = await NextChapterAsync(fixture, book);

        WorkReviewResult result = fixture.Review.Run(
            book.WorkId,
            next,
            Changes($"\"Secrets\":[{{\"Secret\":\"{secret.Id}\",\"Status\":\"Hidden\","
                + $"\"Knowers\":[\"{book.CharacterId}\"]}}]"));

        Assert.False(result.Passed);
        Assert.Contains(
            result.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.SecretStatusBackward
                && issue.Severity == AgentIssueSeverity.Error);
        Assert.Contains(
            result.Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.SecretKnowerRepeated
                && issue.Severity == AgentIssueSeverity.Notice);
    }

    [Fact]
    public async Task ARewrittenEarlierChapterIsJudgedAgainstWhatCameBeforeItNotAgainstLaterChapters()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        string later = await NextChapterAsync(fixture, book);

        WorkIndexEntry plot = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.PlotKey,
            null,
            WorkCategories.Fixed(WorkDomains.PlotKey)[0].Key,
            Token))!;

        WorkLedgerEntry resolved = new() { Chapter = later };

        resolved.Fields["Conflict"] = WorkPlaceholders.Word(plot.Id);
        resolved.Fields["Status"] = WorkPlaceholders.Word("Resolved");

        fixture.Ledger.Commit(
            book.WorkId,
            book.VolumeId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.ConflictsKey] = [resolved]
            });

        JsonElement active = Changes($"\"Conflicts\":[{{\"Conflict\":\"{plot.Id}\",\"Status\":\"Active\"}}]");

        Assert.DoesNotContain(
            fixture.Review.Run(book.WorkId, book.ChapterId, active).Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.ConflictBackward);

        string last = await NextChapterAsync(fixture, book);

        Assert.Contains(
            fixture.Review.Run(book.WorkId, last, active).Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.ConflictBackward);
    }

    [Fact]
    public async Task TheWordCountAndTheRepeatCheckBothStopTheChapter()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Prompts.Words = 3000;

        WorkReviewResult thin = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes(string.Empty, new string('字', 100)));

        Assert.False(thin.Passed);
        Assert.Contains(thin.Review.Issues, issue => issue.RuleKey == WorkLedgerRules.WordCountOff);

        string paragraph = new('甲', 80);

        fixture.Prompts.Words = 0;

        WorkReviewResult looping = fixture.Review.Run(
            book.WorkId,
            book.ChapterId,
            Changes(string.Empty, paragraph + "\n" + paragraph));

        Assert.False(looping.Passed);
        Assert.Contains(looping.Review.Issues, issue => issue.RuleKey == WorkLedgerRules.ParagraphRepeated);
    }

    [Fact]
    public async Task TheWordCountIsJudgedAgainstTheGenrePromptAndSkippedWhenThePromptDoesNotSayOne()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        string prose = Prose(1500);

        fixture.Prompts.Words = 3500;

        Assert.Contains(
            fixture.Review.Run(book.WorkId, book.ChapterId, Changes(string.Empty, prose)).Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.WordCountOff);

        fixture.Prompts.Words = 1500;

        Assert.DoesNotContain(
            fixture.Review.Run(book.WorkId, book.ChapterId, Changes(string.Empty, prose)).Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.WordCountOff);

        fixture.Prompts.Words = 0;

        Assert.DoesNotContain(
            fixture.Review.Run(book.WorkId, book.ChapterId, Changes(string.Empty, Prose(10))).Review.Issues,
            issue => issue.RuleKey == WorkLedgerRules.WordCountOff);
    }

    [Fact]
    public async Task TheProseGateIsSixtyTwoToOneThirtyEightPercentWithBothEndsInside()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Prompts.Words = 3000;

        Assert.Equal(1860, WorkLedgerThresholds.WordFloor(3000));
        Assert.Equal(4140, WorkLedgerThresholds.WordCeiling(3000));

        Assert.False(Off(fixture, book, 1860));
        Assert.False(Off(fixture, book, 4140));
        Assert.True(Off(fixture, book, 1859));
        Assert.True(Off(fixture, book, 4141));
    }

    [Fact]
    public async Task TheProseGateCountsEffectiveWordsSoWhitespaceNeverPadsAChapter()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Prompts.Words = 3000;

        string thin = Prose(1000);
        string padded = thin + new string(' ', 2000) + new string('\u3000', 2000);

        Assert.Equal(WorkManuscript.Words(thin), WorkManuscript.Words(padded));
        Assert.True(Off(fixture, book, padded));

        string sized = Prose(1900) + string.Concat(Enumerable.Repeat("\r\n　 ", 700));

        Assert.True(sized.Length > WorkLedgerThresholds.WordCeiling(3000));
        Assert.False(Off(fixture, book, sized));
    }

    [Fact]
    public async Task TheProseGateIsSkippedWholeWhenTheGenrePromptNamesNoTarget()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Prompts.Words = 0;

        Assert.False(Off(fixture, book, 10));
        Assert.False(Off(fixture, book, 40_000));
    }

    [Fact]
    public async Task AWidenedProseGateLetsThroughTheChapterTheDefaultGateTurnedBack()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Prompts.Words = 3000;

        Assert.True(Off(fixture, book, 1500));

        fixture.Gates.Save(new WorkWordGates { ProseFloor = 40, ProseCeiling = 200 });

        Assert.False(Off(fixture, book, 1500));

        fixture.Gates.Save(new WorkWordGates { ProseFloor = 90, ProseCeiling = 110 });

        Assert.True(Off(fixture, book, 1500));
    }

    [Fact]
    public async Task ClosingTheProseSwitchStopsTheWordCountFromJudgingAnything()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Prompts.Words = 3000;

        Assert.True(Off(fixture, book, 100));

        fixture.Gates.Save(new WorkWordGates { ProseChecked = false });

        Assert.False(Off(fixture, book, 100));
        Assert.False(Off(fixture, book, 40_000));

        fixture.Gates.Save(new WorkWordGates { ProseChecked = true });

        Assert.True(Off(fixture, book, 100));
    }

    [Fact]
    public void ClosingTheProseSwitchTakesThePolishWordGateDownWithIt()
    {
        using WorksFixture fixture = new();

        fixture.Prompts.Words = 0;

        string original = Prose(3000);
        string shrunk = Prose(1000);

        Assert.Contains(
            fixture.Review.Polished("Work-0001", "Chapter-0001", original, shrunk, []).Issues,
            issue => issue.RuleKey == WorkLedgerRules.PolishShrunk);

        fixture.Gates.Save(new WorkWordGates { ProseChecked = false, PolishChecked = true });

        Assert.DoesNotContain(
            fixture.Review.Polished("Work-0001", "Chapter-0001", original, shrunk, []).Issues,
            issue => issue.RuleKey == WorkLedgerRules.PolishShrunk);
    }

    [Fact]
    public void ThePolishSwitchClosesOnItsOwnWhileTheProseGateStaysOpen()
    {
        using WorksFixture fixture = new();

        fixture.Prompts.Words = 3000;

        string original = Prose(3000);
        string shrunk = Prose(1000);

        fixture.Gates.Save(new WorkWordGates { ProseChecked = true, PolishChecked = false });

        IReadOnlyList<AgentIssue> judged = fixture.Review
            .Polished("Work-0001", "Chapter-0001", original, shrunk, [])
            .Issues;

        Assert.DoesNotContain(judged, issue => issue.RuleKey == WorkLedgerRules.PolishShrunk);
        Assert.Contains(judged, issue => issue.RuleKey == WorkLedgerRules.WordCountOff);
    }

    [Fact]
    public void ALoweredPolishFloorLetsThroughThePolishTheDefaultOneTurnedBack()
    {
        using WorksFixture fixture = new();

        fixture.Prompts.Words = 0;

        string original = Prose(3000);
        string trimmed = Prose(2600);

        Assert.Contains(
            fixture.Review.Polished("Work-0001", "Chapter-0001", original, trimmed, []).Issues,
            issue => issue.RuleKey == WorkLedgerRules.PolishShrunk);

        fixture.Gates.Save(new WorkWordGates { PolishFloor = 80 });

        Assert.DoesNotContain(
            fixture.Review.Polished("Work-0001", "Chapter-0001", original, trimmed, []).Issues,
            issue => issue.RuleKey == WorkLedgerRules.PolishShrunk);
    }

    [Fact]
    public void TheTwoPolishEndsMoveOnTheirOwnSoALooseCeilingLeavesTheFloorWhereItWas()
    {
        using WorksFixture fixture = new();

        fixture.Prompts.Words = 0;

        string original = Prose(3000);
        string trimmed = Prose(2600);
        string grown = Prose(3400);

        fixture.Gates.Save(new WorkWordGates { PolishFloor = 93, PolishCeiling = 120 });

        Assert.Contains(
            fixture.Review.Polished("Work-0001", "Chapter-0001", original, trimmed, []).Issues,
            issue => issue.RuleKey == WorkLedgerRules.PolishShrunk);

        Assert.DoesNotContain(
            fixture.Review.Polished("Work-0001", "Chapter-0001", original, grown, []).Issues,
            issue => issue.RuleKey == WorkLedgerRules.PolishOverflow);
    }

    [Fact]
    public void TheNumbersTheModelReadsMoveWithTheGateTheCodeEnforces()
    {
        using WorksFixture fixture = new();

        fixture.Gates.Save(new WorkWordGates
        {
            ProseFloor = 55,
            ProseCeiling = 145,
            PolishFloor = 89,
            PolishCeiling = 111
        });

        string contract = fixture.Schemas.OutputContract(WorkDomains.ManuscriptKey);

        Assert.Contains("55%", contract, StringComparison.Ordinal);
        Assert.Contains("145%", contract, StringComparison.Ordinal);
        Assert.DoesNotContain("62%", contract, StringComparison.Ordinal);

        string summary = fixture.Schemas.Summarize(WorkDomains.PolishKey);

        Assert.Contains("89%", summary, StringComparison.Ordinal);
        Assert.Contains("111%", summary, StringComparison.Ordinal);
        Assert.Contains("55%", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("93%", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void ASavedGateClearsTheCachedPromptsInsteadOfServingTheOldRange()
    {
        using WorksFixture fixture = new();

        string before = fixture.Schemas.OutputContract(WorkDomains.ManuscriptKey);

        Assert.Contains("62%", before, StringComparison.Ordinal);

        fixture.Gates.Save(new WorkWordGates { ProseFloor = 50, ProseCeiling = 150 });

        string after = fixture.Schemas.OutputContract(WorkDomains.ManuscriptKey);

        Assert.Contains("50%", after, StringComparison.Ordinal);
        Assert.Contains("150%", after, StringComparison.Ordinal);
        Assert.DoesNotContain("62%", after, StringComparison.Ordinal);
    }

    private static bool Off(WorksFixture fixture, Book book, int words)
    {
        return Off(fixture, book, Prose(words));
    }

    private static bool Off(WorksFixture fixture, Book book, string prose)
    {
        return fixture.Review
            .Run(book.WorkId, book.ChapterId, Changes(string.Empty, prose))
            .Review
            .Issues
            .Any(issue => issue.RuleKey == WorkLedgerRules.WordCountOff);
    }

    private static string Prose(int length)
    {
        char[] written = new char[length];

        for (int index = 0; index < length; index++)
        {
            written[index] = (char)('一' + index);
        }

        return new string(written);
    }

    [Fact]
    public async Task TheFirstRoundAndBothRewriteRoundsAllAnswerToTheOneProseSchema()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Prompts.Words = 0;

        JsonElement schema = fixture.Schemas.Output(WorkDomains.ManuscriptKey);

        List<string> offenders = [];

        foreach ((string round, JsonElement payload) in new[]
        {
            ("初轮", Shaped(schema, "剑光过后，山门只剩雪。")),
            ("只重填变更", Shaped(schema, string.Empty)),
            ("整章重写", Shaped(schema, "整章重新写过一遍。"))
        })
        {
            Fits(schema, payload, round, offenders);

            Assert.NotEqual(
                WorkLedgerRules.ChangesShapeBroken,
                fixture.Review
                    .Run(book.WorkId, book.ChapterId, payload)
                    .Review
                    .Issues
                    .FirstOrDefault()?
                    .RuleKey);
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public async Task AProseObjectMissingEitherKeyOrCarryingAThirdOneIsOffTheSchemaAndOffTheReview()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        JsonElement schema = fixture.Schemas.Output(WorkDomains.ManuscriptKey);

        foreach (string body in new[]
        {
            "{\"text\":\"正文\"}",
            "{\"changes\":{}}",
            "{\"text\":\"正文\",\"changes\":{},\"note\":\"多给一格\"}"
        })
        {
            List<string> offenders = [];

            Fits(schema, Json(body), body, offenders);

            Assert.NotEmpty(offenders);

            Assert.False(fixture.Review.Run(book.WorkId, book.ChapterId, Json(body)).Passed, body);
        }
    }

    private static JsonElement Shaped(JsonElement schema, string prose)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            Instance(writer, schema, prose);
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    private static void Instance(Utf8JsonWriter writer, JsonElement schema, string prose)
    {
        switch (schema.TryGetProperty("type", out JsonElement kind) ? kind.GetString() : null)
        {
            case "object":
                writer.WriteStartObject();

                if (schema.TryGetProperty("properties", out JsonElement properties))
                {
                    foreach (JsonProperty property in properties.EnumerateObject())
                    {
                        writer.WritePropertyName(property.Name);

                        if (property.Name == WorkChanges.TextField)
                        {
                            writer.WriteStringValue(prose);

                            continue;
                        }

                        Instance(writer, property.Value, prose);
                    }
                }

                writer.WriteEndObject();

                break;

            case "array":
                writer.WriteStartArray();
                writer.WriteEndArray();

                break;

            case "integer":
                writer.WriteNumberValue(0);

                break;

            default:
                writer.WriteStringValue(
                    schema.TryGetProperty("enum", out JsonElement allowed)
                        && allowed.ValueKind == JsonValueKind.Array
                        && allowed.GetArrayLength() > 0
                            ? allowed[0].GetString() ?? string.Empty
                            : string.Empty);

                break;
        }
    }

    private static void Fits(JsonElement schema, JsonElement value, string round, List<string> offenders)
    {
        if (schema.TryGetProperty("type", out JsonElement kind)
            && kind.GetString() == "object"
            && value.ValueKind != JsonValueKind.Object)
        {
            offenders.Add($"{round} 的 {value.ValueKind} 不是 schema 要的对象");

            return;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        JsonElement properties = schema.TryGetProperty("properties", out JsonElement declared)
            ? declared
            : default;

        if (schema.TryGetProperty("required", out JsonElement required)
            && required.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement name in required.EnumerateArray())
            {
                if (name.GetString() is { Length: > 0 } key && !value.TryGetProperty(key, out _))
                {
                    offenders.Add($"{round} 缺必填格 {key}");
                }
            }
        }

        bool closed = schema.TryGetProperty("additionalProperties", out JsonElement extra)
            && extra.ValueKind == JsonValueKind.False;

        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (properties.ValueKind != JsonValueKind.Object
                || !properties.TryGetProperty(property.Name, out JsonElement child))
            {
                if (closed)
                {
                    offenders.Add($"{round} 多给了一格 {property.Name}");
                }

                continue;
            }

            Fits(child, property.Value, round + "." + property.Name, offenders);
        }
    }

    [Fact]
    public void TwoIdenticalParagraphsScoreOneAndTwoStrangersScoreNothing()
    {
        Assert.Equal(1, WorkRepetition.Alike("同一段话", "同一段话"), 3);
        Assert.Equal(0, WorkRepetition.Alike("甲乙丙丁", "戊己庚辛"), 3);
        Assert.Equal(
            WorkRepetition.Alike("同一段话", "另一段话"),
            WorkRepetition.Alike("同一段话".AsSpan(), "另一段话".AsSpan()),
            3);
    }

    private static JsonElement Changes(string body, string text = "这一章的正文")
    {
        string filled = string.Join(
            ",",
            WorkLedger.All.Select(partition => "\"" + partition.Key + "\":" + (partition.Single ? "{}" : "[]")));

        string merged = body.Length == 0
            ? filled
            : body + "," + string.Join(
                ",",
                WorkLedger.All
                    .Where(partition => !body.Contains("\"" + partition.Key + "\"", StringComparison.Ordinal))
                    .Select(partition => "\"" + partition.Key + "\":" + (partition.Single ? "{}" : "[]")));

        return Json(
            "{\"text\":" + JsonSerializer.Serialize(text) + ",\"changes\":{" + merged + "}}");
    }

    private static JsonElement Json(string body)
    {
        using JsonDocument document = JsonDocument.Parse(body);

        return document.RootElement.Clone();
    }

    private sealed record Book(string WorkId, string VolumeId, string ChapterId, string CharacterId, string PlaceId);

    private static async Task<string> NextChapterAsync(WorksFixture fixture, Book book)
    {
        WorkIndexEntry next = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            book.VolumeId,
            null,
            Token))!;

        return next.Id;
    }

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

        WorkIndexEntry place = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.PlaceKey,
            null,
            null,
            Token))!;

        await fixture.Structure.RenameAsync(work.Id, WorkDomains.CharacterKey, character.Id, "林昭", Token);

        return new Book(work.Id, volume.Id, chapter.Id, character.Id, place.Id);
    }
}
