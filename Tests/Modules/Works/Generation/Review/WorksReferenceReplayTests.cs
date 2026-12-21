using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksReferenceReplayTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly HashSet<string> Nothing = [];

    [Fact]
    public async Task TheFactionCellThatCarriedAnIdInsideProseIsRecognisedInsteadOfCalledMissing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry guild = fixture.Structure.Declare(work.Id, WorkDomains.FactionKey, "拾遗会(报童)")!;

        WorkReferenceResolver resolver = new(fixture.Storage);

        string stored = "拾遗会(" + guild.Id + ")经营并派掌柜守夜;一处是全场唯一的出价方,定价权就是治权。"
            + "菜市场后巷的登记处向它供件,散在便利店与夜班车沿线的报童向它供情报,而票子总是从它手里发出去。";

        WorkReferenceVerdict verdict = resolver.Resolve(work.Id, WorkDomains.FactionKey, stored, false, Nothing);

        Assert.Equal(WorkReferenceKind.Contained, verdict.Kind);
        Assert.Equal(guild.Id, verdict.Id);
        Assert.Null(resolver.Canonical(work.Id, WorkDomains.FactionKey, stored));
    }

    [Fact]
    public async Task ThePrerequisiteThatCarriedATitlePlusAnAnnotationIsRecognised()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Structure.Declare(work.Id, WorkDomains.PlotKey, "「两短一长」在楼下响起");

        WorkReferenceResolver resolver = new(fixture.Storage);

        WorkReferenceVerdict verdict = resolver.Resolve(
            work.Id,
            WorkDomains.PlotKey,
            "开场事件「两短一长」在楼下响起(沈砚已收下赊来的通行页与第一笔名字账)",
            true,
            Nothing);

        Assert.Equal(WorkReferenceKind.Contained, verdict.Kind);
        Assert.Equal("「两短一长」在楼下响起", verdict.Detail);
    }

    [Fact]
    public async Task ThePrerequisiteThatPointedAtAWorldEntryIsCalledADomainMismatch()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry rules = fixture.Structure.Declare(work.Id, WorkDomains.WorldKey, "页与残页")!;

        WorkReferenceResolver resolver = new(fixture.Storage);

        WorkReferenceVerdict verdict = resolver.Resolve(
            work.Id,
            WorkDomains.PlotKey,
            rules.Id + "(命名定型与抵押守恒:写进簿子即被锁定,真实姓名可当通货结算)",
            true,
            Nothing);

        Assert.Equal(WorkReferenceKind.DomainMismatch, verdict.Kind);
        Assert.Equal(rules.Id, verdict.Id);
        Assert.Equal(WorkDomains.Find(WorkDomains.WorldKey)!.Name, verdict.Detail);
    }

    [Fact]
    public async Task ACellListingSeveralPlacesIsCalledPackedWhenEveryPieceResolves()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Structure.Declare(work.Id, WorkDomains.PlaceKey, "菜市场后巷登记处");
        fixture.Structure.Declare(work.Id, WorkDomains.PlaceKey, "三合里那栋七户办丧的老楼");
        fixture.Structure.Declare(work.Id, WorkDomains.PlaceKey, "沈砚家楼道");

        WorkReferenceResolver resolver = new(fixture.Storage);

        Assert.Equal(
            WorkReferenceKind.Packed,
            resolver.Resolve(
                work.Id,
                WorkDomains.PlaceKey,
                "菜市场后巷登记处、三合里那栋七户办丧的老楼、沈砚家楼道",
                false,
                Nothing).Kind);

        WorkReferenceVerdict joined = resolver.Resolve(
            work.Id,
            WorkDomains.PlaceKey,
            "菜市场后巷登记处、三合里那栋七户办丧的老楼与沈砚家楼道",
            false,
            Nothing);

        Assert.Equal(WorkReferenceKind.Contained, joined.Kind);
        Assert.Equal("三合里那栋七户办丧的老楼", joined.Detail);
    }

    [Fact]
    public async Task AnInventedPersonStillCountsAsProseBecauseNoEntryExists()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "沈砚");

        WorkReferenceResolver resolver = new(fixture.Storage);

        string stored = "「发行」甘望——拾遗会实际掌权者,独掌信纸目录与通行页的发行权。"
            + "她自己是早年死过一次的残页人,截下的半句只够「替一次」。";

        WorkReferenceVerdict verdict = resolver.Resolve(
            work.Id,
            WorkDomains.CharacterKey,
            stored,
            false,
            Nothing);

        Assert.Equal(WorkReferenceKind.Prose, verdict.Kind);
        Assert.False(verdict.Resolved);
        Assert.Null(resolver.Canonical(work.Id, WorkDomains.CharacterKey, stored));
    }

    [Fact]
    public async Task TheFactionEntryTheModelShouldWriteNowPassesWithNoIssueAtAll()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkIndexEntry shen = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "沈砚")!;
        WorkIndexEntry strays = fixture.Structure.Declare(work.Id, WorkDomains.FactionKey, "散页客一脉")!;

        WorkReferenceResolver resolver = new(fixture.Storage);
        WorkReferenceReview review = new(WorkDomains.Find(WorkDomains.FactionKey)!, resolver);

        string json = "{"
            + "\"title\":\"拾遗会(报童)\","
            + "\"Leader\":\"\","
            + "\"CoreMembers\":[\"" + shen.Id + "\"],"
            + "\"MemberTraits\":\"成员几乎全是死过一次、只截下零星半句的残页人；「发行」甘望独掌发行权，"
            + "「验纸」裴守拙死守没定型的东西不进目录，两人当面顶撞。\","
            + "\"Allies\":[],"
            + "\"Enemies\":[\"" + strays.Id + "\"],"
            + "\"Competitors\":[],"
            + "\"RelationNotes\":\"墟政办治权上互不承认，却在同一批落页规律上互相偷看；"
            + "报头一脉不认价目表，手里攥着它出价也买不到的内线情报。两家都还没有条目。\""
            + "}";

        Assert.Empty(review.Run(new AgentDomainCall(work.Id, WorkDomains.FactionKey)
        {
            Generated = Element(json)
        }));
    }

    private static System.Text.Json.JsonElement Element(string json)
    {
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(json);

        return document.RootElement.Clone();
    }
}
