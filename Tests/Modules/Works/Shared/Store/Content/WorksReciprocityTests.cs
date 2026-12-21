using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Json;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksReciprocityTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReusingUnchangedRelationReadsDoesNotSkipExternalNameClaimsOrFailedWrites()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        string left = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string right = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");
        await Relate(fixture, work.Id, left, (right, "师徒", "旧内容"));
        fixture.Store.Reads.Clear();
        Assert.True(fixture.Reciprocity.Close(work.Id, WorkDomains.CharacterKey, left).IsEmpty);
        Assert.Equal(2, fixture.Store.Reads.Count);

        Raw(fixture, work.Id, WorkDomains.CharacterKey, right, "Relations", Rows(("", "师徒", "杨间的引路人")));
        fixture.Store.FailWrites = true;
        fixture.Reciprocity.Close(work.Id, WorkDomains.CharacterKey, left);
        fixture.Store.FailWrites = false;
        fixture.Reciprocity.Close(work.Id, WorkDomains.CharacterKey, left);
        Assert.Equal([left], Targets(fixture, work.Id, right));
    }

    [Fact(Explicit = true)]
    public async Task ReportRelationClosureReadReuse()
    {
        global::TY.Tests.Framework.Common.ProbeReport report = new("关系闭合读取");
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        List<string> ids = [];

        for (int index = 0; index < 80; index++)
        {
            ids.Add(await Entry(fixture, work.Id, WorkDomains.CharacterKey, $"人物{index:D2}"));
        }

        for (int index = 1; index < ids.Count; index++)
        {
            Raw(fixture, work.Id, WorkDomains.CharacterKey, ids[index], "Relations", Rows((ids[0], "关系", "原文")));
        }

        Raw(fixture, work.Id, WorkDomains.CharacterKey, ids[0], "Relations",
            Rows([.. ids.Skip(1).Select(id => (id, "关系", "原文"))]));

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;
            fixture.Store.Reads.Clear();
            fixture.Store.Writes.Clear();
            WorkReciprocityResult result = report.Measure("C15 80人物闭合", () => fixture.Reciprocity.Close(work.Id, WorkDomains.CharacterKey, ids[0]));
            Assert.True(result.IsEmpty);
            report.Count("读取", fixture.Store.Reads.Count);
            report.Count("写入", fixture.Store.Writes.Count);
            report.Output("完整关系", string.Join("|", ids.Select(id => Field(fixture, work.Id, WorkDomains.CharacterKey, id, "Relations").GetRawText())));
        }

        report.Write(TestContext.Current.TestOutputHelper!);
    }

    [Fact]
    public void OnlySelfPointingFieldsAreDeclaredReciprocal()
    {
        Assert.True(WorkFields.Pairs(WorkDomains.CharacterKey));
        Assert.True(WorkFields.Pairs(WorkDomains.FactionKey));

        Assert.False(WorkFields.Pairs(WorkDomains.PlaceKey));
        Assert.False(WorkFields.Pairs(WorkDomains.WorldKey));
        Assert.False(WorkFields.Pairs(WorkDomains.PlotKey));

        Assert.All(
            WorkDomains.Indexed,
            domain => Assert.All(
                WorkFields.Reciprocals(domain.Key),
                field => Assert.Equal(domain.Key, field.Row.ReferenceDomainKey)));

        Assert.Equal(
            ["Allies", "Enemies", "Competitors"],
            WorkFields.Reciprocals(WorkDomains.FactionKey).Select(field => field.Key));

        WorkReciprocalField relations = Assert.Single(WorkFields.Reciprocals(WorkDomains.CharacterKey));

        Assert.Equal("Relations", relations.Key);
        Assert.Equal("Target", relations.Row.Key);
        Assert.True(relations.IsTabled);
    }

    [Fact]
    public async Task AFlatReferenceGetsItsCounterpartWrittenBack()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string left = await Entry(fixture, work.Id, WorkDomains.FactionKey, "静默处");
        string right = await Entry(fixture, work.Id, WorkDomains.FactionKey, "七层楼");

        await Point(fixture, work.Id, left, "Competitors", right);

        Assert.Equal([left], Words(fixture, work.Id, WorkDomains.FactionKey, right, "Competitors"));
    }

    [Fact]
    public async Task ATabledReferenceGetsARowWithOnlyTheTargetFilled()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");

        await Relate(fixture, work.Id, yang, (zhou, "师徒／引路人", "依赖、愧疚"));

        JsonElement row = Assert.Single(
            Field(fixture, work.Id, WorkDomains.CharacterKey, zhou, "Relations").EnumerateArray());

        Assert.Equal(yang, row.GetProperty("Target").GetString());
        Assert.Equal(string.Empty, row.GetProperty("Type").GetString());
        Assert.Equal(string.Empty, row.GetProperty("Emotion").GetString());
        Assert.Equal(string.Empty, row.GetProperty("Note").GetString());
    }

    [Fact]
    public async Task AnExistingCounterpartIsLeftExactlyAsTheAuthorWroteIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");

        await Relate(fixture, work.Id, zhou, (yang, "师徒", "他把杨间当最后一个能带出去的人"));
        await Relate(fixture, work.Id, yang, (zhou, "师徒／引路人", "周正是第一个不把他当小孩的人"));

        JsonElement row = Assert.Single(
            Field(fixture, work.Id, WorkDomains.CharacterKey, zhou, "Relations").EnumerateArray());

        Assert.Equal("师徒", row.GetProperty("Type").GetString());
        Assert.Equal("他把杨间当最后一个能带出去的人", row.GetProperty("Note").GetString());
    }

    [Fact]
    public async Task ClosingTwiceWritesNothingTheSecondTime()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string left = await Entry(fixture, work.Id, WorkDomains.FactionKey, "静默处");
        string right = await Entry(fixture, work.Id, WorkDomains.FactionKey, "七层楼");

        await Point(fixture, work.Id, left, "Enemies", right);

        WorkReciprocityResult again = fixture.Reciprocity.Close(
            work.Id,
            WorkDomains.FactionKey,
            [new WorkReciprocalChange(left), new WorkReciprocalChange(right)]);

        Assert.True(again.IsEmpty);
        Assert.Equal([left], Words(fixture, work.Id, WorkDomains.FactionKey, right, "Enemies"));
        Assert.Equal([right], Words(fixture, work.Id, WorkDomains.FactionKey, left, "Enemies"));
    }

    [Fact]
    public async Task AReferenceToAnEntryThatIsGoneIsNotWrittenAnywhere()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string left = await Entry(fixture, work.Id, WorkDomains.FactionKey, "静默处");

        await Point(fixture, work.Id, left, "Allies", "Faction-0404");

        Assert.Equal(["Faction-0404"], Words(fixture, work.Id, WorkDomains.FactionKey, left, "Allies"));
        Assert.True(fixture.Reciprocity.Close(work.Id, WorkDomains.FactionKey, left).IsEmpty);
    }

    [Fact]
    public async Task ASelfReferenceNeverProducesASecondRow()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string only = await Entry(fixture, work.Id, WorkDomains.FactionKey, "静默处");

        await Point(fixture, work.Id, only, "Allies", only);

        Assert.Equal([only], Words(fixture, work.Id, WorkDomains.FactionKey, only, "Allies"));
    }

    [Fact]
    public async Task TheLaterEntryPullsEveryEarlierOneIntoAgreement()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");
        string fang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "方镜");
        string zhang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "张伟");

        await Relate(
            fixture,
            work.Id,
            zhang,
            (yang, "同桌／搭档", "他是杨间唯一的信息来源"),
            (zhou, "被管教的晚辈", "周正没收过他三次手机"),
            (fang, "救命恩人", "方镜把他从循环里拽出来过一次"));

        foreach (string earlier in new[] { yang, zhou, fang })
        {
            Assert.Contains(zhang, Targets(fixture, work.Id, earlier));
        }
    }

    [Fact]
    public async Task CreatingTheEntryAnEarlierRowOnlyNamedInProseLinksBothSidesAtOnce()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");

        await Relate(
            fixture,
            work.Id,
            yang,
            (string.Empty, "同学／搭档", "张伟，同班同学，绰号「张半仙」"),
            (string.Empty, "母子", "母亲杨秀云三年前抵押原声"));

        Assert.Equal([string.Empty, string.Empty], Targets(fixture, work.Id, yang));

        string zhang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "张伟");

        List<JsonElement> rows =
        [
            .. Field(fixture, work.Id, WorkDomains.CharacterKey, yang, "Relations").EnumerateArray()
        ];

        Assert.Equal(zhang, rows[0].GetProperty("Target").GetString());
        Assert.Equal("同学／搭档", rows[0].GetProperty("Type").GetString());
        Assert.Equal("张伟，同班同学，绰号「张半仙」", rows[0].GetProperty("Note").GetString());
        Assert.Equal(string.Empty, rows[1].GetProperty("Target").GetString());
        Assert.Equal([yang], Targets(fixture, work.Id, zhang));
    }

    [Fact]
    public async Task ARowWrittenAfterTheSiblingExistsIsLinkedWithoutWaiting()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string zhang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "张伟");
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");

        await Relate(fixture, work.Id, yang, (string.Empty, "同学／搭档", "张伟，同班同学"));

        Assert.Equal([zhang], Targets(fixture, work.Id, yang));
        Assert.Equal([yang], Targets(fixture, work.Id, zhang));
    }

    [Fact]
    public async Task ARowThatNamesNobodyWithAnEntryIsLeftAlone()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");

        await Relate(fixture, work.Id, yang, (string.Empty, "母子", "母亲杨秀云三年前抵押原声"));

        Assert.Equal([string.Empty], Targets(fixture, work.Id, yang));
    }

    [Fact]
    public async Task ARowNamingAnAlreadyLinkedSiblingIsNotDuplicated()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");

        await Relate(
            fixture,
            work.Id,
            yang,
            (zhou, "师徒", "周正教他规矩"),
            (string.Empty, "旁人眼里", "周正那件事之后他再没自夸过"));

        Assert.Equal([zhou, string.Empty], Targets(fixture, work.Id, yang));
    }

    [Fact]
    public async Task ARowNamingTwoSiblingsEquallyIsLeftForTheModelToDecide()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");

        await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");
        await Entry(fixture, work.Id, WorkDomains.CharacterKey, "方镜");

        await Relate(fixture, work.Id, yang, (string.Empty, "三个人", "周正和方镜当年都在场"));

        Assert.Equal([string.Empty], Targets(fixture, work.Id, yang));
    }

    [Fact]
    public async Task ANameMentionedOnlyAfterTheLeadClauseIsNeverClaimed()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");

        await Relate(fixture, work.Id, yang, (string.Empty, "母子", "母亲杨秀云，三年前周正也在场"));

        Assert.Equal([string.Empty], Targets(fixture, work.Id, yang));
        Assert.Empty(Targets(fixture, work.Id, zhou));
    }

    [Fact]
    public async Task TheHoldersOwnNameInItsRowDoesNotMakeItAmbiguous()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string zhang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "张伟");
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");

        await Relate(fixture, work.Id, yang, (string.Empty, "同学", "张伟是杨间的同桌"));

        Assert.Equal([zhang], Targets(fixture, work.Id, yang));
    }

    [Fact]
    public async Task RemovingARelationFromOneSideRemovesItFromTheOther()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");

        await Relate(fixture, work.Id, yang, (zhou, "师徒", "周正教他规矩"));

        Assert.Equal([yang], Targets(fixture, work.Id, zhou));

        await Rewrite(fixture, work.Id, WorkDomains.CharacterKey, yang, "Relations", Rows());

        Assert.Empty(Targets(fixture, work.Id, yang));
        Assert.Empty(Targets(fixture, work.Id, zhou));
    }

    [Fact]
    public async Task RemovingAFlatReferenceFromOneSideRemovesItFromTheOther()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string left = await Entry(fixture, work.Id, WorkDomains.FactionKey, "静默处");
        string right = await Entry(fixture, work.Id, WorkDomains.FactionKey, "七层楼");

        await Point(fixture, work.Id, left, "Enemies", right);
        await Rewrite(fixture, work.Id, WorkDomains.FactionKey, left, "Enemies", JsonValues.Of(Array.Empty<string>()));

        Assert.Empty(Words(fixture, work.Id, WorkDomains.FactionKey, left, "Enemies"));
        Assert.Empty(Words(fixture, work.Id, WorkDomains.FactionKey, right, "Enemies"));
    }

    [Fact]
    public async Task AStaleBaselineNeverErasesARowAddedAfterItWasTaken()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");
        string zhang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "张伟");

        await Relate(fixture, work.Id, zhou, (yang, "师徒", "他把杨间当最后一个能带出去的人"));

        IReadOnlyDictionary<string, JsonElement> stale = fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, zhou);

        await Relate(
            fixture,
            work.Id,
            zhou,
            (yang, "师徒", "他把杨间当最后一个能带出去的人"),
            (zhang, "管教", "没收过他三次手机"));

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            new WorkEntryDraft(zhou, stale) { Baseline = stale },
            Token);

        Assert.Equal([yang, zhang], Targets(fixture, work.Id, zhou));
        Assert.Equal(
            "没收过他三次手机",
            Field(fixture, work.Id, WorkDomains.CharacterKey, zhou, "Relations")[1].GetProperty("Note").GetString());
        Assert.Equal([zhou], Targets(fixture, work.Id, zhang));
    }

    [Fact]
    public async Task AStaleBaselineKeepsAFieldTheWriterNeverTouched()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");

        await Text(fixture, work.Id, yang, ("Appearance", "旧外貌"), ("Personality", "旧性格"));

        IReadOnlyDictionary<string, JsonElement> stale = fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, yang);

        await Text(fixture, work.Id, yang, ("Appearance", "别处改过的外貌"));

        Dictionary<string, JsonElement> mine = new(stale, StringComparer.Ordinal)
        {
            ["Personality"] = JsonValues.Of("这一页改的性格")
        };

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            new WorkEntryDraft(yang, mine) { Baseline = stale },
            Token);

        IReadOnlyDictionary<string, JsonElement> fields = fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, yang);

        Assert.Equal("别处改过的外貌", fields["Appearance"].GetString());
        Assert.Equal("这一页改的性格", fields["Personality"].GetString());
    }

    [Fact]
    public async Task WithoutABaselineAMissingRowIsRestoredRatherThanSpreadingTheDeletion()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");

        await Relate(fixture, work.Id, zhou, (yang, "师徒", "他把杨间当最后一个能带出去的人"));
        await Relate(fixture, work.Id, yang);

        Assert.Equal([zhou], Targets(fixture, work.Id, yang));

        JsonElement kept = Assert.Single(
            Field(fixture, work.Id, WorkDomains.CharacterKey, zhou, "Relations").EnumerateArray());

        Assert.Equal("他把杨间当最后一个能带出去的人", kept.GetProperty("Note").GetString());
    }

    [Fact]
    public async Task WritingBothSidesTogetherKeepsTheRelationWhenEitherSideStillWantsIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");

        await Relate(fixture, work.Id, yang, (zhou, "师徒", "周正教他规矩"));

        IReadOnlyDictionary<string, JsonElement> yangSeen = fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, yang);
        IReadOnlyDictionary<string, JsonElement> zhouSeen = fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, zhou);

        await fixture.Entries.WriteManyAsync(
            work.Id,
            WorkDomains.CharacterKey,
            [
                new WorkEntryDraft(yang, Only("Relations", Rows())) { Baseline = yangSeen },
                new WorkEntryDraft(zhou, Only("Relations", Rows((yang, "师徒", "他把杨间当最后一个能带出去的人"))))
                {
                    Baseline = zhouSeen
                }
            ],
            Token);

        Assert.Equal([zhou], Targets(fixture, work.Id, yang));
        Assert.Equal([yang], Targets(fixture, work.Id, zhou));
    }

    [Fact]
    public async Task RenamingAnEntryToTheNameAnEarlierRowUsedLinksThatRow()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");

        await Relate(fixture, work.Id, yang, (string.Empty, "同学／搭档", "张伟，同班同学"));

        string unnamed = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "无名");

        Assert.Equal([string.Empty], Targets(fixture, work.Id, yang));

        Assert.True(await fixture.Structure.RenameAsync(work.Id, WorkDomains.CharacterKey, unnamed, "张伟", Token));

        Assert.Equal([unnamed], Targets(fixture, work.Id, yang));
        Assert.Equal([yang], Targets(fixture, work.Id, unnamed));
    }

    [Fact]
    public async Task DeclaringAnEntryFromTheLedgerLinksTheRowThatNamedIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");

        await Relate(fixture, work.Id, yang, (string.Empty, "同学／搭档", "张伟，同班同学"));

        WorkIndexEntry declared = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "张伟")!;

        Assert.Equal([declared.Id], Targets(fixture, work.Id, yang));
        Assert.Equal([yang], Targets(fixture, work.Id, declared.Id));
    }

    [Fact]
    public async Task ConcurrentWritesToOneCounterpartLoseNoBackReference()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string hub = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        List<string> spokes = [];

        for (int index = 0; index < 8; index++)
        {
            spokes.Add(await Entry(fixture, work.Id, WorkDomains.CharacterKey, $"同学{index}"));
        }

        await Task.WhenAll(spokes.Select(spoke => Task.Run(
            () => Relate(fixture, work.Id, spoke, (hub, "同学", "一个班的")),
            Token)));

        Assert.Equal(
            spokes.Order(StringComparer.Ordinal),
            Targets(fixture, work.Id, hub).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AnAsymmetryLeftByAWriteThatBypassedTheFunnelHealsOnTheNextWriteToTheTarget()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");

        Raw(fixture, work.Id, WorkDomains.CharacterKey, yang, "Relations", Rows((zhou, "师徒", "周正教他规矩")));

        Assert.Empty(Targets(fixture, work.Id, zhou));

        await Text(fixture, work.Id, zhou, ("Age", "41"));

        Assert.Equal([yang], Targets(fixture, work.Id, zhou));
    }

    [Fact]
    public async Task AnAsymmetryLeftByAWriteThatBypassedTheFunnelHealsOnTheNextWriteToTheHolder()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");

        Raw(fixture, work.Id, WorkDomains.CharacterKey, yang, "Relations", Rows((zhou, "师徒", "周正教他规矩")));

        await Text(fixture, work.Id, yang, ("Age", "17"));

        Assert.Equal([yang], Targets(fixture, work.Id, zhou));
    }

    [Fact]
    public async Task AWriteCancelledBeforeItStartsLeavesNothingBehind()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");

        using CancellationTokenSource cancelled = new();

        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            yang,
            Only("Relations", Rows((zhou, "师徒", "周正教他规矩"))),
            token: cancelled.Token));

        Assert.Empty(Targets(fixture, work.Id, yang));
        Assert.Empty(Targets(fixture, work.Id, zhou));
    }

    [Fact]
    public async Task EveryReciprocalDomainAgreesWithItselfAfterABatchOfCrossReferences()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        List<string> factions = [];

        for (int index = 0; index < 4; index++)
        {
            factions.Add(await Entry(fixture, work.Id, WorkDomains.FactionKey, $"势力{index}"));
        }

        await Point(fixture, work.Id, factions[0], "Allies", factions[1]);
        await Point(fixture, work.Id, factions[1], "Enemies", factions[2]);
        await Point(fixture, work.Id, factions[2], "Competitors", factions[3]);
        await Point(fixture, work.Id, factions[3], "Allies", factions[0]);

        foreach (string fieldKey in new[] { "Allies", "Enemies", "Competitors" })
        {
            foreach (string holder in factions)
            {
                foreach (string target in Words(fixture, work.Id, WorkDomains.FactionKey, holder, fieldKey))
                {
                    Assert.Contains(holder, Words(fixture, work.Id, WorkDomains.FactionKey, target, fieldKey));
                }
            }
        }
    }

    [Fact]
    public async Task EveryRelationRowPointsAtSomebodyWhoPointsBack()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");
        string fang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "方镜");

        await Relate(
            fixture,
            work.Id,
            yang,
            (zhou, "师徒／引路人", "周正教他规矩"),
            (fang, "宿敌／信息差", "方镜说出他十九岁那年会变成什么"));

        await Relate(fixture, work.Id, fang, (zhou, "旧案幸存者", "周正把他从门后拖出来"));

        string zhang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "张伟");

        await Relate(fixture, work.Id, zhang, (yang, "同桌", "他是杨间唯一的信息来源"));

        foreach (string holder in new[] { yang, zhou, fang, zhang })
        {
            foreach (string target in Targets(fixture, work.Id, holder).Where(id => id.Length > 0))
            {
                Assert.Contains(holder, Targets(fixture, work.Id, target));
            }
        }
    }

    private static async Task<string> Entry(WorksFixture fixture, string workId, string domainKey, string title)
    {
        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(workId, domainKey, null, null, Token))!;

        await fixture.Entries.WriteAsync(
            workId,
            domainKey,
            entry.Id,
            new Dictionary<string, JsonElement>(),
            title,
            token: Token);

        return entry.Id;
    }

    private static async Task Point(
        WorksFixture fixture,
        string workId,
        string holderId,
        string fieldKey,
        string targetId)
    {
        await fixture.Entries.WriteAsync(
            workId,
            WorkDomains.FactionKey,
            holderId,
            Only(fieldKey, JsonValues.Of([targetId])),
            token: Token);
    }

    private static async Task Relate(
        WorksFixture fixture,
        string workId,
        string holderId,
        params (string Target, string Type, string Note)[] rows)
    {
        await fixture.Entries.WriteAsync(
            workId,
            WorkDomains.CharacterKey,
            holderId,
            Only("Relations", Rows(rows)),
            token: Token);
    }

    private static async Task Text(
        WorksFixture fixture,
        string workId,
        string entryId,
        params (string Key, string Value)[] values)
    {
        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);

        foreach ((string key, string value) in values)
        {
            fields[key] = JsonValues.Of(value);
        }

        await fixture.Entries.WriteAsync(workId, WorkDomains.CharacterKey, entryId, fields, token: Token);
    }

    private static async Task Rewrite(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string entryId,
        string fieldKey,
        JsonElement value)
    {
        IReadOnlyDictionary<string, JsonElement> seen = fixture.Entries.Read(workId, domainKey, entryId);

        await fixture.Entries.WriteAsync(
            workId,
            domainKey,
            new WorkEntryDraft(entryId, Only(fieldKey, value)) { Baseline = seen },
            Token);
    }

    private static Dictionary<string, JsonElement> Only(string fieldKey, JsonElement value)
    {
        return new Dictionary<string, JsonElement>(StringComparer.Ordinal) { [fieldKey] = value };
    }

    private static JsonElement Rows(params (string Target, string Type, string Note)[] rows)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach ((string target, string type, string note) in rows)
            {
                writer.WriteStartObject();
                writer.WriteString("Target", target);
                writer.WriteString("Type", type);
                writer.WriteString("Emotion", string.Empty);
                writer.WriteString("Note", note);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return JsonValues.Parse(buffer);
    }

    private static void Raw(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string entryId,
        string fieldKey,
        JsonElement value)
    {
        string path = fixture.Layout.EntryFile(workId, domainKey, entryId);

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("Fields");
            writer.WriteStartObject();

            if (document.RootElement.TryGetProperty("Fields", out JsonElement fields))
            {
                foreach (JsonProperty property in fields.EnumerateObject())
                {
                    if (!property.NameEquals(fieldKey))
                    {
                        property.WriteTo(writer);
                    }
                }
            }

            writer.WritePropertyName(fieldKey);
            value.WriteTo(writer);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        File.WriteAllBytes(path, buffer.ToArray());
    }

    private static JsonElement Field(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string entryId,
        string fieldKey)
    {
        return fixture.Entries.Read(workId, domainKey, entryId)[fieldKey];
    }

    private static IReadOnlyList<string> Words(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string entryId,
        string fieldKey)
    {
        return JsonValues.WordsOrSingle(fixture.Entries.Read(workId, domainKey, entryId), fieldKey);
    }

    private static IReadOnlyList<string> Targets(WorksFixture fixture, string workId, string entryId)
    {
        IReadOnlyDictionary<string, JsonElement> fields = fixture.Entries.Read(
            workId,
            WorkDomains.CharacterKey,
            entryId);

        if (!fields.TryGetValue("Relations", out JsonElement value) || value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return
        [
            .. value
                .EnumerateArray()
                .Where(row => row.ValueKind == JsonValueKind.Object && row.TryGetProperty("Target", out _))
                .Select(row => row.GetProperty("Target").GetString() ?? string.Empty)
        ];
    }
}
