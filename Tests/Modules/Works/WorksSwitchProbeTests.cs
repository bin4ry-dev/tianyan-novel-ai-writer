using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Json;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public sealed class WorksSwitchProbeTests(ITestOutputHelper output)
{
    private const int LongBook = 120;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task ReportWhatTheProseGateCostsOnALongBook()
    {
        ProbeReport report = new("正文门禁");

        using WorksFixture fixture = new();

        Seeded book = await SeedAsync(fixture, LongBook, false);

        for (int index = 0; index < LongBook - 1; index++)
        {
            if (index == 59)
            {
                continue;
            }

            Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.Chapters[index], $"第{index + 1}章的正文"));
            fixture.Manuscript.Mark(
                book.WorkId,
                book.Chapters[index],
                index < 108 ? WorkLedgerStanding.Booked : WorkLedgerStanding.Pending);
        }

        await fixture.PackAsync(book.WorkId, Token);

        WorkIndexEntry last = Row(fixture, book, LongBook - 1);
        WorkPackageSlice slice = fixture.Packages.Slice(book.WorkId, book.VolumeId, last.Id)!;
        string notice = string.Empty;
        string owed = string.Empty;
        string stale = string.Empty;

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;

            for (int sample = 0; sample < 20; sample++)
            {
                notice = report.Measure($"C3 第 {LongBook} 章的门禁一次（打包是新的）", () => fixture.Gate.Ahead(book.WorkId, last, slice, false));
                owed = report.Measure("C3 找欠账章一次", () => fixture.Gate.Owed(book.WorkId, last));
            }
        }

        await fixture.Structure.CreateAsync(book.WorkId, WorkDomains.CharacterKey, null, null, Token);

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;

            for (int sample = 0; sample < 20; sample++)
            {
                stale = report.Measure("C3 打包已变时的硬门禁一次", () => fixture.Gate.Hard(book.WorkId, last, slice));
            }
        }

        report.Output("C3 门禁提示", Normalized(notice, book));
        report.Output("C3 欠账章", Normalized(owed, book));
        report.Output("C3 打包已变提示", Normalized(stale, book));
        report.Write(output);
    }

    [Fact(Explicit = true)]
    public async Task ReportWhatComingBackToTheCatalogCostsTheNextRecall()
    {
        ProbeReport report = new("回到作品页");

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;

            await ComeBackAsync(report, "保持原实现：回来时全清", viewModel => viewModel.LoadCommand.ExecuteAsync(null));
        }

        report.Write(output);
    }

    [Fact(Explicit = true)]
    public async Task ReportWhatBookingChaptersCostsWhileThePreviewIsHidden()
    {
        ProbeReport report = new("预览在后台");

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;

            await BookAsync(report, "改前：预览开着", hide: false);
            await BookAsync(report, "现在：预览切走了", hide: true);
        }

        report.Write(output);
    }

    private static async Task ComeBackAsync(
        ProbeReport report,
        string label,
        Func<CatalogViewModel, Task> comeBack)
    {
        using WorksFixture fixture = new();

        Seeded book = await SeedAsync(fixture, 30, true);
        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkRecallResult recalled = await fixture.Retrieval.ReapAsync(book.WorkId, book.Query, Token);

        fixture.Store.Reads.Clear();

        await report.MeasureAsync($"C4 {label}：回到作品页并做下一次召回", async () =>
        {
            await comeBack(viewModel);

            recalled = await fixture.Retrieval.ReapAsync(book.WorkId, book.Query, Token);

            return recalled;
        });

        report.Count($"C4 {label}：读盘次数", fixture.Store.Reads.Count);
        report.Output($"C4 {label}：召回", Normalized(string.Join("\n", recalled.Recall), book));
        report.Output($"C4 {label}：目录树", Normalized(string.Join("|", viewModel.Roots.OfType<WorkNode>().Select(node => node.Title)), book));
    }

    private static async Task BookAsync(ProbeReport report, string label, bool hide)
    {
        using WorksFixture fixture = new();

        Seeded book = await SeedAsync(fixture, 12, true);

        await fixture.PackAsync(book.WorkId, Token);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        PreviewViewModel viewModel = fixture.ViewModelPreview();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedChapter = viewModel.Chapters[^1];

        await viewModel.ComposeCommand.ExecuteAsync(viewModel.Chapters[^1].Id);

        if (hide)
        {
            viewModel.HideCommand.Execute(null);
        }

        int embedded = fixture.Embeddings.Calls;

        await report.MeasureAsync($"C5 {label}：连着入账 8 章", async () =>
        {
            for (int index = 0; index < 8; index++)
            {
                fixture.Manuscript.Mark(book.WorkId, book.Chapters[index], WorkLedgerStanding.Booked);

                if (viewModel.ComposeCommand.ExecutionTask is { } running)
                {
                    await running;
                }
            }

            return 0;
        });

        report.Count($"C5 {label}：嵌入调用次数", fixture.Embeddings.Calls - embedded);

        await viewModel.LoadCommand.ExecuteAsync(null);

        report.Output($"C5 {label}：切回后的部件", string.Join("|", viewModel.Parts.Select(part => part.Title + ":" + part.Body.Length)));
        report.Output("C5 切回后的完整上下文", string.Join("\n", viewModel.Parts.Select(part => part.Title + "|" + part.Tag + "|" + part.Body + "|" + part.Measure + "|" + part.IsDropped)));
    }

    private sealed record Seeded(string WorkId, string VolumeId, IReadOnlyList<string> Chapters, WorkRecallQuery Query);

    private static async Task<Seeded> SeedAsync(WorksFixture fixture, int count, bool written)
    {
        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token))!;
        WorkIndexEntry character = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.CharacterKey, null, null, Token))!;

        await fixture.Entries.WriteAsync(work.Id, WorkDomains.CharacterKey, character.Id, new Dictionary<string, JsonElement>(StringComparer.Ordinal), "林昭", null, Token);

        List<string> chapters = [];

        for (int index = 0; index < count; index++)
        {
            WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, null, Token))!;

            chapters.Add(chapter.Id);

            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.ChapterKey,
                chapter.Id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(index + 1),
                    ["Characters"] = JsonValues.Of([character.Id])
                },
                $"第{index + 1}章",
                null,
                Token);

            if (!written || index == count - 1)
            {
                continue;
            }

            string prose = $"第{index + 1}章，林昭在山门前站了很久，想起旧年的约定。风从松林里穿过去，石阶上只剩几行脚印。";

            Assert.True(fixture.Manuscript.TryWrite(work.Id, chapter.Id, prose));
            Assert.True(await fixture.Vectors.IndexAsync(work.Id, volume.Id, chapter.Id, prose, Token));

            WorkLedgerEntry entry = new() { Chapter = chapter.Id };

            entry.Fields[WorkLedger.CharacterField] = WorkPlaceholders.Word(character.Id);

            fixture.Ledger.Commit(work.Id, volume.Id, new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.CharacterStatesKey] = [entry]
            });
        }

        return new Seeded(work.Id, volume.Id, chapters, new WorkRecallQuery
        {
            Chapter = chapters[^1],
            Characters = [character.Id],
            Plan = "林昭回到山门，想起旧年的约定"
        });
    }

    private static WorkIndexEntry Row(WorksFixture fixture, Seeded book, int index)
    {
        return fixture.Storage
            .Entries(book.WorkId, WorkDomains.ChapterKey)
            .Single(entry => entry.Id == book.Chapters[index]);
    }

    private static string Normalized(string text, Seeded book)
    {
        return text.Replace(book.WorkId, "W", StringComparison.Ordinal);
    }
}
