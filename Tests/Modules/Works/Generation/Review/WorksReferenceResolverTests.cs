using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksReferenceResolverTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly HashSet<string> Nothing = [];

    [Fact]
    public async Task AWholeIdAndAWholeUniqueNameResolveAndOnlyTheNameIsRewritable()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry zhao = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭")!;

        WorkReferenceResolver resolver = new(fixture.Storage);

        WorkReferenceVerdict byId = resolver.Resolve(work.Id, WorkDomains.CharacterKey, zhao.Id, false, Nothing);

        Assert.Equal(WorkReferenceKind.Identifier, byId.Kind);
        Assert.True(byId.Resolved);
        Assert.False(byId.Rewritable);

        WorkReferenceVerdict byName = resolver.Resolve(work.Id, WorkDomains.CharacterKey, "林昭", false, Nothing);

        Assert.Equal(WorkReferenceKind.Named, byName.Kind);
        Assert.Equal(zhao.Id, byName.Id);
        Assert.True(byName.Rewritable);
    }

    [Fact]
    public async Task ANameCarryingABracketedNoteResolvesByStrippingTheBracket()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry guild = fixture.Structure.Declare(work.Id, WorkDomains.FactionKey, "拾遗会")!;

        WorkReferenceResolver resolver = new(fixture.Storage);

        WorkReferenceVerdict verdict = resolver.Resolve(
            work.Id,
            WorkDomains.FactionKey,
            "拾遗会（报童）",
            true,
            Nothing);

        Assert.Equal(WorkReferenceKind.Bracketed, verdict.Kind);
        Assert.Equal(guild.Id, verdict.Id);
        Assert.True(verdict.Rewritable);
    }

    [Fact]
    public async Task AnIdBuriedInProseIsRecognisedButNeverRewritable()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry guild = fixture.Structure.Declare(work.Id, WorkDomains.FactionKey, "拾遗会")!;

        WorkReferenceResolver resolver = new(fixture.Storage);

        string prose = "拾遗会(" + guild.Id + ")经营并派掌柜守夜;一处是全场唯一的出价方,定价权就是治权。";

        WorkReferenceVerdict verdict = resolver.Resolve(work.Id, WorkDomains.FactionKey, prose, false, Nothing);

        Assert.Equal(WorkReferenceKind.Contained, verdict.Kind);
        Assert.Equal(guild.Id, verdict.Id);
        Assert.False(verdict.Rewritable);
        Assert.False(verdict.Resolved);

        Assert.Null(resolver.Canonical(work.Id, WorkDomains.FactionKey, prose));
    }

    [Fact]
    public async Task ATitleBuriedInProseIsReportedWithTheTitleItMatched()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Structure.Declare(work.Id, WorkDomains.PlotKey, "「两短一长」在楼下响起");

        WorkReferenceResolver resolver = new(fixture.Storage);

        WorkReferenceVerdict verdict = resolver.Resolve(
            work.Id,
            WorkDomains.PlotKey,
            "开场事件「两短一长」在楼下响起(沈砚已收下赊来的通行页)",
            true,
            Nothing);

        Assert.Equal(WorkReferenceKind.Contained, verdict.Kind);
        Assert.Equal("「两短一长」在楼下响起", verdict.Detail);
    }

    [Fact]
    public async Task AShortTitleInsideALongSentenceIsNotTreatedAsAReference()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Structure.Declare(work.Id, WorkDomains.PlaceKey, "老楼");

        WorkReferenceResolver resolver = new(fixture.Storage);

        WorkReferenceVerdict verdict = resolver.Resolve(
            work.Id,
            WorkDomains.PlaceKey,
            "他沿着那条终年积水的斜坡一路往下走，最后在老楼的楼道口停住，听见头顶有人翻动纸页。",
            false,
            Nothing);

        Assert.Equal(WorkReferenceKind.Prose, verdict.Kind);
    }

    [Fact]
    public async Task AnIdFromAnotherDomainIsReportedAsAMismatchWithThatDomainName()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry rules = fixture.Structure.Declare(work.Id, WorkDomains.WorldKey, "页与残页")!;

        WorkReferenceResolver resolver = new(fixture.Storage);

        WorkReferenceVerdict verdict = resolver.Resolve(
            work.Id,
            WorkDomains.PlotKey,
            rules.Id + "(命名定型与抵押守恒)",
            true,
            Nothing);

        Assert.Equal(WorkReferenceKind.DomainMismatch, verdict.Kind);
        Assert.Equal(rules.Id, verdict.Id);
        Assert.Equal(WorkDomains.Find(WorkDomains.WorldKey)!.Name, verdict.Detail);
    }

    [Fact]
    public async Task SeveralResolvableReferencesInOneCellAreReportedAsPacked()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Structure.Declare(work.Id, WorkDomains.PlaceKey, "菜市场后巷登记处");
        fixture.Structure.Declare(work.Id, WorkDomains.PlaceKey, "三合里的老楼");

        WorkReferenceResolver resolver = new(fixture.Storage);

        WorkReferenceVerdict verdict = resolver.Resolve(
            work.Id,
            WorkDomains.PlaceKey,
            "菜市场后巷登记处、三合里的老楼",
            false,
            Nothing);

        Assert.Equal(WorkReferenceKind.Packed, verdict.Kind);
        Assert.Equal(WorkAllocation.Count(2), verdict.Detail);
    }

    [Fact]
    public async Task ADuplicatedNameIsReportedAsAmbiguousRatherThanPickingOne()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭");
        fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭");

        WorkReferenceResolver resolver = new(fixture.Storage);

        WorkReferenceVerdict verdict = resolver.Resolve(
            work.Id,
            WorkDomains.CharacterKey,
            "林昭",
            false,
            Nothing);

        Assert.Equal(WorkReferenceKind.Ambiguous, verdict.Kind);
        Assert.False(verdict.Resolved);
        Assert.Null(resolver.Canonical(work.Id, WorkDomains.CharacterKey, "林昭"));
    }

    [Fact]
    public async Task ABatchPlaceholderAndABatchTitleOnlyCountForTheSameDomain()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkReferenceResolver resolver = new(fixture.Storage);
        HashSet<string> batch = ["甲"];

        Assert.Equal(
            WorkReferenceKind.Placeholder,
            resolver.Resolve(work.Id, WorkDomains.CharacterKey, "#1", true, batch).Kind);

        Assert.Equal(
            WorkReferenceKind.Batch,
            resolver.Resolve(work.Id, WorkDomains.CharacterKey, "甲", true, batch).Kind);

        Assert.Equal(
            WorkReferenceKind.Prose,
            resolver.Resolve(work.Id, WorkDomains.CharacterKey, "#1", false, batch).Kind);

        Assert.Equal(
            WorkReferenceKind.Prose,
            resolver.Resolve(work.Id, WorkDomains.CharacterKey, "甲", false, batch).Kind);
    }

    [Fact]
    public async Task AnExactTitleWinsOverStrippingBracketsOffADifferentEntry()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkIndexEntry bare = fixture.Structure.Declare(work.Id, WorkDomains.FactionKey, "拾遗会")!;
        WorkIndexEntry noted = fixture.Structure.Declare(work.Id, WorkDomains.FactionKey, "拾遗会(报童)")!;

        WorkReferenceResolver resolver = new(fixture.Storage);

        Assert.Equal(noted.Id, resolver.Canonical(work.Id, WorkDomains.FactionKey, "拾遗会(报童)"));
        Assert.Equal(bare.Id, resolver.Canonical(work.Id, WorkDomains.FactionKey, "拾遗会"));
    }

    [Fact]
    public async Task StrippingBracketsStopsAtAnAmbiguousNameInsteadOfPickingOne()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Structure.Declare(work.Id, WorkDomains.FactionKey, "拾遗会");
        fixture.Structure.Declare(work.Id, WorkDomains.FactionKey, "拾遗会");

        WorkReferenceResolver resolver = new(fixture.Storage);

        Assert.Null(resolver.Canonical(work.Id, WorkDomains.FactionKey, "拾遗会(报童)"));

        Assert.Equal(
            WorkReferenceKind.Ambiguous,
            resolver.Resolve(work.Id, WorkDomains.FactionKey, "拾遗会(报童)", true, Nothing).Kind);
    }

    [Fact]
    public async Task SurroundingWhitespaceResolvesWhereItUsedToFall()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry zhao = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭")!;

        WorkReferenceResolver resolver = new(fixture.Storage);

        Assert.Equal(zhao.Id, resolver.Canonical(work.Id, WorkDomains.CharacterKey, " 林昭 "));
        Assert.Equal(zhao.Id, resolver.Canonical(work.Id, WorkDomains.CharacterKey, " " + zhao.Id));
    }

    [Fact]
    public async Task CanonicalOnlyEverReturnsAWholeStringMatchSoProseIsNeverOverwritten()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry guild = fixture.Structure.Declare(work.Id, WorkDomains.FactionKey, "拾遗会")!;

        WorkReferenceResolver resolver = new(fixture.Storage);

        Assert.Equal(guild.Id, resolver.Canonical(work.Id, WorkDomains.FactionKey, "拾遗会"));
        Assert.Equal(guild.Id, resolver.Canonical(work.Id, WorkDomains.FactionKey, "拾遗会（报童）"));
        Assert.Equal(guild.Id, resolver.Canonical(work.Id, WorkDomains.FactionKey, guild.Id));

        Assert.Null(resolver.Canonical(
            work.Id,
            WorkDomains.FactionKey,
            "拾遗会经营并派掌柜守夜，一处是全场唯一的出价方。"));
    }
}
