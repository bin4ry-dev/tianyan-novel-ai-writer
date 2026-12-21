using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksBriefTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheBriefReturnsOnlyTheAuthorsLinesInOrder()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        ConversationRow convo = await fixture.Sessions.CreateAsync(work.Id, "主对话", "openai", "gpt", Token);

        await SaveAsync(
            fixture,
            work.Id,
            convo.Id,
            (ConversationNoteKinds.User, "主角必须是女性"),
            (ConversationNoteKinds.Assistant, "明白"),
            (ConversationNoteKinds.User, "势力只保留三个"));

        IReadOnlyList<string> said = await new WorkBrief(fixture.Sessions).RecentAsync(work.Id, 10, Token);

        Assert.Equal(["主角必须是女性", "势力只保留三个"], said);
    }

    [Fact]
    public async Task TheBriefKeepsOnlyTheMostRecentLinesUpToTheLimit()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        ConversationRow convo = await fixture.Sessions.CreateAsync(work.Id, "主对话", "openai", "gpt", Token);

        await SaveAsync(
            fixture,
            work.Id,
            convo.Id,
            (ConversationNoteKinds.User, "第一条"),
            (ConversationNoteKinds.User, "第二条"),
            (ConversationNoteKinds.User, "第三条"));

        IReadOnlyList<string> said = await new WorkBrief(fixture.Sessions).RecentAsync(work.Id, 2, Token);

        Assert.Equal(["第二条", "第三条"], said);
    }

    [Fact]
    public async Task TheBriefReadsTheMostRecentlyActiveConversation()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        ConversationRow older = await fixture.Sessions.CreateAsync(work.Id, "旧对话", "openai", "gpt", Token);
        await SaveAsync(fixture, work.Id, older.Id, (ConversationNoteKinds.User, "旧要求"));

        fixture.Clock.Now = fixture.Clock.Now.AddMinutes(5);

        ConversationRow newer = await fixture.Sessions.CreateAsync(work.Id, "新对话", "openai", "gpt", Token);
        await SaveAsync(fixture, work.Id, newer.Id, (ConversationNoteKinds.User, "新要求"));

        IReadOnlyList<string> said = await new WorkBrief(fixture.Sessions).RecentAsync(work.Id, 10, Token);

        Assert.Equal(["新要求"], said);
    }

    [Fact]
    public async Task WithoutAnyConversationTheBriefIsEmpty()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        Assert.Empty(await new WorkBrief(fixture.Sessions).RecentAsync(work.Id, 10, Token));
    }

    private static async Task SaveAsync(
        WorksFixture fixture,
        string workId,
        string conversationId,
        params (string Kind, string Body)[] notes)
    {
        ConversationRecord record = new();

        foreach ((string kind, string body) in notes)
        {
            record.Notes.Add(new ConversationNote { Kind = kind, Body = body });
        }

        await fixture.Sessions.SaveTranscriptAsync(workId, conversationId, record, null, Token);
    }
}
