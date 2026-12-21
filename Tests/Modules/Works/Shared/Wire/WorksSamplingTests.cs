using System.Collections.Generic;
using System.Linq;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksSamplingTests
{
    private static IReadOnlyList<NovelChapterLink> Make(int count)
    {
        List<NovelChapterLink> rows = new(count);

        for (int index = 1; index <= count; index++)
        {
            rows.Add(new NovelChapterLink(index, $"第{index}章 标题{index}", $"http://x/{index}.html"));
        }

        return rows;
    }

    [Fact]
    public void FewerThanTenChaptersComeBackWhole()
    {
        IReadOnlyList<NovelChapterLink> picked = WorkChapterSampling.Pick(Make(6));

        Assert.Equal(6, picked.Count);
        Assert.Equal([1, 2, 3, 4, 5, 6], picked.Select(chapter => chapter.Ordinal));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(200)]
    [InlineData(3000)]
    public void ADefaultPullLandsTwelveChaptersNoMatterHowLongTheBook(int count)
    {
        Assert.Equal(12, WorkChapterSampling.Pick(Make(count)).Count);
    }

    [Fact]
    public void TheCountIsClampedIntoTheTenToFifteenBand()
    {
        Assert.Equal(10, WorkChapterSampling.Pick(Make(500), 3).Count);
        Assert.Equal(15, WorkChapterSampling.Pick(Make(500), 99).Count);
    }

    [Fact]
    public void TheGoldenOpeningAndTheEndingAreAlwaysKept()
    {
        int[] ordinals = [.. WorkChapterSampling.Pick(Make(100)).Select(chapter => chapter.Ordinal)];

        Assert.Equal(12, ordinals.Length);
        Assert.Equal([1, 2, 3], ordinals[..3]);
        Assert.Equal(100, ordinals[^1]);
        Assert.Contains(99, ordinals);
        Assert.Equal([.. ordinals.OrderBy(ordinal => ordinal)], ordinals);
        Assert.Equal(ordinals.Length, ordinals.Distinct().Count());
    }

    [Fact]
    public void AnnouncementRowsAreDropped()
    {
        List<NovelChapterLink> rows = [];
        int ordinal = 1;

        rows.Add(new NovelChapterLink(ordinal++, "公告：本书今日上架", "u0"));

        for (int index = 1; index <= 11; index++)
        {
            rows.Add(new NovelChapterLink(ordinal++, $"第{index}章 标题", $"u{index}"));
        }

        rows.Add(new NovelChapterLink(ordinal++, "请假一天", "ur"));
        rows.Add(new NovelChapterLink(ordinal++, "第12章 结局", "u12"));

        IReadOnlyList<NovelChapterLink> picked = WorkChapterSampling.Pick(rows);

        Assert.Equal(12, picked.Count);
        Assert.All(picked, chapter => Assert.DoesNotContain("公告", chapter.Title));
        Assert.All(picked, chapter => Assert.DoesNotContain("请假", chapter.Title));
        Assert.All(picked, chapter => Assert.DoesNotContain("上架", chapter.Title));
    }
}
