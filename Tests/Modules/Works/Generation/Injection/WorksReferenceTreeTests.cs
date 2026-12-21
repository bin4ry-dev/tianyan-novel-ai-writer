using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Trees;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksReferenceTreeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnEmptyWorkStillShowsTheDesignAndWritingSkeleton()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        IReadOnlyList<ITreeNode> roots = await fixture.Builder.ReferenceTreeAsync(work.Id, Token);

        string[] branches = [.. roots.OfType<WorkBranchNode>().Select(branch => branch.Key)];

        Assert.Equal([WorkDomains.DesignBranch, WorkDomains.WritingBranch], branches);

        WorkBranchNode design = roots.OfType<WorkBranchNode>().Single(branch => branch.Key == WorkDomains.DesignBranch);

        Assert.NotEmpty(design.Children);
        Assert.All(design.Children, node => Assert.IsType<WorkDomainNode>(node));
    }

    [Fact]
    public async Task OnlyIndexedDomainsSurfaceAndNonEntryShapesStayOut()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        IReadOnlyList<ITreeNode> roots = await fixture.Builder.ReferenceTreeAsync(work.Id, Token);

        string[] domains =
        [
            .. roots
                .SelectMany(branch => branch.Children)
                .OfType<WorkDomainNode>()
                .Select(domain => domain.Key)
        ];

        Assert.All(domains, key => Assert.True(WorkDomains.Find(key)!.HasIndex));
        Assert.DoesNotContain(WorkDomains.ManuscriptKey, domains);
        Assert.DoesNotContain(WorkDomains.ConversationKey, domains);
        Assert.Contains(WorkDomains.CharacterKey, domains);
    }

    [Fact]
    public async Task AnEntryLandsUnderItsCategoryWhileTheOtherCategoriesStayVisible()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, categoryKey: "Protagonist", token: Token);

        IReadOnlyList<ITreeNode> roots = await fixture.Builder.ReferenceTreeAsync(work.Id, Token);

        WorkDomainNode character = roots
            .SelectMany(branch => branch.Children)
            .OfType<WorkDomainNode>()
            .Single(domain => domain.Key == WorkDomains.CharacterKey);

        Assert.Equal(
            WorkCategories.Fixed(WorkDomains.CharacterKey).Count,
            character.Children.OfType<WorkCategoryNode>().Count());

        WorkCategoryNode protagonist = character.Children
            .OfType<WorkCategoryNode>()
            .Single(category => category.Key == "Protagonist");

        WorkEntryNode entry = Assert.IsType<WorkEntryNode>(Assert.Single(protagonist.Children));

        Assert.Equal(WorkDomains.CharacterKey, entry.DomainKey);
    }

    [Fact]
    public void OnlyLeafEntryNodesMapToAReference()
    {
        WorkItem work = new("Work-0001", "神秘", 0);
        WorkIndexEntry entry = new() { Id = "Character-0001", Title = "林东", Order = 0 };

        WorkEntryNode entryNode = new(work.Id, WorkDomains.CharacterKey, entry);
        WorkBranchNode branch = new(WorkDomains.Branches[0], []);
        WorkDomainNode domain = new(work.Id, WorkDomains.Find(WorkDomains.CharacterKey)!, []);
        WorkCategoryNode category = new(work.Id, WorkDomains.CharacterKey, WorkCategories.Fixed(WorkDomains.CharacterKey)[0], []);

        GenerationReference reference = Assert.IsType<GenerationReference>(WorkTreeBuilder.Reference(entryNode));

        Assert.Equal(WorkDomains.CharacterKey, reference.DomainKey);
        Assert.Equal("Character-0001", reference.EntryId);
        Assert.Equal("林东", reference.Title);

        Assert.Null(WorkTreeBuilder.Reference(branch));
        Assert.Null(WorkTreeBuilder.Reference(domain));
        Assert.Null(WorkTreeBuilder.Reference(category));
        Assert.Null(WorkTreeBuilder.Reference(null));
    }

    [Fact]
    public async Task AChapterInThePickerShowsItsNumberAheadOfItsTitleAndIsPickedThatWay()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);

            WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.VolumeKey,
                token: Token))!;

            WorkIndexEntry chapter = (await fixture.Structure.CreateChaptersAsync(work.Id, volume.Id, [33], Token))[33];

            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.ChapterKey,
                chapter.Id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(33)
                },
                "雨夜外勤",
                token: Token);

            IReadOnlyList<ITreeNode> roots = await fixture.Builder.ReferenceTreeAsync(work.Id, Token);

            WorkEntryNode leaf = Flatten(roots)
                .OfType<WorkEntryNode>()
                .Single(node => node.DomainKey == WorkDomains.ChapterKey);

            GenerationReference reference = Assert.IsType<GenerationReference>(WorkTreeBuilder.Reference(leaf));

            Assert.Equal(chapter.Id, reference.EntryId);
            Assert.Equal("第33章 雨夜外勤", reference.Title);
            Assert.Equal("第33章 雨夜外勤", Shown(leaf));
        });
    }

    [Fact]
    public async Task AnEntryThatIsNotAChapterShowsAndIsPickedUnderItsOwnName()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);

            WorkIndexEntry character = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.CharacterKey,
                categoryKey: "Protagonist",
                token: Token))!;

            await fixture.Structure.RenameAsync(work.Id, WorkDomains.CharacterKey, character.Id, "沈砚", Token);

            IReadOnlyList<ITreeNode> roots = await fixture.Builder.ReferenceTreeAsync(work.Id, Token);

            WorkEntryNode leaf = Flatten(roots)
                .OfType<WorkEntryNode>()
                .Single(node => node.DomainKey == WorkDomains.CharacterKey);

            Assert.Equal("沈砚", WorkTreeBuilder.Reference(leaf)!.Title);
            Assert.Equal("沈砚", Shown(leaf));
        });
    }

    private static IEnumerable<ITreeNode> Flatten(IEnumerable<ITreeNode> nodes)
    {
        foreach (ITreeNode node in nodes)
        {
            yield return node;

            foreach (ITreeNode child in Flatten(node.Children))
            {
                yield return child;
            }
        }
    }

    private static string Shown(ITreeNode node)
    {
        string assembly = typeof(WorkEntryNode).Assembly.GetName().Name ?? string.Empty;

        ResourceDictionary templates = new()
        {
            Source = new Uri($"pack://application:,,,/{assembly};component/Framework/UI/Chat/Composer/ComposerTemplates.xaml")
        };

        Window window = new()
        {
            Width = 360,
            SizeToContent = SizeToContent.Height,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Content = new ContentControl
            {
                Content = node,
                ContentTemplate = Assert.IsType<DataTemplate>(templates["ReferenceNodeTemplate"])
            }
        };

        try
        {
            window.Show();
            window.UpdateLayout();

            return Descendants<TextBlock>(window).Single().Text;
        }
        finally
        {
            window.Close();
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is T match)
            {
                yield return match;
            }

            foreach (T deeper in Descendants<T>(child))
            {
                yield return deeper;
            }
        }
    }
}
