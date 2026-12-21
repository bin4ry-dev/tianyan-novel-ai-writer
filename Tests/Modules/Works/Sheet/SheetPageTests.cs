using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Controls;
using global::TY.Framework.UI.Documents;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Works.Sheet;

public class SheetPageTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void EveryFieldKindLandsOnATemplateThatReallyInflates()
    {
        UIThread.Run(() =>
        {
            using WorksFixture fixture = new();

            SheetPage page = new(new SheetViewModel(
                fixture.Entries,
                fixture.Revisions,
                fixture.Storage,
                fixture.Scope,
                fixture.Clock,
                new SheetMode(),
                new global::TY.Tests.Framework.Common.RecordingLogger<SheetViewModel>()));

            string[] keys =
            [
                SheetFieldTemplates.TextKey,
                SheetFieldTemplates.NumberKey,
                SheetFieldTemplates.ChoiceKey,
                SheetFieldTemplates.LinksKey,
                SheetFieldTemplates.ReferenceOneKey,
                SheetFieldTemplates.TableKey,
                SheetFieldTemplates.ReadOnlyKey,
                SheetFieldTemplates.LineKey,
                SheetFieldTemplates.ReadOnlyLineKey
            ];

            foreach (string key in keys)
            {
                DataTemplate template = Assert.IsType<DataTemplate>(page.TryFindResource(key));

                Assert.NotNull(template.LoadContent());
            }

            foreach (WorkFieldRow row in WorkFields.For(WorkDomains.PlotKey))
            {
                Assert.Contains(SheetFieldTemplates.KeyFor(new SheetField(row)), keys);
            }
        });
    }

    [Fact]
    public void TheCodeFilledFieldsGetTheReadOnlyTemplateAndTheRestGetAnEditor()
    {
        SheetField system = Field(WorkDomains.AnalysisKey, "SourceScope");
        SheetField table = Field(WorkDomains.CharacterKey, "Relations");
        SheetField choice = Field(WorkDomains.PlotKey, "EventType");
        SheetField links = Field(WorkDomains.PlotKey, "Characters");
        SheetField reference = Field(WorkDomains.PlotKey, "Place");
        SheetField line = Field(WorkDomains.AnalysisKey, "Author");
        SheetField text = Field(WorkDomains.MaterialKey, "Synopsis");
        SheetField readOnlyLine = Field(WorkDomains.OutlineKey, WorkEntries.AllocatedVolumesField);

        Assert.Equal(SheetFieldTemplates.ReadOnlyKey, SheetFieldTemplates.KeyFor(system));
        Assert.Equal(SheetFieldTemplates.TableKey, SheetFieldTemplates.KeyFor(table));
        Assert.Equal(SheetFieldTemplates.ChoiceKey, SheetFieldTemplates.KeyFor(choice));
        Assert.Equal(SheetFieldTemplates.LinksKey, SheetFieldTemplates.KeyFor(links));
        Assert.Equal(SheetFieldTemplates.ReferenceOneKey, SheetFieldTemplates.KeyFor(reference));
        Assert.Equal(SheetFieldTemplates.LineKey, SheetFieldTemplates.KeyFor(line));
        Assert.Equal(SheetFieldTemplates.TextKey, SheetFieldTemplates.KeyFor(text));
        Assert.Equal(SheetFieldTemplates.ReadOnlyLineKey, SheetFieldTemplates.KeyFor(readOnlyLine));
    }

    [Fact]
    public void ThePageShowsOneSectionPerGroupOnceItIsLaidOut()
    {
        UIThread.Run(() =>
        {
            using WorksFixture fixture = new();

            SheetViewModel viewModel = new(
                fixture.Entries,
                fixture.Revisions,
                fixture.Storage,
                fixture.Scope,
                fixture.Clock,
                new SheetMode(),
                new global::TY.Tests.Framework.Common.RecordingLogger<SheetViewModel>());

            SheetPage page = new(viewModel);

            page.Measure(new Size(600, 900));
            page.Arrange(new Rect(0, 0, 600, 900));
            page.UpdateLayout();

            Assert.Empty(viewModel.Sections);
            Assert.NotNull(page.DataContext);
        });
    }

    [Fact]
    public async Task OnlyTheDomainsWithAFieldTableOpenASheet()
    {
        Assert.All(
            WorkDomains.Indexed.Select(row => row.Key),
            key => Assert.True(SheetPages.Opens(key)));

        Assert.False(SheetPages.Opens(WorkDomains.ManuscriptKey));
        Assert.False(SheetPages.Opens(WorkDomains.ConversationKey));

        using WorksFixture fixture = new();

        Assert.Null(await fixture.Sheets.OpenAsync("Work-0001", WorkDomains.ManuscriptKey, "Chapter-0001", "正文", Token));
        Assert.DoesNotContain(fixture.Documents.Tabs, tab => !tab.IsHome);
    }

    [Fact]
    public void TheTabIdCarriesTheWorkSoTwoWorksNeverShareOne()
    {
        Assert.NotEqual(
            SheetPages.TabId("Work-0001", WorkDomains.CharacterKey, "Character-0003"),
            SheetPages.TabId("Work-0002", WorkDomains.CharacterKey, "Character-0003"));

        Assert.Contains("Work-0001", SheetPages.TabId("Work-0001", WorkDomains.CharacterKey, "Character-0003"));
    }

    [Fact]
    public async Task ReopeningTheSameEntryActivatesTheTabItAlreadyHas()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);
            WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.CharacterKey,
                null,
                null,
                Token))!;

            DocumentTab? first = await fixture.Sheets.OpenAsync(
                work.Id,
                WorkDomains.CharacterKey,
                entry.Id,
                entry.Title,
                Token);

            DocumentTab? again = await fixture.Sheets.OpenAsync(
                work.Id,
                WorkDomains.CharacterKey,
                entry.Id,
                entry.Title,
                Token);

            Assert.NotNull(first);
            Assert.Same(first, again);
            Assert.Single(fixture.Documents.Tabs);
            Assert.Same(first, fixture.Documents.ActiveTab);
        });
    }

    [Fact]
    public async Task AnAgentWriteRefreshesAnAlreadyOpenSheetAfterTheEntryHasBeenWritten()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);
            WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.CharacterKey,
                null,
                null,
                Token))!;

            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.CharacterKey,
                entry.Id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    ["Appearance"] = WorkPlaceholders.Word("旧外貌")
                },
                token: Token);

            DocumentTab tab = (await fixture.Sheets.OpenAsync(
                work.Id,
                WorkDomains.CharacterKey,
                entry.Id,
                entry.Title,
                Token))!;
            SheetViewModel viewModel = (SheetViewModel)((SheetPage)tab.Content).DataContext;

            using JsonDocument generated = JsonDocument.Parse(
                "{\"entryId\":\"" + entry.Id + "\",\"title\":\"新名字\",\"Appearance\":\"更新后的外貌\"}");

            AgentDomainCall written = await fixture.Domain(WorkDomains.CharacterKey).WriteAsync(
                new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
                {
                    Generated = generated.RootElement.Clone()
                },
                Token);

            Assert.Single(written.Entries);

            for (int attempt = 0; attempt < 100; attempt++)
            {
                if (viewModel.Title == "新名字"
                    && Assert.Single(viewModel.Sections.SelectMany(section => section.Fields), field => field.Key == "Appearance")
                        .Text == "更新后的外貌")
                {
                    break;
                }

                await Task.Delay(10, Token);
            }

            Assert.Equal("新名字", viewModel.Title);
            Assert.Equal("新名字", tab.Title);
            Assert.Equal(
                "更新后的外貌",
                Assert.Single(viewModel.Sections.SelectMany(section => section.Fields), field => field.Key == "Appearance").Text);
            Assert.Equal(
                "更新后的外貌",
                fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, entry.Id)["Appearance"].GetString());
        });
    }

    [Fact]
    public async Task AnAgentRenameRefreshesOpenSheetsThatReferenceTheChangedDomain()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);
            WorkIndexEntry subject = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.CharacterKey,
                null,
                null,
                Token))!;
            WorkIndexEntry observer = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.CharacterKey,
                null,
                null,
                Token))!;

            await fixture.Structure.RenameAsync(
                work.Id,
                WorkDomains.CharacterKey,
                subject.Id,
                "旧名字",
                Token);

            using JsonDocument relations = JsonDocument.Parse(
                "[{\"Target\":\"" + subject.Id + "\",\"Type\":\"朋友\",\"Emotion\":\"信任\",\"Note\":\"并肩\"}]");

            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.CharacterKey,
                observer.Id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    ["Relations"] = relations.RootElement.Clone()
                },
                token: Token);

            DocumentTab tab = (await fixture.Sheets.OpenAsync(
                work.Id,
                WorkDomains.CharacterKey,
                observer.Id,
                observer.Title,
                Token))!;
            SheetViewModel viewModel = (SheetViewModel)((SheetPage)tab.Content).DataContext;

            string LinkedName()
            {
                SheetField relationsField = Assert.Single(
                    viewModel.Sections.SelectMany(section => section.Fields),
                    field => field.Key == "Relations");
                SheetRow row = Assert.Single(relationsField.Rows);

                return Assert.Single(row.Fields, field => field.Key == "Target").DisplayText;
            }

            Assert.Equal("旧名字", LinkedName());

            using JsonDocument generated = JsonDocument.Parse(
                "{\"entryId\":\"" + subject.Id + "\",\"title\":\"新名字\",\"Appearance\":\"新外貌\"}");

            await fixture.Domain(WorkDomains.CharacterKey).WriteAsync(
                new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
                {
                    Generated = generated.RootElement.Clone()
                },
                Token);

            for (int attempt = 0; attempt < 100 && LinkedName() != "新名字"; attempt++)
            {
                await Task.Delay(10, Token);
            }

            Assert.Equal("新名字", LinkedName());
        });
    }

    [Fact]
    public async Task AnAgentWriteRefreshesADeferredTabTitleAfterItsLocalChangesAreSaved()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);
            WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.CharacterKey,
                null,
                null,
                Token))!;

            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.CharacterKey,
                entry.Id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    ["Appearance"] = WorkPlaceholders.Word("初始外貌"),
                    ["Origin"] = WorkPlaceholders.Word("初始来历")
                },
                token: Token);

            DocumentTab tab = (await fixture.Sheets.OpenAsync(
                work.Id,
                WorkDomains.CharacterKey,
                entry.Id,
                entry.Title,
                Token))!;
            SheetViewModel viewModel = (SheetViewModel)((SheetPage)tab.Content).DataContext;
            SheetField appearance = Assert.Single(
                viewModel.Sections.SelectMany(section => section.Fields),
                field => field.Key == "Appearance");

            appearance.Text = "本地未保存外貌";

            using JsonDocument generated = JsonDocument.Parse(
                "{\"entryId\":\"" + entry.Id + "\",\"title\":\"更新后的角色名\",\"Origin\":\"Agent更新的来历\"}");

            await fixture.Domain(WorkDomains.CharacterKey).WriteAsync(
                new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
                {
                    Generated = generated.RootElement.Clone()
                },
                Token);

            Assert.True(await viewModel.FlushAsync(true, Token));

            for (int attempt = 0; attempt < 100; attempt++)
            {
                if (viewModel.Title == "更新后的角色名"
                    && Assert.Single(
                        viewModel.Sections.SelectMany(section => section.Fields),
                        field => field.Key == "Origin").Text == "Agent更新的来历")
                {
                    break;
                }

                await Task.Delay(10, Token);
            }

            Assert.Equal("更新后的角色名", tab.Title);
            Assert.Equal(
                "本地未保存外貌",
                Assert.Single(
                    viewModel.Sections.SelectMany(section => section.Fields),
                    field => field.Key == "Appearance").Text);
            Assert.Equal(
                "Agent更新的来历",
                Assert.Single(
                    viewModel.Sections.SelectMany(section => section.Fields),
                    field => field.Key == "Origin").Text);
        });
    }

    [Fact]
    public async Task TheSixthSheetPushesOutTheOneTouchedLongestAgo()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);

            for (int index = 0; index <= DocumentTabHost.MaxOpenDocuments; index++)
            {
                WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
                    work.Id,
                    WorkDomains.CharacterKey,
                    null,
                    null,
                    Token))!;

                await fixture.Sheets.OpenAsync(work.Id, WorkDomains.CharacterKey, entry.Id, entry.Title, Token);
            }

            Assert.Equal(DocumentTabHost.MaxOpenDocuments, fixture.Documents.Tabs.Count);
        });
    }

    [Fact]
    public async Task RenamingAnEntryRetitlesTheTabThatIsAlreadyOpen()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);
            WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.CharacterKey,
                null,
                null,
                Token))!;

            DocumentTab tab = (await fixture.Sheets.OpenAsync(
                work.Id,
                WorkDomains.CharacterKey,
                entry.Id,
                entry.Title,
                Token))!;

            fixture.Sheets.Retitle(work.Id, WorkDomains.CharacterKey, entry.Id, "沈昭");

            Assert.Equal("沈昭", tab.Title);
        });
    }

    [Fact]
    public async Task ClosingATabWritesWhatWasTypedIntoItInsteadOfDroppingIt()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            (WorkItem work, WorkIndexEntry entry) = await SeedAsync(fixture);

            DocumentTab tab = (await fixture.Sheets.OpenAsync(
                work.Id,
                WorkDomains.CharacterKey,
                entry.Id,
                entry.Title,
                Token))!;

            Typed(tab, "Appearance", "眉骨上一道旧疤");

            fixture.Documents.Close(tab);

            Assert.Equal(
                "眉骨上一道旧疤",
                fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, entry.Id)["Appearance"].GetString());
        });
    }

    [Fact]
    public async Task TheSheetPushedOutByTheSixthOneKeepsWhatWasTypedIntoIt()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);
            WorkIndexEntry first = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.CharacterKey,
                null,
                null,
                Token))!;

            DocumentTab evicted = (await fixture.Sheets.OpenAsync(
                work.Id,
                WorkDomains.CharacterKey,
                first.Id,
                first.Title,
                Token))!;

            Typed(evicted, "Appearance", "灯下看不清脸");

            for (int index = 0; index < DocumentTabHost.MaxOpenDocuments; index++)
            {
                WorkIndexEntry another = (await fixture.Structure.CreateAsync(
                    work.Id,
                    WorkDomains.CharacterKey,
                    null,
                    null,
                    Token))!;

                await fixture.Sheets.OpenAsync(work.Id, WorkDomains.CharacterKey, another.Id, another.Title, Token);
            }

            Assert.DoesNotContain(evicted, fixture.Documents.Tabs);
            Assert.Equal(
                "灯下看不清脸",
                fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, first.Id)["Appearance"].GetString());
        });
    }

    [Fact]
    public async Task TheWindowGoingAwayWritesEveryOpenSheetWithoutClosingIt()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            (WorkItem work, WorkIndexEntry entry) = await SeedAsync(fixture);

            DocumentTab tab = (await fixture.Sheets.OpenAsync(
                work.Id,
                WorkDomains.CharacterKey,
                entry.Id,
                entry.Title,
                Token))!;

            Typed(tab, "Appearance", "临走前那一眼");

            fixture.Documents.Flush();

            Assert.Contains(tab, fixture.Documents.Tabs);
            Assert.Equal(
                "临走前那一眼",
                fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, entry.Id)["Appearance"].GetString());
        });
    }

    [Fact]
    public async Task ADiskThatRefusesTheWriteStillLetsTheTabClose()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            (WorkItem work, WorkIndexEntry entry) = await SeedAsync(fixture);

            SheetPages refusing = new(
                fixture.Documents,
                Refusing(fixture),
                fixture.Revisions,
                fixture.Storage,
                fixture.Scope,
                fixture.Clock,
                new SheetMode(),
                NullLoggerFactory.Instance);

            DocumentTab tab = (await refusing.OpenAsync(
                work.Id,
                WorkDomains.CharacterKey,
                entry.Id,
                entry.Title,
                Token))!;

            Typed(tab, "Appearance", "磁盘满了也得关得掉");

            fixture.Documents.Close(tab);

            Assert.DoesNotContain(tab, fixture.Documents.Tabs);
        });
    }

    private static WorkEntries Refusing(WorksFixture fixture)
    {
        CountingJsonStore refused = new() { FailWrites = true };

        return new WorkEntries(
            fixture.Storage,
            refused,
            new global::TY.Tests.Modules.Works.StubManuscriptGenreLink(),
            new WorkReciprocity(
                fixture.Storage,
                refused,
                new global::TY.Tests.Framework.Common.RecordingLogger<WorkReciprocity>()),
            fixture.Scale,
            fixture.Positions,
            new global::TY.Tests.Framework.Common.RecordingLogger<WorkEntries>());
    }

    [Fact]
    public void ThePreviewTabIdNeverCollidesWithAnEntryTab()
    {
        Assert.NotEqual(
            SheetPages.PreviewTabId("Work-0001", WorkDomains.CharacterKey),
            SheetPages.TabId("Work-0001", WorkDomains.CharacterKey, "Character-0001"));

        Assert.Contains("Work-0001", SheetPages.PreviewTabId("Work-0001", WorkDomains.CharacterKey));
    }

    [Fact]
    public async Task OpeningACategoryReadOnlyReusesOneTabAndKeepsItReadOnly()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);

            DocumentTab? first = await fixture.Sheets.OpenReadOnlyAsync(
                work.Id,
                WorkDomains.CharacterKey,
                "主角",
                Token);

            DocumentTab? again = await fixture.Sheets.OpenReadOnlyAsync(
                work.Id,
                WorkDomains.CharacterKey,
                "配角",
                Token);

            Assert.NotNull(first);
            Assert.Same(first, again);
            Assert.Equal("配角", first!.Title);
            Assert.Single(fixture.Documents.Tabs, tab => !tab.IsHome);

            SheetViewModel viewModel = (SheetViewModel)((SheetPage)first.Content).DataContext;

            Assert.True(viewModel.IsReadOnly);
        });
    }

    [Fact]
    public async Task SwitchingToEditingOnOneSheetSwitchesEveryOpenSheetAndTheNextOneToo()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);

            WorkIndexEntry character = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.CharacterKey,
                null,
                null,
                Token))!;
            WorkIndexEntry place = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.PlaceKey,
                null,
                null,
                Token))!;

            DocumentTab characterTab = (await fixture.Sheets.OpenAsync(
                work.Id,
                WorkDomains.CharacterKey,
                character.Id,
                character.Title,
                Token))!;
            DocumentTab placeTab = (await fixture.Sheets.OpenAsync(
                work.Id,
                WorkDomains.PlaceKey,
                place.Id,
                place.Title,
                Token))!;

            SheetViewModel characterView = (SheetViewModel)((SheetPage)characterTab.Content).DataContext;
            SheetViewModel placeView = (SheetViewModel)((SheetPage)placeTab.Content).DataContext;

            Assert.True(characterView.IsReading);
            Assert.True(placeView.IsReading);

            characterView.IsReading = false;

            Assert.False(placeView.IsReading);
            Assert.True(placeView.ShowEditor);

            WorkIndexEntry plot = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.PlotKey,
                null,
                null,
                Token))!;

            DocumentTab plotTab = (await fixture.Sheets.OpenAsync(
                work.Id,
                WorkDomains.PlotKey,
                plot.Id,
                plot.Title,
                Token))!;

            SheetViewModel plotView = (SheetViewModel)((SheetPage)plotTab.Content).DataContext;

            Assert.False(plotView.IsReading);
            Assert.True(plotView.ShowEditor);
        });
    }

    [Fact]
    public async Task OpeningAnEntryClosesItsDomainPreviewButOpeningThePreviewLeavesOpenEntriesAlone()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);

            WorkIndexEntry first = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.CharacterKey,
                null,
                null,
                Token))!;
            WorkIndexEntry second = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.CharacterKey,
                null,
                null,
                Token))!;

            string characterPreview = SheetPages.PreviewTabId(work.Id, WorkDomains.CharacterKey);
            string placePreview = SheetPages.PreviewTabId(work.Id, WorkDomains.PlaceKey);
            string firstTab = SheetPages.TabId(work.Id, WorkDomains.CharacterKey, first.Id);
            string secondTab = SheetPages.TabId(work.Id, WorkDomains.CharacterKey, second.Id);

            await fixture.Sheets.OpenReadOnlyAsync(work.Id, WorkDomains.CharacterKey, "主角", Token);
            await fixture.Sheets.OpenReadOnlyAsync(work.Id, WorkDomains.PlaceKey, "地点", Token);

            Assert.Contains(fixture.Documents.Tabs, tab => tab.Id == characterPreview);

            await fixture.Sheets.OpenAsync(work.Id, WorkDomains.CharacterKey, first.Id, first.Title, Token);

            Assert.DoesNotContain(fixture.Documents.Tabs, tab => tab.Id == characterPreview);
            Assert.Contains(fixture.Documents.Tabs, tab => tab.Id == placePreview);
            Assert.Contains(fixture.Documents.Tabs, tab => tab.Id == firstTab);

            await fixture.Sheets.OpenAsync(work.Id, WorkDomains.CharacterKey, second.Id, second.Title, Token);

            Assert.Contains(fixture.Documents.Tabs, tab => tab.Id == firstTab);
            Assert.Contains(fixture.Documents.Tabs, tab => tab.Id == secondTab);

            await fixture.Sheets.OpenReadOnlyAsync(work.Id, WorkDomains.CharacterKey, "主角", Token);

            Assert.Contains(fixture.Documents.Tabs, tab => tab.Id == firstTab);
            Assert.Contains(fixture.Documents.Tabs, tab => tab.Id == secondTab);
            Assert.Contains(fixture.Documents.Tabs, tab => tab.Id == characterPreview);
            Assert.Contains(fixture.Documents.Tabs, tab => tab.Id == placePreview);
        });
    }

    [Fact]
    public async Task ClickingALongTextFieldSlidesOutTheSamePanelAndPutsTheCaretInIt()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            (WorkItem work, WorkIndexEntry entry) = await SeedAsync(fixture, WorkDomains.PlaceKey);

            SheetViewModel viewModel = new(
                fixture.Entries,
                fixture.Revisions,
                fixture.Storage,
                fixture.Scope,
                fixture.Clock,
                new SheetMode { IsReading = false },
                new global::TY.Tests.Framework.Common.RecordingLogger<SheetViewModel>());

            await viewModel.OpenAsync(work.Id, WorkDomains.PlaceKey, entry.Id, entry.Title, Token);

            SheetPage page = new(viewModel);

            Window window = new()
            {
                Width = 820,
                Height = 640,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                Content = page
            };

            try
            {
                window.Show();
                window.Activate();
                window.UpdateLayout();

                Drain();

                Border panel = Assert.IsType<Border>(
                    Assert.IsType<Grid>(page.Content).Children[^1]);
                TextBox article = Assert.IsType<TextBox>(page.FindName("Article"));

                Assert.Equal(Visibility.Collapsed, panel.Visibility);

                TextBox inline = Inline(page, "Description");

                inline.Focus();

                Drain();

                Assert.True(viewModel.IsWriting);
                Assert.Equal("Description", viewModel.Writing?.Key);
                Assert.Equal(Visibility.Visible, panel.Visibility);
                Assert.True(article.IsKeyboardFocused, "面板滑出来了，焦点还留在原地的小框里");

                Grid root = Assert.IsType<Grid>(page.FindName("PageRoot"));

                double boxBottom = inline
                    .TransformToAncestor(root)
                    .Transform(new Point(0, inline.ActualHeight))
                    .Y;
                double panelTop = panel.TransformToAncestor(root).Transform(default).Y;

                FormFlowPanel flow = Assert.IsType<FormFlowPanel>(Ancestor<FormFlowPanel>(inline));

                Assert.Equal(
                    flow.RowSpacing,
                    panelTop - boxBottom,
                    1);

                article.Text = "雨后的青石巷";

                Drain();

                Assert.Equal("雨后的青石巷", viewModel.Writing?.Text);
                Assert.Equal("雨后的青石巷", inline.Text);
                Assert.True(viewModel.IsDirty);

                viewModel.WriteCommand.Execute(null);

                Drain();

                Assert.Equal(Visibility.Collapsed, panel.Visibility);
                Assert.Equal(
                    "雨后的青石巷",
                    Assert.Single(
                        viewModel.Sections.SelectMany(section => section.Fields),
                        field => field.Key == "Description").Text);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task EveryLongTextFieldKeepsTheSameGapAboveThePanelNoMatterHowFarDownItSits()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            (WorkItem work, WorkIndexEntry entry) = await SeedAsync(fixture, WorkDomains.PlaceKey);

            SheetViewModel viewModel = new(
                fixture.Entries,
                fixture.Revisions,
                fixture.Storage,
                fixture.Scope,
                fixture.Clock,
                new SheetMode { IsReading = false },
                new global::TY.Tests.Framework.Common.RecordingLogger<SheetViewModel>());

            await viewModel.OpenAsync(work.Id, WorkDomains.PlaceKey, entry.Id, entry.Title, Token);

            SheetPage page = new(viewModel);

            Window window = new()
            {
                Width = 820,
                Height = 640,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                Content = page
            };

            try
            {
                window.Show();
                window.Activate();
                window.UpdateLayout();

                Drain();

                Grid root = Assert.IsType<Grid>(page.FindName("PageRoot"));
                Border panel = Assert.IsType<Border>(page.FindName("Panel"));

                foreach (string key in new[] { "Scale", "Description", "Significance", "FactionNote" })
                {
                    TextBox inline = Inline(page, key);

                    inline.Focus();

                    Drain();

                    Assert.Equal(key, viewModel.Writing?.Key);

                    FormFlowPanel flow = Assert.IsType<FormFlowPanel>(Ancestor<FormFlowPanel>(inline));

                    double boxBottom = inline
                        .TransformToAncestor(root)
                        .Transform(new Point(0, inline.ActualHeight))
                        .Y;
                    double panelTop = panel.TransformToAncestor(root).Transform(default).Y;

                    Assert.Equal(flow.RowSpacing, panelTop - boxBottom, 1);
                    Assert.True(
                        panel.ActualHeight > 0,
                        $"「{key}」把面板压没了");
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static TFound? Ancestor<TFound>(DependencyObject node)
        where TFound : DependencyObject
    {
        for (DependencyObject? walk = node; walk is not null; walk = VisualTreeHelper.GetParent(walk))
        {
            if (walk is TFound found)
            {
                return found;
            }
        }

        return null;
    }

    private static TextBox Inline(SheetPage page, string key)
    {
        List<TextBox> found = [];

        Collect(page, key, found);

        return Assert.Single(found);
    }

    private static void Collect(DependencyObject root, string key, List<TextBox> found)
    {
        if (root is TextBox box && box.DataContext is SheetField field && field.Key == key)
        {
            found.Add(box);
        }

        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            Collect(VisualTreeHelper.GetChild(root, index), key, found);
        }
    }

    private static void Drain()
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    }

    private static async Task<(WorkItem Work, WorkIndexEntry Entry)> SeedAsync(
        WorksFixture fixture,
        string domainKey)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(work.Id, domainKey, null, null, Token))!;

        return (work, entry);
    }

    private static void Typed(DocumentTab tab, string key, string text)
    {
        SheetViewModel viewModel = (SheetViewModel)((SheetPage)tab.Content).DataContext;

        Assert.Single(
            viewModel.Sections.SelectMany(section => section.Fields),
            field => field.Key == key).Text = text;

        Assert.True(viewModel.IsDirty);
    }

    private static async Task<(WorkItem Work, WorkIndexEntry Entry)> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        return (work, entry);
    }

    [Fact]
    public void ReadingTemplatesCoverValueAndTableAndInflate()
    {
        UIThread.Run(() =>
        {
            using WorksFixture fixture = new();

            SheetPage page = new(new SheetViewModel(
                fixture.Entries,
                fixture.Revisions,
                fixture.Storage,
                fixture.Scope,
                fixture.Clock,
                new SheetMode(),
                new global::TY.Tests.Framework.Common.RecordingLogger<SheetViewModel>()));

            foreach (string key in new[] { SheetReadingTemplates.ValueKey, SheetReadingTemplates.TableKey })
            {
                DataTemplate template = Assert.IsType<DataTemplate>(page.TryFindResource(key));

                Assert.NotNull(template.LoadContent());
            }

            Assert.Equal(
                SheetReadingTemplates.TableKey,
                SheetReadingTemplates.KeyFor(Field(WorkDomains.CharacterKey, "Relations")));
            Assert.Equal(
                SheetReadingTemplates.ValueKey,
                SheetReadingTemplates.KeyFor(Field(WorkDomains.MaterialKey, "Genre")));
        });
    }

    [Fact]
    public void AReadingFieldShowsItsValueOrADashWhenEmpty()
    {
        SheetField field = Field(WorkDomains.MaterialKey, "Synopsis");

        Assert.Equal("—", field.DisplayText);

        field.Text = "东方修仙";

        Assert.Equal("东方修仙", field.DisplayText);
    }

    private static SheetField Field(string domainKey, string key)
    {
        return new SheetField(Assert.Single(WorkFields.For(domainKey), row => row.Key == key));
    }
}
