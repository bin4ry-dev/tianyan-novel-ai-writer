using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Documents;
using global::TY.Framework.UI.Menus;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Assistant.Agents;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Works.Prose;

public class ProsePageTests
{
    private const int StressWords = 100_000;

    private const int ChapterWords = 2_800;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnAgentManuscriptWriteRefreshesTheOpenChapterProse()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();
            (string workId, string chapterId) = await SeedAsync(fixture);

            DocumentTab tab = (await fixture.Prose.OpenAsync(workId, chapterId, "第1章", Token))!;
            ProseViewModel viewModel = (ProseViewModel)((ProsePage)tab.Content).DataContext;
            using JsonDocument generated = JsonDocument.Parse("\"Agent 新写入的正文。\"");

            AgentDomainCall written = await fixture.Domain(WorkDomains.ManuscriptKey).WriteAsync(
                new AgentDomainCall(workId, WorkDomains.ManuscriptKey)
                {
                    ScopeId = chapterId,
                    Arguments = fixture.Stamped(new AgentDomainCall(workId, WorkDomains.ManuscriptKey)).Arguments,
                    Generated = generated.RootElement.Clone()
                },
                Token);

            Assert.Single(written.Entries);

            for (int attempt = 0; attempt < 100 && viewModel.Body != "Agent 新写入的正文。"; attempt++)
            {
                await Task.Delay(10, Token);
            }

            Assert.Equal("Agent 新写入的正文。", viewModel.Body);
            Assert.Equal("Agent 新写入的正文。", fixture.Manuscript.Read(workId, chapterId));
            Assert.False(viewModel.IsDirty);
        });
    }

    [Fact]
    public async Task AnAgentWriteWaitsForUnsavedProseToBeSavedBeforeRefreshingIt()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();
            (string workId, string chapterId) = await SeedAsync(fixture);
            DocumentTab tab = (await fixture.Prose.OpenAsync(workId, chapterId, "第1章", Token))!;
            ProseViewModel viewModel = (ProseViewModel)((ProsePage)tab.Content).DataContext;
            viewModel.Body = "本地未保存正文。";
            using JsonDocument generated = JsonDocument.Parse("\"Agent 写入的正文。\"");

            await fixture.Domain(WorkDomains.ManuscriptKey).WriteAsync(
                new AgentDomainCall(workId, WorkDomains.ManuscriptKey)
                {
                    ScopeId = chapterId,
                    Arguments = fixture.Stamped(new AgentDomainCall(workId, WorkDomains.ManuscriptKey)).Arguments,
                    Generated = generated.RootElement.Clone()
                },
                Token);

            for (int attempt = 0; attempt < 100 && fixture.Manuscript.Read(workId, chapterId) != "Agent 写入的正文。"; attempt++)
            {
                await Task.Delay(10, Token);
            }

            Assert.Equal("本地未保存正文。", viewModel.Body);
            Assert.True(viewModel.IsDirty);

            Assert.True(await viewModel.FlushAsync(true, Token));

            for (int attempt = 0; attempt < 100 && viewModel.IsDirty; attempt++)
            {
                await Task.Delay(10, Token);
            }

            Assert.Equal("本地未保存正文。", viewModel.Body);
            Assert.Equal("本地未保存正文。", fixture.Manuscript.Read(workId, chapterId));
            Assert.False(viewModel.IsDirty);
        });
    }

    [Fact]
    public async Task AnAgentPolishWriteRefreshesTheOpenChapterProseAfterPolishSettlement()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();
            (string workId, string chapterId) = await SeedAsync(fixture);
            const string original = "剑光过后，山门只剩雪。林昭在雪里站了很久，才想起该走了。他没有回头，雪把脚印一寸一寸填平。";
            const string polished = "剑光过去了之后，那个山门就只剩下了雪。林昭在雪里头站了很久很久，才想起来该走了。他也没有回头，雪就把脚印给一寸一寸地填平了。";

            Assert.True(await fixture.Manuscript.TryWriteAsync(workId, chapterId, original, Token));

            DocumentTab tab = (await fixture.Prose.OpenAsync(workId, chapterId, "第1章", Token))!;
            ProseViewModel viewModel = (ProseViewModel)((ProsePage)tab.Content).DataContext;
            AgentDomains domains = new(
                WorkAgentDomains.Keys.Select(key => (IAgentDomain)fixture.Domain(key)),
                new RecordingLogger<AgentDomains>());
            IAgentDomain polish = domains.Find(WorkDomains.PolishKey)!;
            using JsonDocument query = JsonDocument.Parse("{\"query\":\"润色正文\"}");
            AgentPreparation prepared = await polish.PrepareAsync(
                new AgentDomainCall(workId, WorkDomains.PolishKey)
                {
                    ScopeId = chapterId,
                    Arguments = query.RootElement.Clone()
                },
                Token);
            using JsonDocument generated = JsonDocument.Parse(JsonSerializer.Serialize(polished));

            AgentDomainCall written = await polish.WriteAsync(
                prepared.Call with { Generated = generated.RootElement.Clone() },
                Token);

            Assert.Single(written.Entries);

            for (int attempt = 0; attempt < 100 && viewModel.Body != polished; attempt++)
            {
                await Task.Delay(10, Token);
            }

            Assert.Equal(polished, viewModel.Body);
            Assert.Equal(polished, fixture.Manuscript.Read(workId, chapterId));
            Assert.False(viewModel.IsDirty);
        });
    }

    [Fact]
    public async Task ThePageComesUpWithTheUndoStackCapped()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            ProseViewModel viewModel = await OpenedAsync(fixture, "第一句。");

            ProsePage page = new(viewModel);

            page.Measure(new Size(700, 900));
            page.Arrange(new Rect(0, 0, 700, 900));
            page.UpdateLayout();

            TextBox body = (TextBox)page.FindName("Body");

            Assert.Equal(ProseViewModel.UndoDepth, body.UndoLimit);
            Assert.True(body.AcceptsReturn);
            Assert.Equal(TextWrapping.Wrap, body.TextWrapping);
            Assert.Equal("第一句。", body.Text);
        });
    }

    [Fact]
    public async Task AHundredThousandWordChapterStillLaysOutInOnePass()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            ProseViewModel viewModel = await OpenedAsync(fixture, new string('字', StressWords));

            Stopwatch clock = Stopwatch.StartNew();

            ProsePage page = new(viewModel);

            page.Measure(new Size(700, 900));
            page.Arrange(new Rect(0, 0, 700, 900));
            page.UpdateLayout();

            clock.Stop();

            Console.WriteLine($"十万字正文首屏 {clock.ElapsedMilliseconds} 毫秒");

            Assert.Equal(StressWords, viewModel.Words);
            Assert.True(
                clock.Elapsed < TimeSpan.FromSeconds(5),
                $"十万字首屏用了 {clock.ElapsedMilliseconds} 毫秒，官方 TextBox 已经撑不住");

            ProseViewModel one = await OpenedAsync(fixture, new string('字', ChapterWords));

            Stopwatch typical = Stopwatch.StartNew();

            ProsePage sized = new(one);

            sized.Measure(new Size(700, 900));
            sized.Arrange(new Rect(0, 0, 700, 900));
            sized.UpdateLayout();

            typical.Stop();

            Console.WriteLine($"一章 {ChapterWords} 字首屏 {typical.ElapsedMilliseconds} 毫秒");
        });
    }

    [Fact]
    public async Task DoubleClickingTheBodyTakesTheWholeChapterNotJustTheWordUnderTheCursor()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            ProseViewModel viewModel = await OpenedAsync(fixture, "入秋第一夜，二十二点四十。\n\n我站在门洞里没动。");

            ProsePage page = new(viewModel);

            page.Measure(new Size(700, 900));
            page.Arrange(new Rect(0, 0, 700, 900));
            page.UpdateLayout();

            TextBox body = (TextBox)page.FindName("Body");

            body.CaretIndex = 3;

            Assert.Equal(0, body.SelectionLength);

            MouseButtonEventArgs clicked = new(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = Control.MouseDoubleClickEvent
            };

            body.RaiseEvent(clicked);

            Assert.True(clicked.Handled, "双击没被接住，正文还会落回官方的选词行为");
            Assert.Equal(body.Text.Length, body.SelectionLength);
            Assert.Equal(body.Text, body.SelectedText);
        });
    }

    [Fact]
    public async Task DoubleClickingAnEmptyChapterDoesNotPretendToSelectAnything()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            ProseViewModel viewModel = await OpenedAsync(fixture, string.Empty);

            ProsePage page = new(viewModel);

            page.Measure(new Size(700, 900));
            page.Arrange(new Rect(0, 0, 700, 900));
            page.UpdateLayout();

            TextBox body = (TextBox)page.FindName("Body");

            MouseButtonEventArgs clicked = new(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = Control.MouseDoubleClickEvent
            };

            body.RaiseEvent(clicked);

            Assert.False(clicked.Handled);
            Assert.Equal(0, body.SelectionLength);
        });
    }

    [Fact]
    public async Task TheRightClickMenuCarriesSelectAllAlongsideTheThreeClipboardVerbs()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            ProseViewModel viewModel = await OpenedAsync(fixture, "第一句。");

            ProsePage page = new(viewModel);

            page.Measure(new Size(700, 900));
            page.Arrange(new Rect(0, 0, 700, 900));
            page.UpdateLayout();

            TextBox body = (TextBox)page.FindName("Body");

            Assert.NotNull(body.ContextMenu);

            MenuItem[] items = [.. body.ContextMenu.Items.OfType<MenuItem>()];

            Assert.Equal(4, items.Length);

            Assert.Equal(
                [ApplicationCommands.Cut, ApplicationCommands.Copy, ApplicationCommands.Paste, ApplicationCommands.SelectAll],
                items.Select(item => item.Command));

            Assert.Equal(
                [MenuText.Cut, MenuText.Copy, MenuText.Paste, MenuText.SelectAll],
                items.Select(item => item.Header));

            Assert.Single(body.ContextMenu.Items.OfType<Separator>());
        });
    }

    [Fact]
    public async Task TheMenuRoutesToTheEditorItSitsOnSoSelectAllActuallyRuns()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            ProseViewModel viewModel = await OpenedAsync(fixture, "入秋第一夜，二十二点四十。");

            ProsePage page = new(viewModel);

            Window window = new()
            {
                Width = 700,
                Height = 900,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = page
            };

            try
            {
                window.Show();
                window.UpdateLayout();

                TextBox body = (TextBox)page.FindName("Body");

                body.ContextMenu!.PlacementTarget = body;
                body.ContextMenu.IsOpen = true;
                window.UpdateLayout();

                MenuItem all = body.ContextMenu.Items
                    .OfType<MenuItem>()
                    .Single(item => item.Command == ApplicationCommands.SelectAll);

                Assert.Same(body, all.CommandTarget);

                body.Focus();

                Assert.True(
                    ApplicationCommands.SelectAll.CanExecute(null, body),
                    "全选在正文上执行不了，菜单点下去会是个死项");

                ApplicationCommands.SelectAll.Execute(null, body);
                window.UpdateLayout();

                Assert.Equal(body.Text.Length, body.SelectionLength);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static async Task<(string WorkId, string ChapterId)> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        return (work.Id, chapter.Id);
    }

    private static async Task<ProseViewModel> OpenedAsync(WorksFixture fixture, string body)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        await fixture.Manuscript.TryWriteAsync(work.Id, chapter.Id, body, Token);

        ProseViewModel viewModel = new(
            fixture.Manuscript,
            fixture.Storage,
            fixture.Scope,
            fixture.Clock,
            new RecordingLogger<ProseViewModel>());

        await viewModel.OpenAsync(work.Id, chapter.Id, chapter.Title, Token);

        return viewModel;
    }
}
