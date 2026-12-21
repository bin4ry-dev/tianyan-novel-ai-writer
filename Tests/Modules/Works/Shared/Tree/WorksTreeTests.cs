using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.UI.Trees;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksTreeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void ChapterLabelsTrackTitleAndLanguageChangesWithoutRetainingOldFormatting()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var language = System.Globalization.CultureInfo.CurrentUICulture;
        WorkEntryNode node = new("Work-0001", WorkDomains.ChapterKey,
            new WorkIndexEntry { Id = "Chapter-0007", Number = 7, Title = "山门" });

        try
        {
            foreach (string name in new[] { "zh-CN", "en-US", "zh-CN" })
            {
                System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(name);
                System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(name);

                foreach (string title in new[] { "山门", "雪夜", "Chapter-0007" })
                {
                    node.Title = title;
                    Assert.Equal(WorkChapterLabel.Compose(node.Id, node.Number, title), node.Label);
                    Assert.Equal(WorkChapterLabel.Compose(node.Id, node.Number, title), node.Label);
                }
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
            System.Globalization.CultureInfo.CurrentUICulture = language;
        }
    }

    [Fact(Explicit = true)]
    public void ReportRepeatedChapterLabels()
    {
        global::TY.Tests.Framework.Common.ProbeReport report = new("目录节点标签");
        WorkEntryNode[] nodes = [.. Enumerable.Range(1, 1000).Select(index => new WorkEntryNode("Work-0001", WorkDomains.ChapterKey,
            new WorkIndexEntry { Id = $"Chapter-{index:D4}", Number = index, Title = "山门雪夜" }))];

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;
            int size = report.Measure("C19 1000标签读取20次", () =>
            {
                int sum = 0;

                for (int repeat = 0; repeat < 20; repeat++)
                {
                    foreach (WorkEntryNode node in nodes)
                    {
                        sum += node.Label.Length;
                    }
                }

                return sum;
            });
            report.Output("总长度", size.ToString());
            report.Output("全部标签", string.Join("|", nodes.Select(node => node.Label)));
        }

        report.Write(TestContext.Current.TestOutputHelper!);
    }

    [Fact]
    public async Task TheManuscriptTreeIsWorkThenVolumeThenChapter()
    {
        using WorksFixture fixture = new();

        WorkItem work = await Seed(fixture);

        TreeSource source = new();

        source.SetRoots(fixture.Builder.Manuscript([work]));

        await ExpandAll(source);

        Assert.Equal([0, 1, 2, 2, 1], Levels(source));

        Assert.IsType<WorkNode>(source.Rows[0].Node);
        Assert.Equal(WorkDomains.VolumeKey, ((WorkEntryNode)source.Rows[1].Node).DomainKey);
        Assert.Equal(WorkDomains.ChapterKey, ((WorkEntryNode)source.Rows[2].Node).DomainKey);
    }

    [Fact]
    public async Task TheConceptTreeIsBranchThenDomainThenCategoryThenEntry()
    {
        using WorksFixture fixture = new();

        WorkItem work = await Seed(fixture);

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, categoryKey: "Protagonist", token: Token);

        TreeSource source = new();

        source.SetRoots(await fixture.Builder.ConceptAsync(work.Id, Token));

        await ExpandAll(source);

        Assert.IsType<WorkBranchNode>(source.Rows[0].Node);
        Assert.Equal(0, source.Rows[0].Level);

        TreeRow character = source.Rows.Single(row => row.Node is WorkDomainNode { Key: "Character" });

        Assert.Equal(1, character.Level);

        TreeRow protagonist = source.Rows.Single(row => row.Node is WorkCategoryNode { Key: "Protagonist" });

        Assert.Equal(2, protagonist.Level);
        Assert.Equal(3, source.Rows.Single(row => row.Node is WorkEntryNode { DomainKey: "Character" }).Level);
    }

    [Fact]
    public async Task TheTwoBranchesComeFirstAndCarryTheElevenDomains()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        IReadOnlyList<ITreeNode> roots = await fixture.Builder.ConceptAsync(work.Id, Token);

        Assert.Equal(2, roots.Count);
        Assert.Equal(7, roots[0].Children.Count);
        Assert.Equal(4, roots[1].Children.Count);
        Assert.Equal(WorkDomains.DesignBranch, ((WorkBranchNode)roots[0]).Key);
        Assert.Equal(WorkDomains.WritingBranch, ((WorkBranchNode)roots[1]).Key);
    }

    [Fact]
    public async Task FixedCategoriesShowUpEvenWhenNothingHasBeenGeneratedIntoThem()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkDomainNode character = await Domain(fixture, work.Id, WorkDomains.CharacterKey);

        Assert.Equal(5, character.Children.Count);
        Assert.True(character.HasChildren);
        Assert.All(character.Children, node => Assert.Empty(node.Children));
        Assert.All(character.Children, node => Assert.True(node.HasChildren));
    }

    [Fact]
    public async Task AGeneratedEntryLandsUnderTheCategoryItsFieldPointsAt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, categoryKey: "Protagonist", token: Token);
        await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, categoryKey: "Extra", token: Token);
        await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, categoryKey: "Extra", token: Token);

        WorkDomainNode character = await Domain(fixture, work.Id, WorkDomains.CharacterKey);

        Assert.Equal([1, 0, 0, 0, 2], [.. character.Children.Select(node => node.Children.Count)]);
    }

    [Fact]
    public async Task AnEntryMadeByHandLandsInTheFallbackClassSoNoUnassignedBucketEverAppears()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkDomainNode before = await Domain(fixture, work.Id, WorkDomains.CharacterKey);

        Assert.DoesNotContain(before.Children, node => ((WorkCategoryNode)node).Key == WorkCategories.UnassignedKey);

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, token: Token);

        fixture.Structure.Forget();

        WorkDomainNode after = await Domain(fixture, work.Id, WorkDomains.CharacterKey);

        Assert.DoesNotContain(after.Children, node => ((WorkCategoryNode)node).Key == WorkCategories.UnassignedKey);

        WorkCategoryNode fallback = Assert.IsType<WorkCategoryNode>(
            after.Children.Single(node => ((WorkCategoryNode)node).Key
                == WorkCategories.Fallback(WorkDomains.CharacterKey)!.Key));

        Assert.Single(fallback.Children);
    }

    [Fact]
    public async Task AnEntryWhoseCategoryLeftTheTableAlsoFallsIntoUnassigned()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, categoryKey: "Protagonist", token: Token);

        string index = fixture.Layout.DomainIndexFile(work.Id, WorkDomains.CharacterKey);

        File.WriteAllText(
            index,
            "{\"Entries\":[{\"Id\":\"Character-0001\",\"Title\":\"孤儿\",\"Order\":0,\"CategoryKey\":\"Gone\"}]}");

        fixture.Structure.Forget();

        WorkDomainNode character = await Domain(fixture, work.Id, WorkDomains.CharacterKey);

        Assert.Equal(WorkCategories.UnassignedKey, ((WorkCategoryNode)character.Children[^1]).Key);
        Assert.Single(character.Children[^1].Children);
    }

    [Fact]
    public async Task TheVolumeSlotsFollowHowManyVolumesExist()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        Assert.Empty((await Domain(fixture, work.Id, WorkDomains.ChapterKey)).Children);
        Assert.Empty((await Domain(fixture, work.Id, WorkDomains.BlueprintKey)).Children);

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token);
        await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token);
        await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token);

        WorkDomainNode chapters = await Domain(fixture, work.Id, WorkDomains.ChapterKey);
        WorkDomainNode blueprints = await Domain(fixture, work.Id, WorkDomains.BlueprintKey);

        Assert.Equal(3, chapters.Children.Count);
        Assert.Equal(3, blueprints.Children.Count);
        Assert.All(chapters.Children, node => Assert.IsType<WorkCategoryNode>(node));
        Assert.All(blueprints.Children, node => Assert.IsType<WorkCategoryNode>(node));
    }

    [Fact]
    public async Task AWritingDomainKeepsItsExpanderEvenBeforeAnyVolumeExists()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        foreach (string domainKey in new[] { WorkDomains.ChapterKey, WorkDomains.BlueprintKey })
        {
            WorkDomainNode domain = await Domain(fixture, work.Id, domainKey);

            Assert.Empty(domain.Children);
            Assert.True(domain.HasChildren);
        }

        Assert.All(
            (await fixture.Builder.ReferenceTreeAsync(work.Id, Token))
                .SelectMany(branch => branch.Children)
                .OfType<WorkDomainNode>(),
            domain => Assert.True(domain.HasChildren));
    }

    [Fact]
    public void ADomainNodeInTheConversationTreeStaysALeafSoClickingItClosesThePanel()
    {
        WorkDomainRow row = WorkDomains.Find(WorkDomains.ChapterKey)!;

        Assert.False(new WorkDomainNode("Work-0001", row, []).HasChildren);
        Assert.True(new WorkDomainNode("Work-0001", row, [], true).HasChildren);
    }

    [Fact]
    public async Task EveryVolumeSitsInTheOneWholeBookCategory()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkDomainNode empty = await Domain(fixture, work.Id, WorkDomains.VolumeKey);

        Assert.Equal(
            WorkCategories.BookKey,
            Assert.IsType<WorkCategoryNode>(Assert.Single(empty.Children)).Key);

        WorkIndexEntry first = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;
        WorkIndexEntry second = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        WorkDomainNode volumes = await Domain(fixture, work.Id, WorkDomains.VolumeKey);
        WorkCategoryNode book = Assert.IsType<WorkCategoryNode>(Assert.Single(volumes.Children));

        Assert.Equal(
            [first.Id, second.Id],
            [.. book.Children.Select(node => Assert.IsType<WorkEntryNode>(node).Id)]);
        Assert.All(book.Children, node => Assert.Empty(node.Children));
    }

    [Fact]
    public async Task EachChapterSitsInItsVolumesSlot()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry first = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;
        WorkIndexEntry second = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, first.Id, token: Token);
        await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, first.Id, token: Token);
        await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, second.Id, token: Token);

        WorkDomainNode chapters = await Domain(fixture, work.Id, WorkDomains.ChapterKey);

        Assert.Equal([2, 1], [.. chapters.Children.Select(node => node.Children.Count)]);
    }

    [Fact]
    public async Task TheOutlineKeepsItsWholeBookCategory()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkDomainNode empty = await Domain(fixture, work.Id, WorkDomains.OutlineKey);

        Assert.Equal("Whole", Assert.IsType<WorkCategoryNode>(Assert.Single(empty.Children)).Key);

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.OutlineKey, token: Token);

        WorkDomainNode outline = await Domain(fixture, work.Id, WorkDomains.OutlineKey);
        WorkCategoryNode whole = Assert.IsType<WorkCategoryNode>(Assert.Single(outline.Children));

        Assert.IsType<WorkEntryNode>(Assert.Single(whole.Children));
    }

    [Fact]
    public async Task ChaptersWhoseVolumeIsGoneDoNotSurfaceInTheManuscriptTree()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, token: Token);

        File.WriteAllText(
            fixture.Layout.DomainIndexFile(work.Id, WorkDomains.ChapterKey),
            "{\"Entries\":[{\"Id\":\"Chapter-0009\",\"Title\":\"孤儿章\",\"Order\":0,"
                + "\"ParentId\":\"Volume-0404\",\"Words\":120}]}");

        fixture.Structure.Forget();

        WorkNode root = fixture.Builder.Manuscript([work])[0];

        await root.EnsureChildrenAsync(Token);

        Assert.Empty(Assert.Single(root.Children).Children);
    }

    [Fact]
    public async Task AChapterOnlyReachesTheManuscriptTreeOnceItHasProse()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        WorkIndexEntry outlined = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        WorkIndexEntry written = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        Assert.Empty(Assert.Single(await Volumes(fixture, work)).Children);

        fixture.Manuscript.TryWrite(work.Id, written.Id, "门里那半截名字。");

        WorkEntryNode landed = Assert.IsType<WorkEntryNode>(
            Assert.Single(Assert.Single(await Volumes(fixture, work)).Children));

        Assert.Equal(written.Id, landed.Id);

        WorkDomainNode chapters = await Domain(fixture, work.Id, WorkDomains.ChapterKey);

        Assert.Equal(
            [outlined.Id, written.Id],
            [.. chapters.Children.SelectMany(slot => slot.Children)
                .Select(node => ((WorkEntryNode)node).Id)]);
    }

    [Fact]
    public async Task AChapterThatLostItsProseLeavesTheManuscriptTreeAgain()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        fixture.Manuscript.TryWrite(work.Id, chapter.Id, "贴吧残页与消防通道。");

        Assert.Single(Assert.Single(await Volumes(fixture, work)).Children);

        fixture.Manuscript.TryWrite(work.Id, chapter.Id, string.Empty);

        Assert.Empty(Assert.Single(await Volumes(fixture, work)).Children);
    }

    [Fact]
    public async Task AChapterShowsItsNumberAheadOfItsTitleInBothTrees()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        await fixture.Structure.RenameAsync(work.Id, WorkDomains.ChapterKey, chapter.Id, "贴吧残页与消防通道", Token);

        fixture.Manuscript.TryWrite(work.Id, chapter.Id, "门里那半截名字。");

        WorkEntryNode inManuscript = Assert.IsType<WorkEntryNode>(
            Assert.Single(Assert.Single(await Volumes(fixture, work)).Children));

        Assert.Equal("贴吧残页与消防通道", inManuscript.Title);
        Assert.Equal(1, inManuscript.Number);
        Assert.Equal("第1章 贴吧残页与消防通道", inManuscript.Label);

        WorkDomainNode chapters = await Domain(fixture, work.Id, WorkDomains.ChapterKey);
        WorkEntryNode inConcept = Assert.IsType<WorkEntryNode>(
            Assert.Single(chapters.Children.SelectMany(slot => slot.Children)));

        Assert.Equal("第1章 贴吧残页与消防通道", inConcept.Label);
    }

    [Fact]
    public async Task AChapterStillCarryingItsDefaultNameIsNotNumberedTwice()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        WorkEntryNode node = new(work.Id, WorkDomains.ChapterKey, chapter);

        Assert.Equal(WorksText.DefaultChapterName(1), node.Title);
        Assert.Equal(WorksText.DefaultChapterName(1), node.Label);
    }

    [Fact]
    public void OnlyChaptersCarryANumberInTheirLabel()
    {
        WorkIndexEntry entry = new() { Id = "Character-0001", Title = "沈砚", Order = 0 };
        WorkEntryNode node = new("Work-0001", WorkDomains.CharacterKey, entry);

        Assert.Equal(0, node.Number);
        Assert.Equal("沈砚", node.Label);
    }

    [Fact]
    public async Task RenamingAChapterMovesItsLabelAlongWithItsTitle()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        WorkEntryNode node = new(work.Id, WorkDomains.ChapterKey, chapter);
        List<string> changed = [];

        node.PropertyChanged += (_, arguments) => changed.Add(arguments.PropertyName ?? string.Empty);

        node.Title = "可记名额度：二";

        Assert.Equal("第1章 可记名额度：二", node.Label);
        Assert.Contains(nameof(WorkEntryNode.Label), changed);
    }

    [Fact]
    public async Task TheChapterBriefAndIdCarryTheSameSystemAssignedNumber()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateChaptersAsync(work.Id, volume.Id, [33], Token))[33];

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.ChapterKey,
            chapter.Id,
            new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(33)
            },
            "雨夜外勤",
            token: Token);

        Assert.Equal("Chapter-0033", chapter.Id);
        Assert.Equal(33, Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey)).Number);

        fixture.Manuscript.TryWrite(work.Id, chapter.Id, "灯闪三下停一下。");

        WorkEntryNode landed = Assert.IsType<WorkEntryNode>(
            Assert.Single(Assert.Single(await Volumes(fixture, work)).Children));

        Assert.Equal(33, landed.Number);
        Assert.Equal("第33章 雨夜外勤", landed.Label);
        Assert.Equal(33, Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey)).Number);
    }

    [Fact]
    public async Task ABriefWithANumberButNoTitleShowsThatNumberOnlyOnce()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateChaptersAsync(work.Id, volume.Id, [33], Token))[33];

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.ChapterKey,
            chapter.Id,
            new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(33)
            },
            token: Token);

        WorkIndexEntry row = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey));

        Assert.Equal(WorksText.DefaultChapterName(33), row.Title);
        Assert.Equal(WorksText.DefaultChapterName(33), new WorkEntryNode(work.Id, WorkDomains.ChapterKey, row).Label);
    }

    [Fact]
    public void AChapterCarriesItsPolishStateForColourAndKeepsTheWordCountPlain()
    {
        static WorkEntryNode Node(WorkPolishState? state)
        {
            WorkIndexEntry row = new()
            {
                Id = "Chapter-0001",
                Title = "雪夜",
                Words = 3251,
                Polish = state is { } known ? new WorkPolishMark { State = known } : null
            };

            return new WorkEntryNode("Work-0001", WorkDomains.ChapterKey, row);
        }

        Assert.Equal(WorkPolishState.Polished, Node(WorkPolishState.Polished).Polish);
        Assert.Equal(WorkPolishState.Rejected, Node(WorkPolishState.Rejected).Polish);
        Assert.Equal(WorkPolishState.Running, Node(WorkPolishState.Running).Polish);
        Assert.Equal(WorkPolishState.None, Node(null).Polish);

        foreach (WorkPolishState? state in new WorkPolishState?[]
        {
            WorkPolishState.Polished,
            WorkPolishState.Rejected,
            WorkPolishState.Running,
            null
        })
        {
            Assert.Equal(WorksText.SummaryWords(3251), Node(state).Detail);
        }
    }

    private static async Task<IReadOnlyList<ITreeNode>> Volumes(WorksFixture fixture, WorkItem work)
    {
        WorkNode root = fixture.Builder.Manuscript([work])[0];

        await root.EnsureChildrenAsync(Token);

        return root.Children;
    }

    [Fact]
    public async Task CollapsingAVolumeTakesItsChaptersOutInOneGo()
    {
        using WorksFixture fixture = new();

        WorkItem work = await Seed(fixture);

        TreeSource source = new();

        source.SetRoots(fixture.Builder.Manuscript([work]));

        await ExpandAll(source);

        int expanded = source.Rows.Count;
        TreeRow volume = source.Rows.First(row => row.Node is WorkEntryNode { DomainKey: "Volume" });

        source.Collapse(volume);

        Assert.Equal(expanded - 2, source.Rows.Count);
        Assert.False(volume.IsExpanded);
    }

    [Fact]
    public void EveryNodeKindCarriesADistinctKey()
    {
        WorkItem work = new("Work-0001", "神秘", 0);
        WorkIndexEntry entry = new() { Id = "Character-0001", Title = "沈昭", Order = 0 };

        WorkNode workNode = new(work, (_, _) => Task.FromResult<IReadOnlyList<ITreeNode>>([]));
        WorkBranchNode branch = new(WorkDomains.Branches[0], []);
        WorkDomainNode domain = new(work.Id, WorkDomains.Find(WorkDomains.CharacterKey)!, []);
        WorkCategoryNode category = new(work.Id, WorkDomains.CharacterKey, WorkCategories.Fixed(WorkDomains.CharacterKey)[0], []);
        WorkEntryNode entryNode = new(work.Id, WorkDomains.CharacterKey, entry);

        string[] keys = [workNode.NodeKey, branch.NodeKey, domain.NodeKey, category.NodeKey, entryNode.NodeKey];

        Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("Work-0001", workNode.NodeKey);
        Assert.Equal("Work-0001|Character|Protagonist", category.NodeKey);
        Assert.Equal("Work-0001|Character|Character-0001", entryNode.NodeKey);
    }

    private static async Task<WorkDomainNode> Domain(WorksFixture fixture, string workId, string domainKey)
    {
        IReadOnlyList<ITreeNode> roots = await fixture.Builder.ConceptAsync(workId, CancellationToken.None);

        return roots
            .SelectMany(branch => branch.Children)
            .OfType<WorkDomainNode>()
            .Single(domain => domain.Key == domainKey);
    }

    private static async Task<WorkItem> Seed(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync();

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey))!;

        WorkIndexEntry first = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id))!;
        WorkIndexEntry second = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id))!;

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey);

        fixture.Manuscript.TryWrite(work.Id, first.Id, "剑光过后，山门只剩雪。");
        fixture.Manuscript.TryWrite(work.Id, second.Id, "他把名字忘在门外。");

        return work;
    }

    private static async Task ExpandAll(TreeSource source)
    {
        for (int index = 0; index < source.Rows.Count; index++)
        {
            TreeRow row = source.Rows[index];

            if (row.HasChildren || row.Node.HasChildren)
            {
                await source.ExpandAsync(row);
            }
        }
    }

    private static int[] Levels(TreeSource source)
    {
        return [.. source.Rows.Select(row => row.Level)];
    }
}
