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

public class WorksAnalysisSourceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WorkSourceBook Book()
    {
        return new WorkSourceBook("神秘复苏", "季越人", "都市异闻", 31887342, 3200, "Sample");
    }

    private static IReadOnlyList<WorkSourceChapter> Chapters()
    {
        return
        [
            new WorkSourceChapter(1, "第一章 苏醒", "开篇正文一。"),
            new WorkSourceChapter(2, "第二章 白纸人", "第二章正文。"),
            new WorkSourceChapter(3, "第三章 复苏", "第三章正文。")
        ];
    }

    private static JsonElement Empty()
    {
        using JsonDocument document = JsonDocument.Parse("{}");

        return document.RootElement.Clone();
    }

    private static AgentDomainCall Call(string workId)
    {
        return new AgentDomainCall(workId, WorkDomains.AnalysisKey) { Arguments = Empty() };
    }

    private static WorkDomainRow Analysis => WorkDomains.Find(WorkDomains.AnalysisKey)!;

    [Fact]
    public async Task AnalysisInjectsStoredSourceIntoTheTaskSegment()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.True(fixture.Source.TryStore(work.Id, Book(), Chapters()));

        AgentPreparation prep = await fixture.Injection.PrepareAsync(Analysis, Call(work.Id), Token);

        Assert.NotEqual(AgentInjection.None, prep.Injection);
        Assert.Contains("开篇正文一", prep.Injection.Task);
        Assert.Contains("第二章正文", prep.Injection.Task);
        Assert.Contains("引用", prep.Injection.Task);
        Assert.Equal(
            fixture.Schemas.Labels.AnalysisScopeSample,
            WorkInjection.SourceScope(prep.Call.Arguments));
    }

    [Fact]
    public async Task AnalysisInjectsAnUploadedAttachmentFromTheMainTurn()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        GenerationAttachment attachment = new("样本.txt", "第一个样本段落，出现了反转。第二个样本段落，人物做出选择。");

        AgentDomainCall call = Call(work.Id) with { Attachments = [attachment] };
        AgentPreparation prep = await fixture.Injection.PrepareAsync(Analysis, call, Token);

        Assert.Contains("附件：样本.txt", prep.Injection.Task);
        Assert.Contains("出现了反转", prep.Injection.Task);
        Assert.Contains("人物做出选择", prep.Injection.Task);
        Assert.Equal(
            fixture.Schemas.Labels.AnalysisScopeSample,
            WorkInjection.SourceScope(prep.Call.Arguments));
        Assert.Equal(string.Empty, Notice(prep.Call));
    }

    [Fact]
    public async Task UploadedAnalysisTextStaysWithinTheDomainInjectionBudget()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        GenerationAttachment attachment = new("长篇.txt", new string('文', WorkInjection.AnalysisBudget * 2));

        AgentPreparation prep = await fixture.Injection.PrepareAsync(
            Analysis,
            Call(work.Id) with { Attachments = [attachment] },
            Token);

        Assert.True(prep.Injection.Task.Length <= WorkInjection.AnalysisBudget);
        Assert.Contains("未完整纳入", prep.Injection.Task);
    }

    [Fact]
    public async Task AnalysisWithoutSourceStaysAPureDimensionPassOnceTheCallerNamesTheBookItself()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        using JsonDocument asked = JsonDocument.Parse(
            "{\"Author\":\"佛前献花\",\"Genre\":\"仙侠小说\"}");

        AgentPreparation prep = await fixture.Injection.PrepareAsync(
            Analysis,
            new AgentDomainCall(work.Id, WorkDomains.AnalysisKey)
            {
                Arguments = asked.RootElement.Clone()
            },
            Token);

        Assert.Equal(AgentInjection.None, prep.Injection);
        Assert.Equal(string.Empty, Notice(prep.Call));
        Assert.Equal(
            fixture.Schemas.Labels.AnalysisScopeNone,
            WorkInjection.SourceScope(prep.Call.Arguments));
    }

    [Fact]
    public async Task WithNoSourceAndNoAuthorOrGenreTheAnalysisAsksInsteadOfGuessing()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        AgentPreparation prep = await fixture.Injection.PrepareAsync(Analysis, Call(work.Id), Token);

        string notice = Notice(prep.Call);

        Assert.Contains(WorkAnalysisFields.AuthorField, notice, StringComparison.Ordinal);
        Assert.Contains(WorkAnalysisFields.GenreField, notice, StringComparison.Ordinal);
        Assert.Equal(AgentInjection.None, prep.Injection);
        Assert.Null(WorkInjection.SourceScope(prep.Call.Arguments));
    }

    [Fact]
    public async Task OnlyTheFieldTheSourceCouldNotFillIsAskedAbout()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.True(
            fixture.Source.TryStore(
                work.Id,
                new WorkSourceBook("神秘复苏", "季越人", string.Empty, 31887342, 3200, "Sample"),
                Chapters()));

        string notice = Notice(
            (await fixture.Injection.PrepareAsync(Analysis, Call(work.Id), Token)).Call);

        Assert.Contains(WorkAnalysisFields.GenreField, notice, StringComparison.Ordinal);
        Assert.DoesNotContain(WorkAnalysisFields.AuthorField, notice, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTwoSourceFieldsAreBackfilledSoTheModelIsNeverForcedToGuessThem()
    {
        Assert.Equal(
            [WorkAnalysisFields.AuthorField, WorkAnalysisFields.GenreField],
            WorkFields.Backfilled(WorkDomains.AnalysisKey).Select(row => row.Key));

        Assert.All(
            WorkAgentDomains.Keys.Where(key => key != WorkDomains.AnalysisKey),
            key => Assert.Empty(WorkFields.Backfilled(key)));
    }

    private static string Notice(AgentDomainCall call)
    {
        return WorkInjection.Named(call.Arguments, WorkArguments.Notice) ?? string.Empty;
    }

    [Fact]
    public async Task AnalysisTrimsTheInjectionToTheBudget()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        List<WorkSourceChapter> many = [];

        for (int index = 1; index <= 20; index++)
        {
            many.Add(new WorkSourceChapter(index, $"第{index}章", new string('文', 5000)));
        }

        Assert.True(fixture.Source.TryStore(work.Id, Book(), many));

        AgentPreparation prep = await fixture.Injection.PrepareAsync(Analysis, Call(work.Id), Token);

        Assert.True(
            prep.Injection.Task.Length
                <= WorkInjection.AnalysisBudget + WorkInjection.AnalysisPerChapter + 1000,
            $"注入 {prep.Injection.Task.Length} 字，超过预算加单章加包裹开销的上限");
        Assert.DoesNotContain("第20章", prep.Injection.Task);
        Assert.Contains("<document index=\"1\"", prep.Injection.Task);
        Assert.Contains("仅取前", prep.Injection.Task);
    }

    [Fact]
    public async Task AnalysisWrapsEachChapterAndClipsAtASentenceBoundary()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        string body = new string('文', WorkInjection.AnalysisPerChapter - 5) + "。" + new string('尾', 80);

        Assert.True(fixture.Source.TryStore(
            work.Id,
            Book(),
            [new WorkSourceChapter(1, "第一章 苏醒", body)]));

        AgentPreparation prep = await fixture.Injection.PrepareAsync(Analysis, Call(work.Id), Token);

        Assert.Contains("<document index=\"1\" title=\"第一章 苏醒\">", prep.Injection.Task, StringComparison.Ordinal);
        Assert.Contains("</document>", prep.Injection.Task, StringComparison.Ordinal);
        Assert.DoesNotContain("尾", prep.Injection.Task, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnalysisWritesTheSourceScopeField()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.True(fixture.Source.TryStore(work.Id, Book(), Chapters()));

        WorkDomainAgent domain = fixture.Domain(WorkDomains.AnalysisKey);
        AgentPreparation prep = await domain.PrepareAsync(Call(work.Id), Token);

        using JsonDocument generated = JsonDocument.Parse(
            "{\"title\":\"拆书结论\",\"WorldBuildingMethod\":\"以功法体系立世\"}");

        AgentDomainCall produced = prep.Call with { Generated = generated.RootElement.Clone() };
        AgentDomainCall written = await domain.WriteAsync(produced, Token);

        WorkIndexEntry row = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.AnalysisKey));

        IReadOnlyDictionary<string, JsonElement> fields = await fixture.Entries.ReadAsync(
            work.Id,
            WorkDomains.AnalysisKey,
            row.Id,
            Token);

        Assert.Equal(
            fixture.Schemas.Labels.AnalysisScopeSample,
            fields[WorkAnalysisFields.SourceScopeField].GetString());
    }

    [Fact]
    public async Task TheCallersOwnGenreSurvivesWhatTheCrawledPageGuessed()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.True(fixture.Source.TryStore(work.Id, Book(), Chapters()));

        using JsonDocument asked = JsonDocument.Parse(
            "{\"Author\":\"佛前献花\",\"Genre\":\"恐怖灵异\"}");

        AgentPreparation prep = await fixture.Injection.PrepareAsync(
            Analysis,
            new AgentDomainCall(work.Id, WorkDomains.AnalysisKey)
            {
                Arguments = asked.RootElement.Clone()
            },
            Token);

        Assert.Equal("恐怖灵异", prep.Call.Arguments.GetProperty("Genre").GetString());
        Assert.Equal("佛前献花", prep.Call.Arguments.GetProperty("Author").GetString());
    }

    [Fact]
    public async Task AnUnsetGenreStillFallsBackToWhatTheCrawledPageSaid()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.True(fixture.Source.TryStore(work.Id, Book(), Chapters()));

        AgentPreparation prep = await fixture.Injection.PrepareAsync(Analysis, Call(work.Id), Token);

        Assert.Equal("都市异闻", prep.Call.Arguments.GetProperty("Genre").GetString());
        Assert.Equal("季越人", prep.Call.Arguments.GetProperty("Author").GetString());
    }

    [Fact]
    public async Task OutputThatNeverParsedIsReportedAsABrokenShapeAndNotAsBlankFields()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkDomainAgent domain = fixture.Domain(WorkDomains.AnalysisKey);

        using JsonDocument generated = JsonDocument.Parse(
            "\"{\\\"title\\\":\\\"拆书结论\\\",\\\"WorldBuildingMethod\\\":\\\"写了一半就断\"");

        AgentReview review = await domain.ReviewAsync(
            Call(work.Id) with { Generated = generated.RootElement.Clone() },
            Token);

        AgentIssue issue = Assert.Single(review.Issues);

        Assert.False(review.Passed);
        Assert.Equal(WorkLedgerRules.OutputShapeBroken, issue.RuleKey);
        Assert.NotEqual(WorkLedgerRules.FieldsMissing, issue.RuleKey);
        Assert.Equal(fixture.Schemas.Rewrite.Reshape, fixture.Rewrite.Refill(review));
    }

    [Fact]
    public async Task AnAnalysisThatCameBackEmptyLeavesNoNoteBehind()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.True(fixture.Source.TryStore(work.Id, Book(), Chapters()));

        WorkDomainAgent domain = fixture.Domain(WorkDomains.AnalysisKey);
        AgentPreparation prep = await domain.PrepareAsync(Call(work.Id), Token);

        using JsonDocument generated = JsonDocument.Parse("{}");

        AgentDomainCall produced = prep.Call with { Generated = generated.RootElement.Clone() };
        AgentDomainCall written = await domain.WriteAsync(produced, Token);

        Assert.Empty(written.Entries);
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.AnalysisKey));
    }
}
