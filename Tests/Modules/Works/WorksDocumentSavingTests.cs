using System.IO;
using global::TY.Framework.UI.Documents;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Works;

public sealed class WorksDocumentSavingTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingDuringAnExistingSaveWaitsForTheCapturedDraftAndPreservesNewEdits(bool prose)
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();
            WorkItem work = await fixture.CreateAsync(Token);
            WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token))!;
            string domain = prose ? WorkDomains.ChapterKey : WorkDomains.PlaceKey;
            WorkIndexEntry entry = (await fixture.Structure.CreateAsync(work.Id, domain, prose ? volume.Id : null, null, Token))!;
            DocumentTab tab = (prose
                ? await fixture.Prose.OpenAsync(work.Id, entry.Id, "正文", Token)
                : await fixture.Sheets.OpenAsync(work.Id, domain, entry.Id, "条目", Token))!;
            ProseViewModel? pv = (tab.Content as ProsePage)?.DataContext as ProseViewModel;
            SheetViewModel? sv = (tab.Content as SheetPage)?.DataContext as SheetViewModel;
            void Edit(string text)
            {
                if (pv is not null)
                {
                    pv.Body = text;
                }
                else
                {
                    sv!.Sections.SelectMany(section => section.Fields).Single(field => field.Key == "Description").Text = text;
                }
            }

            using ManualResetEventSlim release = new();
            TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            string watched = prose ? fixture.Layout.DomainIndexFile(work.Id, domain) : fixture.Layout.EntryFile(work.Id, domain, entry.Id);
            fixture.Store.AfterWrite = path =>
            {
                if (path == watched && entered.TrySetResult())
                {
                    Assert.True(release.Wait(TimeSpan.FromSeconds(10), Token));
                }
            };
            Task<bool>? saving = null;

            try
            {
                Edit("第一份草稿");
                saving = pv is not null ? pv.FlushAsync(true, Token) : sv!.FlushAsync(true, Token);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
                Assert.True(fixture.Scope.Holds(work.Id));
                Assert.False(fixture.Scope.TryRetire(work.Id));
                Edit("保存途中再次编辑");
                release.Set();
                fixture.Documents.Close(tab);
                Assert.DoesNotContain(tab, fixture.Documents.Tabs);
                Assert.Equal("保存途中再次编辑", prose
                    ? fixture.Manuscript.Read(work.Id, entry.Id)
                    : fixture.Entries.Read(work.Id, domain, entry.Id)["Description"].GetString());
                Assert.False(pv?.IsDirty ?? sv!.IsDirty);
            }
            finally
            {
                release.Set();
                fixture.Store.AfterWrite = null;

                if (saving is not null)
                {
                    await saving;
                }
            }
        });
    }

    [Fact]
    public async Task CompletingAnOlderAsyncProseSaveCannotMarkNewerEditsAsSaved()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();
            WorkItem work = await fixture.CreateAsync(Token);
            WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token))!;
            WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, null, Token))!;
            DocumentTab tab = (await fixture.Prose.OpenAsync(work.Id, chapter.Id, "正文", Token))!;
            ProseViewModel vm = (ProseViewModel)((ProsePage)tab.Content).DataContext;
            using ManualResetEventSlim release = new();
            TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Store.AfterWrite = _ =>
            {
                if (entered.TrySetResult())
                {
                    Assert.True(release.Wait(TimeSpan.FromSeconds(10), Token));
                }
            };
            Task<bool>? saving = null;

            try
            {
                vm.Body = "开始保存的版本";
                saving = vm.FlushAsync(true, Token);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
                vm.Body = "尚未保存的新版本";
                release.Set();
                Assert.True(await saving);
                Assert.True(vm.IsDirty);
                Assert.Equal("开始保存的版本", fixture.Manuscript.Read(work.Id, chapter.Id));
                Assert.True(vm.Flush());
                Assert.Equal("尚未保存的新版本", fixture.Manuscript.Read(work.Id, chapter.Id));
            }
            finally
            {
                release.Set();
                fixture.Store.AfterWrite = null;

                if (saving is not null)
                {
                    await saving;
                }
            }
        });
    }

    [Fact(Explicit = true)]
    public async Task ReportHiddenSheetRefreshes()
    {
        ProbeReport report = new("隐藏条目刷新");
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();
            WorkItem work = await fixture.CreateAsync(Token);
            WorkIndexEntry place = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.PlaceKey, null, null, Token))!;
            DocumentTab sheet = (await fixture.Sheets.OpenAsync(work.Id, WorkDomains.PlaceKey, place.Id, "地点", Token))!;
            SheetViewModel vm = (SheetViewModel)((SheetPage)sheet.Content).DataContext;
            DocumentTab other = fixture.Documents.Open("Other", "其它", new object());

            for (int round = 0; round <= report.Repeat; round++)
            {
                report.Warming = round == 0;
                fixture.Documents.Activate(sheet);

                if (vm.RefreshCommand.ExecutionTask is { } refreshing)
                {
                    await refreshing;
                }

                await vm.RefreshAsync(Token);
                fixture.Store.Reads.Clear();
                await report.MeasureAsync("C23 可见页20次刷新", async () =>
                {
                    for (int index = 0; index < 20; index++)
                    {
                        await vm.RefreshAsync(Token);
                    }

                    return true;
                });
                report.Count("C23 可见读取", fixture.Store.Reads.Count);
                Assert.Equal(20, fixture.Store.Reads.Count);
                string before = string.Join("|", vm.Sections.SelectMany(section => section.Fields).Select(field => field.Key + ":" + field.Text));
                fixture.Documents.Activate(other);
                fixture.Store.Reads.Clear();
                await report.MeasureAsync("C23 隐藏页20次刷新", async () =>
                {
                    for (int index = 0; index < 20; index++)
                    {
                        await vm.RefreshAsync(Token);
                    }

                    return true;
                });
                report.Count("C23 隐藏读取", fixture.Store.Reads.Count);
                fixture.Documents.Activate(sheet);

                if (vm.RefreshCommand.ExecutionTask is { } refreshed)
                {
                    await refreshed;
                }

                await vm.RefreshAsync(Token);
                string after = string.Join("|", vm.Sections.SelectMany(section => section.Fields).Select(field => field.Key + ":" + field.Text));
                Assert.Equal(before, after);
                report.Output("完整字段", after);
            }
        });
        report.Write(TestContext.Current.TestOutputHelper!);
    }

    [Fact]
    public async Task AHiddenCleanSheetReceivesTheLatestTitleReferenceAndFieldValuesWhenReactivated()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();
            WorkItem work = await fixture.CreateAsync(Token);
            WorkIndexEntry faction = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.FactionKey, null, null, Token))!;
            WorkIndexEntry place = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.PlaceKey, null, null, Token))!;
            fixture.Entries.Write(work.Id, WorkDomains.PlaceKey, place.Id, new Dictionary<string, System.Text.Json.JsonElement>
            {
                ["Description"] = WorkPlaceholders.Word("旧描写"),
                ["Faction"] = WorkPlaceholders.Word(faction.Id)
            });
            DocumentTab tab = (await fixture.Sheets.OpenAsync(work.Id, WorkDomains.PlaceKey, place.Id, "地点", Token))!;
            SheetViewModel vm = (SheetViewModel)((SheetPage)tab.Content).DataContext;
            fixture.Documents.Open("Other", "其它", new object());
            await fixture.Structure.RenameAsync(work.Id, WorkDomains.FactionKey, faction.Id, "新势力名称", Token);
            fixture.Entries.Write(work.Id, WorkDomains.PlaceKey, place.Id, new Dictionary<string, System.Text.Json.JsonElement>
            {
                ["Description"] = WorkPlaceholders.Word("新描写")
            }, title: "新地点名称");
            fixture.Store.Reads.Clear();
            await vm.RefreshAsync(Token);
            Assert.Empty(fixture.Store.Reads);
            Assert.Equal("旧描写", vm.Sections.SelectMany(section => section.Fields).Single(field => field.Key == "Description").Text);
            fixture.Documents.Activate(tab);

            if (vm.RefreshCommand.ExecutionTask is { } refresh)
            {
                await refresh;
            }

            Assert.Equal("新地点名称", vm.Title);
            Assert.Equal("新描写", vm.Sections.SelectMany(section => section.Fields).Single(field => field.Key == "Description").Text);
            Assert.Equal("新势力名称", Assert.Single(vm.Sections.SelectMany(section => section.Fields)
                .Single(field => field.Key == "Faction").Links).Title);
        });
    }

    [Fact]
    public async Task HiddenSheetsDeferReadsAndDoNotOverwriteUncommittedEditsWhenShown()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();
            WorkItem work = await fixture.CreateAsync(Token);
            WorkIndexEntry entry = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.PlaceKey, null, null, Token))!;
            DocumentTab tab = (await fixture.Sheets.OpenAsync(work.Id, WorkDomains.PlaceKey, entry.Id, "地点", Token))!;
            SheetViewModel vm = (SheetViewModel)((SheetPage)tab.Content).DataContext;
            SheetField field = vm.Sections.SelectMany(section => section.Fields).Single(field => field.Key == "Description");
            field.Text = "未保存的内容";
            fixture.Documents.Open("Other", "其它", new object());
            fixture.Store.Reads.Clear();
            await vm.RefreshAsync(Token);
            await vm.RefreshAsync(Token);
            Assert.Empty(fixture.Store.Reads);
            fixture.Documents.Activate(tab);
            await vm.RefreshAsync(Token);
            Assert.Same(field, vm.Sections.SelectMany(section => section.Fields).Single(item => item.Key == "Description"));
            Assert.Equal("未保存的内容", field.Text);
            await vm.FlushAsync(true, Token);
            Assert.Equal("未保存的内容", fixture.Entries.Read(work.Id, WorkDomains.PlaceKey, entry.Id)["Description"].GetString());
        });
    }
}
