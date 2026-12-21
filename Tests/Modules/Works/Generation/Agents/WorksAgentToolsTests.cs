using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Assistant.Agents;
using global::TY.Tests.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksAgentToolsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void TheMainAgentEndsUpWithThirteenDomainToolsAndFourReadersWithPolishAmongThem()
    {
        using WorksFixture fixture = new();

        AgentDomains domains = Domains(fixture);
        AgentTools tools = new(domains, [], new WorkDirectives(fixture.Schemas), new WorkBrief(fixture.Sessions), NullLogger<AgentTools>.Instance);

        IList<AITool> built = tools.Main("Work-0001", new RecordingDomainHost(Runner("{}")), new DomainSink());

        Assert.Equal(18, built.Count);
        Assert.Equal(14, built.OfType<ApprovalRequiredAIFunction>().Count());

        Assert.Contains(ComposeFunction.ToolName, built.Select(tool => tool.Name));

        Assert.Contains(
            WorkDomains.PolishKey,
            built.OfType<ApprovalRequiredAIFunction>().Select(tool => tool.Name));

        Assert.Contains(
            WorkDomains.ManuscriptKey,
            built.OfType<ApprovalRequiredAIFunction>().Select(tool => tool.Name));

        Assert.Empty(domains.Faults);

        Assert.All(
            built.OfType<ApprovalRequiredAIFunction>(),
            tool => Assert.False(AgentTools.IsReadOnly(tool.Name)));

        Assert.True(AgentTools.IsReadOnly(GenerationTools.List));
        Assert.True(AgentTools.IsReadOnly(GenerationTools.Read));
        Assert.True(AgentTools.IsReadOnly(GenerationTools.Search));
        Assert.True(AgentTools.IsReadOnly(GenerationTools.Brief));
    }

    [Fact]
    public async Task ComposeRunsEveryPlannedStepInOneCallAndLandsThemAll()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        AgentDomains domains = Domains(fixture);

        int step = 0;

        RecordingDomainHost host = new((_, _, _, _) =>
        {
            step++;

            string title = step == 1 ? "叶重霄" : "苏未晚";

            string generated = Complete(
                WorkDomains.CharacterKey,
                "{ \"title\": \"" + title + "\", \"categoryKey\": \"Major\", \"Gender\": \"男\" }");

            using JsonDocument document = JsonDocument.Parse(generated);

            return ValueTask.FromResult<AgentDomainRun?>(
                new AgentDomainRun(document.RootElement.Clone(), 0, 0, 0));
        });

        ComposeFunction compose = new(
            work.Id,
            host,
            new DomainSink(),
            domains,
            new WorkDirectives(fixture.Schemas),
            NullLogger<AgentTools>.Instance);

        JsonElement steps = Parsed("""
            [
              { "domain": "Character", "arguments": { "query": "建主角", "Identity": "大师兄", "count": 1 } },
              { "domain": "Character", "arguments": { "query": "建女主", "Identity": "宗主", "count": 1 } }
            ]
            """);

        AIFunctionArguments arguments = new() { ["steps"] = steps };

        object? result = await compose.InvokeAsync(arguments, Token);

        IReadOnlyList<AgentDomainOutcome> outcomes =
            Assert.IsType<List<AgentDomainOutcome>>(result);

        Assert.Equal(2, outcomes.Count);

        IReadOnlyList<WorkIndexEntry> rows = fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey);

        Assert.Equal(2, rows.Count);
        Assert.Equal(["叶重霄", "苏未晚"], rows.Select(row => row.Title));
    }

    [Fact]
    public async Task ComposeStopsAndReportsBackWhenAStepNamesADomainThatCannotRun()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        AgentDomains domains = Domains(fixture);

        ComposeFunction compose = new(
            work.Id,
            new RecordingDomainHost(Runner("{}")),
            new DomainSink(),
            domains,
            new WorkDirectives(fixture.Schemas),
            NullLogger<AgentTools>.Instance);

        JsonElement steps = Parsed("""
            [
              { "domain": "Polish", "arguments": { "query": "润色" } }
            ]
            """);

        AIFunctionArguments arguments = new() { ["steps"] = steps };

        object? result = await compose.InvokeAsync(arguments, Token);

        Assert.IsType<string>(result);
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));
    }

    [Fact]
    public void TheReaderToolsOfferEveryDomainTheMainAgentCanActuallyCall()
    {
        using WorksFixture fixture = new();

        AgentDomains domains = Domains(fixture);
        AgentTools tools = new(domains, [], new WorkDirectives(fixture.Schemas), new WorkBrief(fixture.Sessions), NullLogger<AgentTools>.Instance);

        foreach (AITool reader in tools.Readers("Work-0001"))
        {
            AIFunction function = Assert.IsAssignableFrom<AIFunction>(reader);

            if (function.Name == GenerationTools.Brief)
            {
                Assert.False(
                    function.JsonSchema.GetProperty("properties").TryGetProperty(AgentTools.DomainArgument, out _));

                continue;
            }

            string[] offered =
            [
                .. function.JsonSchema
                    .GetProperty("properties")
                    .GetProperty(AgentTools.DomainArgument)
                    .GetProperty("enum")
                    .EnumerateArray()
                    .Select(value => value.GetString() ?? string.Empty)
            ];

            if (function.Name == GenerationTools.Search)
            {
                Assert.DoesNotContain(WorkDomains.ManuscriptKey, offered);
                Assert.Equal([.. WorkEntityProjection.Domains], offered);

                continue;
            }

            Assert.Contains(WorkDomains.PolishKey, offered);
            Assert.Contains(WorkDomains.ManuscriptKey, offered);
            Assert.Equal(WorkAgentDomains.Keys.Count, offered.Length);
        }
    }

    [Fact]
    public async Task AGeneratedCharacterGetsARealNameAndLandsInItsCategorySlot()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        const string generated = """
            {
              "title": "叶重霄",
              "categoryKey": "Protagonist",
              "Gender": "男",
              "Personality": "外冷内热",
              "Relations": [{ "Target": "Character-0002", "Type": "师兄弟", "Emotion": "亦敌亦友", "Note": "同门" }]
            }
            """;

        object? result = await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            generated,
            (WorkArguments.Query, "生成一个反派法师，跟主角是师兄弟"),
            ("Identity", "御剑宗大师兄"));

        AgentEntryRef written = Assert.Single(Written(result));

        Assert.Equal(WorkDomains.CharacterKey, written.DomainKey);
        Assert.Equal("叶重霄", written.Title);

        WorkIndexEntry row = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));

        Assert.Equal("叶重霄", row.Title);
        Assert.Equal("Protagonist", row.CategoryKey);
        Assert.NotNull(WorkCategories.Find(WorkDomains.CharacterKey, row.CategoryKey));
        Assert.NotEqual(WorkCategories.UnassignedKey, row.CategoryKey);
    }

    [Fact]
    public async Task WritingACharacterThroughTheAgentIndexesItForVectorSearch()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        const string generated = """
            {
              "title": "叶重霄",
              "categoryKey": "Protagonist",
              "Personality": "外冷内热，一心复仇",
              "Identity": "御剑宗大师兄"
            }
            """;

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            generated,
            (WorkArguments.Query, "生成一个主角"),
            ("Identity", "御剑宗大师兄"));

        WorkIndexEntry row = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));

        Assert.Equal(1, fixture.EntityVectors.Count(work.Id));

        float[] query = fixture.Embeddings.Encode("御剑宗复仇");

        WorkEntityHit top = Assert.Single(
            fixture.EntityVectors.Search(work.Id, WorkDomains.CharacterKey, query, 1));

        Assert.Equal(row.Id, top.Entry);
    }

    [Fact]
    public async Task TheSearchToolReturnsEntriesRankedByRelevance()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        string swordsman = await SearchableCharacterAsync(
            fixture,
            work.Id,
            "沈青山",
            "剑宗弃徒",
            "外冷内热，一心复仇夺回师门");

        await SearchableCharacterAsync(fixture, work.Id, "周半城", "行商富贾", "圆滑世故，逐利而行");

        AgentDomains domains = Domains(fixture);
        SearchFunction search = new(domains, new WorkDirectives(fixture.Schemas), work.Id);

        object? result = await search.InvokeAsync(
            new AIFunctionArguments
            {
                [AgentTools.DomainArgument] = WorkDomains.CharacterKey,
                [AgentTools.QueryArgument] = "剑宗弃徒一心复仇夺回师门"
            },
            Token);

        IReadOnlyList<AgentEntryRef> hits = Assert.IsAssignableFrom<IReadOnlyList<AgentEntryRef>>(result);

        Assert.Equal(swordsman, hits[0].EntryId);
        Assert.True(AgentTools.IsReadOnly(GenerationTools.Search));
    }

    [Fact]
    public async Task 语义检索未配置时准确说明不可用而不是没有匹配条目()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        fixture.Embeddings.Stamp = WorkEmbeddingStamp.None;
        int before = fixture.Embeddings.Calls;
        SearchFunction search = new(Domains(fixture), new WorkDirectives(fixture.Schemas), work.Id);
        GenerationDiagnostic diagnostic = Assert.IsType<GenerationDiagnostic>(await search.InvokeAsync(
            new AIFunctionArguments
            {
                [AgentTools.DomainArgument] = WorkDomains.CharacterKey,
                [AgentTools.QueryArgument] = "任何角色"
            },
            Token));
        Assert.Equal(GenerationCause.SearchUnavailable, diagnostic.Cause);
        Assert.Equal(WorkFeedback.SearchModelUnavailable, diagnostic.Detail);
        Assert.Equal(before, fixture.Embeddings.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 查询向量空返与正常检索空结果分别反馈(bool emptyEncoding)
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        fixture.Embeddings.Empty = emptyEncoding;
        SearchFunction search = new(Domains(fixture), new WorkDirectives(fixture.Schemas), work.Id);
        GenerationDiagnostic diagnostic = Assert.IsType<GenerationDiagnostic>(await search.InvokeAsync(
            new AIFunctionArguments
            {
                [AgentTools.DomainArgument] = WorkDomains.CharacterKey,
                [AgentTools.QueryArgument] = "任何角色"
            },
            Token));
        Assert.Equal(emptyEncoding ? GenerationCause.SearchUnavailable : GenerationCause.NoResult, diagnostic.Cause);
        Assert.Equal(emptyEncoding ? WorkFeedback.SearchEncodingUnavailable : string.Empty, diagnostic.Detail);
    }

    [Fact]
    public async Task TheBriefToolHandsTheAuthorsOwnWordsToTheSubAgent()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        ConversationRow convo = await fixture.Sessions.CreateAsync(work.Id, "主对话", "openai", "gpt", Token);

        ConversationRecord record = new();
        record.Notes.Add(new ConversationNote { Kind = ConversationNoteKinds.User, Body = "主角改成女性" });

        await fixture.Sessions.SaveTranscriptAsync(work.Id, convo.Id, record, null, Token);

        BriefFunction brief = new(new WorkBrief(fixture.Sessions), new WorkDirectives(fixture.Schemas), work.Id);

        object? result = await brief.InvokeAsync(new AIFunctionArguments(), Token);

        IReadOnlyList<string> said = Assert.IsAssignableFrom<IReadOnlyList<string>>(result);

        Assert.Contains("主角改成女性", said);
    }

    [Fact]
    public async Task AReferenceWrittenByNameIsStoredAsTheCanonicalId()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkIndexEntry mentor = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭")!;

        const string generated = """
            {
              "title": "沈砚",
              "categoryKey": "Major",
              "Personality": "沉稳克制",
              "Relations": [{ "Target": "林昭", "Type": "师父", "Emotion": "敬重", "Note": "授业恩师" }]
            }
            """;

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            generated,
            (WorkArguments.Query, "写一个弟子"),
            ("Identity", "青云门弟子"));

        WorkIndexEntry stored = fixture.Storage
            .Entries(work.Id, WorkDomains.CharacterKey)
            .Single(entry => entry.Title == "沈砚");

        IReadOnlyDictionary<string, JsonElement> fields = await fixture.Entries.ReadAsync(
            work.Id,
            WorkDomains.CharacterKey,
            stored.Id,
            Token);

        string target = fields["Relations"][0].GetProperty("Target").GetString()!;

        Assert.Equal(mentor.Id, target);
    }

    [Fact]
    public async Task RegeneratingAnUpstreamMarksItsDownstreamForReview()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        string characterCategory = WorkCategories.Fixed(WorkDomains.CharacterKey)[0].Key;
        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            characterCategory,
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            character.Id,
            new Dictionary<string, JsonElement>(System.StringComparer.Ordinal)
            {
                ["Personality"] = WorkPlaceholders.Word("外冷内热")
            },
            "林昭",
            characterCategory,
            Token);

        string factionCategory = WorkCategories.Fixed(WorkDomains.FactionKey)[0].Key;
        WorkIndexEntry faction = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.FactionKey,
            null,
            factionCategory,
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.FactionKey,
            faction.Id,
            new Dictionary<string, JsonElement>(System.StringComparer.Ordinal)
            {
                ["Leader"] = WorkPlaceholders.Word(character.Id)
            },
            "黑风寨",
            factionCategory,
            Token);

        string generated = "{\"title\":\"林昭\",\"categoryKey\":\"" + characterCategory
            + "\",\"Personality\":\"改写后的性格\",\"Relations\":[]}";

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            generated,
            (WorkArguments.Query, "改写林昭"),
            ("Identity", "门主"),
            (WorkArguments.Entry, character.Id));

        Assert.True(fixture.Storage.Entries(work.Id, WorkDomains.FactionKey).Single().Shaky);
        Assert.Contains(fixture.Revisions.Pending(work.Id), stale => stale.EntryId == faction.Id);
    }

    private static async Task<string> SearchableCharacterAsync(
        WorksFixture fixture,
        string workId,
        string title,
        string identity,
        string personality)
    {
        string category = WorkCategories.Fixed(WorkDomains.CharacterKey)[0].Key;

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.CharacterKey,
            null,
            category,
            Token))!;

        Dictionary<string, JsonElement> fields = new(System.StringComparer.Ordinal)
        {
            ["Identity"] = WorkPlaceholders.Word(identity),
            ["Personality"] = WorkPlaceholders.Word(personality)
        };

        await fixture.Entries.WriteAsync(workId, WorkDomains.CharacterKey, entry.Id, fields, title, category, Token);
        await fixture.EntityVectors.IndexAsync(workId, WorkDomains.CharacterKey, entry.Id, Token);

        return entry.Id;
    }

    [Fact]
    public async Task WhatTheDomainWroteComesBackThroughTheReaderTool()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            "{ \"title\": \"叶重霄\", \"categoryKey\": \"Major\", \"Personality\": \"外冷内热\" }",
            (WorkArguments.Query, "生成一个角色"),
            ("Identity", "大师兄"));

        WorkIndexEntry row = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));

        AgentDomains domains = Domains(fixture);
        ReaderFunction reader = new(
            domains,
            new WorkDirectives(fixture.Schemas),
            work.Id,
            GenerationTools.Read,
            true);

        object? read = await reader.InvokeAsync(
            new AIFunctionArguments
            {
                [AgentTools.DomainArgument] = WorkDomains.CharacterKey,
                [AgentTools.EntryArgument] = row.Id
            },
            Token);

        JsonElement fields = Assert.IsType<JsonElement>(read);

        Assert.Equal("外冷内热", fields.GetProperty("Personality").GetString());
        Assert.False(fields.TryGetProperty(WorkArguments.Title, out _));
        Assert.False(fields.TryGetProperty(WorkArguments.Category, out _));
    }

    [Fact]
    public async Task AMissingRequiredFieldLeavesTheProjectsFolderUntouched()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        string[] before = Files(fixture, work.Id);

        object? result = await InvokeRaw(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            "{ \"title\": \"不该写进去\" }",
            (WorkArguments.Query, "生成一个角色"));

        Assert.IsType<string>(result);
        Assert.Equal(before, Files(fixture, work.Id));
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));
    }

    [Fact]
    public async Task AnAnalysisCallThatLeavesAuthorAndGenreToTheSourceGetsThroughTheToolAndLands()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        Assert.True(fixture.Source.TryStore(
            work.Id,
            new WorkSourceBook("神秘复苏", "季越人", "都市异闻", 31887342, 3200, "Sample"),
            [new WorkSourceChapter(1, "第一章 苏醒", "开篇正文一。")]));

        object? result = await Invoke(
            fixture,
            work.Id,
            WorkDomains.AnalysisKey,
            "{ \"WorldBuildingMethod\": \"以规则怪谈切入日常\" }",
            (WorkArguments.Query, "拆这本书"));

        WorkIndexEntry row = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.AnalysisKey));

        Assert.Equal(row.Id, Assert.Single(Written(result)).EntryId);

        IReadOnlyDictionary<string, JsonElement> fields = await fixture.Entries.ReadAsync(
            work.Id,
            WorkDomains.AnalysisKey,
            row.Id,
            Token);

        Assert.Equal("季越人", fields[WorkAnalysisFields.AuthorField].GetString());
        Assert.Equal("都市异闻", fields[WorkAnalysisFields.GenreField].GetString());
    }

    [Fact]
    public async Task AnAnalysisCallWithNoSourceAndNoAuthorComesBackAsAQuestionAndWritesNothing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        object? result = await Invoke(
            fixture,
            work.Id,
            WorkDomains.AnalysisKey,
            "{ \"WorldBuildingMethod\": \"以规则怪谈切入日常\" }",
            (WorkArguments.Query, "拆这本书"));

        string asked = Assert.IsType<string>(result);

        Assert.Contains(WorkAnalysisFields.AuthorField, asked, StringComparison.Ordinal);
        Assert.Contains(WorkAnalysisFields.GenreField, asked, StringComparison.Ordinal);
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.AnalysisKey));
    }

    [Fact]
    public async Task ABatchCallWithNoCountComesBackAsAQuestionAndWritesNothing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        object? result = await InvokeUncounted(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            "{ \"title\": \"叶重霄\", \"categoryKey\": \"Major\", \"Gender\": \"男\" }",
            (WorkArguments.Query, "铺一批角色"),
            ("Identity", "御剑宗门人"));

        string asked = Assert.IsType<string>(result);

        Assert.Contains(
            fixture.Schemas.Describe(WorkDomains.CharacterKey),
            asked,
            StringComparison.Ordinal);

        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));
    }

    [Fact]
    public async Task AWritingDomainCallWithoutItsPrerequisitesComesBackAsAQuestionAndWritesNothing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        object? result = await Invoke(
            fixture,
            work.Id,
            WorkDomains.OutlineKey,
            """{ "title": "全书大纲", "Theme": "以剑证道", "Overview": "六卷推进" }""",
            (WorkArguments.Query, "写全书大纲"),
            ("Protagonist", "Character-0001"),
            ("Antagonist", "Character-0002"));

        string asked = Assert.IsType<string>(result);

        Assert.Contains(fixture.Schemas.Describe(WorkDomains.PlotKey), asked, StringComparison.Ordinal);
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.OutlineKey));
    }

    [Fact]
    public async Task ASettingDomainCallWithNoUpstreamAtAllStillLands()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        object? result = await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            "{ \"title\": \"叶重霄\", \"categoryKey\": \"Major\", \"Gender\": \"男\" }",
            (WorkArguments.Query, "加一个角色"),
            ("Identity", "御剑宗大师兄"),
            (WorkArguments.Count, 1));

        Assert.Equal("叶重霄", Assert.Single(Written(result)).Title);
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.MaterialKey));
    }

    [Fact]
    public async Task TheWorkRootHoldsNothingButTheTwoDirectoriesAndTheWorkFile()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            "{ \"title\": \"叶重霄\", \"categoryKey\": \"Major\", \"Personality\": \"外冷内热\" }",
            (WorkArguments.Query, "生成一个角色"),
            ("Identity", "大师兄"));

        await fixture.Sessions.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            JsonDocument.Parse("{\"turns\":1}").RootElement.Clone(),
            Token);

        string root = fixture.Layout.WorkDirectory(work.Id);

        Assert.Equal(
            [WorkLayout.ContentFolderName, WorkLayout.ConversationFolderName],
            Directory.GetDirectories(root).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        Assert.Equal(
            [WorkLayout.WorkFileName],
            Directory.GetFiles(root).Select(Path.GetFileName));
    }

    [Fact]
    public async Task TheManuscriptDomainTakesAChapterIdAndWritesThatChaptersFile()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;
        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        await fixture.PackAsync(work.Id, Token);

        object? result = await InvokeRaw(
            fixture,
            work.Id,
            WorkDomains.ManuscriptKey,
            Prose("剑光过后，山门只剩雪。"),
            (WorkArguments.Query, "写这一章"),
            (WorkArguments.Scope, chapter.Id));

        AgentEntryRef written = Assert.Single(Written(result));

        Assert.Equal(WorkDomains.ManuscriptKey, written.DomainKey);
        Assert.Equal(chapter.Id, written.EntryId);
        Assert.Equal(chapter.Title, written.Title);

        Assert.Equal(
            "剑光过后，山门只剩雪。",
            await fixture.Manuscript.ReadAsync(work.Id, chapter.Id, Token));
    }

    [Fact]
    public async Task TheManuscriptDomainLeavesNoFileBehindWhenTheReviewDoesNotPass()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;
        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        await fixture.PackAsync(work.Id, Token);

        object? result = await InvokeRaw(
            fixture,
            work.Id,
            WorkDomains.ManuscriptKey,
            "剑光过后，山门只剩雪。",
            (WorkArguments.Query, "写这一章"),
            (WorkArguments.Scope, chapter.Id));

        Assert.IsType<string>(result);

        Assert.False(fixture.Manuscript.Has(work.Id, chapter.Id));
        Assert.Equal(string.Empty, await fixture.Manuscript.ReadAsync(work.Id, chapter.Id, Token));
        Assert.Equal(WorkLedgerStanding.None, fixture.Manuscript.Standing(work.Id, chapter.Id));
    }

    private static string Prose(string body)
    {
        string filled = string.Join(
            ",",
            WorkLedger.All.Select(partition =>
                "\"" + partition.Key + "\":" + (partition.Single ? "{}" : "[]")));

        return "{\"text\":" + JsonSerializer.Serialize(body) + ",\"changes\":{" + filled + "}}";
    }

    [Fact]
    public async Task ASecondCallOnTheSameEntryRewritesItInFullAndLandsOnTheSameRow()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            "{ \"title\": \"叶重霄\", \"categoryKey\": \"Major\", \"Gender\": \"男\", \"Personality\": \"外冷内热\" }",
            (WorkArguments.Query, "生成一个角色"),
            ("Identity", "大师兄"));

        WorkIndexEntry row = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            "{ \"title\": \"叶重霄\", \"categoryKey\": \"Protagonist\", \"Gender\": \"男\", \"Personality\": \"沉默寡言\" }",
            (WorkArguments.Query, "把性格改沉一点"),
            ("Identity", "大师兄"),
            (WorkArguments.Entry, row.Id));

        Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));

        IReadOnlyDictionary<string, JsonElement> fields = await fixture.Entries.ReadAsync(
            work.Id,
            WorkDomains.CharacterKey,
            row.Id,
            Token);

        Assert.Equal("沉默寡言", fields["Personality"].GetString());
        Assert.Equal("男", fields["Gender"].GetString());
        Assert.Equal(
            "Protagonist",
            Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey)).CategoryKey);
    }

    [Fact]
    public async Task AnEditThatLeavesFieldsOutIsRefusedInsteadOfBeingTakenAsAPartialUpdate()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            "{ \"title\": \"叶重霄\", \"categoryKey\": \"Major\", \"Gender\": \"男\", \"Personality\": \"外冷内热\" }",
            (WorkArguments.Query, "生成一个角色"),
            ("Identity", "大师兄"));

        WorkIndexEntry row = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));

        object? refused = await InvokeRaw(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            "{ \"title\": \"叶重霄\", \"categoryKey\": \"Protagonist\", \"Personality\": \"沉默寡言\" }",
            (WorkArguments.Query, "把性格改沉一点"),
            ("Identity", "大师兄"),
            (WorkArguments.Entry, row.Id));

        Assert.IsType<string>(refused);

        IReadOnlyDictionary<string, JsonElement> fields = await fixture.Entries.ReadAsync(
            work.Id,
            WorkDomains.CharacterKey,
            row.Id,
            Token);

        Assert.Equal("外冷内热", fields["Personality"].GetString());
        Assert.Equal(
            "Major",
            Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey)).CategoryKey);
    }

    [Fact]
    public async Task ABatchLandsEveryEntryInOneGoAndHandsBackOneReferenceEach()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        const string generated = """
            {
              "entries": [
                { "index": 1, "title": "叶重霄", "categoryKey": "Protagonist", "Gender": "男" },
                { "index": 2, "title": "苏未晚", "categoryKey": "Major", "Gender": "女" },
                { "index": 3, "title": "秦无咎", "categoryKey": "KeySupporting", "Gender": "男" }
              ]
            }
            """;

        object? result = await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            generated,
            (WorkArguments.Query, "铺一批角色"),
            ("Identity", "御剑宗门人"));

        IReadOnlyList<AgentEntryRef> written = Written(result);

        Assert.Equal(3, written.Count);
        Assert.Equal(["叶重霄", "苏未晚", "秦无咎"], written.Select(entry => entry.Title));

        IReadOnlyList<WorkIndexEntry> rows = fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey);

        Assert.Equal(3, rows.Count);
        Assert.Equal(["Protagonist", "Major", "KeySupporting"], rows.Select(row => row.CategoryKey));
    }

    [Fact]
    public async Task AnEntryPointsAtAnotherOneFromTheSameBatchByItsNumber()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        const string generated = """
            {
              "entries": [
                {
                  "index": 1,
                  "title": "叶重霄",
                  "categoryKey": "Protagonist",
                  "Relations": [{ "Target": "#2", "Type": "师兄弟", "Emotion": "亦敌亦友", "Note": "同门" }]
                },
                { "index": 2, "title": "秦无咎", "categoryKey": "Major", "Relations": [] }
              ]
            }
            """;

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            generated,
            (WorkArguments.Query, "铺两个互为师兄弟的角色"),
            ("Identity", "御剑宗门人"));

        IReadOnlyList<WorkIndexEntry> rows = fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey);

        Assert.Equal(2, rows.Count);

        IReadOnlyDictionary<string, JsonElement> first = await fixture.Entries.ReadAsync(
            work.Id,
            WorkDomains.CharacterKey,
            rows[0].Id,
            Token);

        string target = first["Relations"][0].GetProperty("Target").GetString()!;

        Assert.Equal(rows[1].Id, target);
        Assert.DoesNotContain('#', target);
    }

    [Fact]
    public async Task AnAnalysisThatOnlyEchoesTheSourceInputsWritesNothing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        const string generated = """
            { "Author": "佛前献花", "Genre": "仙侠小说" }
            """;

        object? result = await InvokeRaw(
            fixture,
            work.Id,
            WorkDomains.AnalysisKey,
            generated,
            (WorkArguments.Query, "拆这本书"),
            ("Author", "佛前献花"),
            ("Genre", "仙侠小说"));

        string reply = Assert.IsType<string>(result);

        Assert.NotEmpty(reply);
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.AnalysisKey));
    }

    [Fact]
    public async Task AnAnalysisWithRealContentLandsUnderTheRecordCategoryAndKeepsTheSourceInputs()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        const string generated = """
            { "WorldBuildingMethod": "以规则怪谈切入日常，再逐步扩散影响范围" }
            """;

        object? result = await Invoke(
            fixture,
            work.Id,
            WorkDomains.AnalysisKey,
            generated,
            (WorkArguments.Query, "拆这本书"),
            ("Author", "佛前献花"),
            ("Genre", "仙侠小说"));

        AgentEntryRef written = Assert.Single(Written(result));

        WorkIndexEntry row = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.AnalysisKey));

        Assert.Equal(written.EntryId, row.Id);
        Assert.Equal("Record", row.CategoryKey);
        Assert.NotEqual(WorkCategories.UnassignedKey, row.CategoryKey);

        IReadOnlyDictionary<string, JsonElement> fields = await fixture.Entries.ReadAsync(
            work.Id,
            WorkDomains.AnalysisKey,
            row.Id,
            Token);

        Assert.Equal("佛前献花", fields["Author"].GetString());
        Assert.Equal("仙侠小说", fields["Genre"].GetString());
        Assert.Equal("以规则怪谈切入日常，再逐步扩散影响范围", fields["WorldBuildingMethod"].GetString());
    }

    [Fact]
    public async Task TheChapterNumbersComeFromTheAllocationNotFromTheModel()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkAllocationPlan plan = await fixture.AllocateAsync(work.Id, 20, Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        const string generated = """
            {
              "entries": [
                { "index": 1, "title": "第一章", "ChapterNumber": 999, "MainGoal": "开局" },
                { "index": 2, "title": "第二章", "ChapterNumber": 999, "MainGoal": "推进" }
              ]
            }
            """;

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.ChapterKey,
            generated,
            (WorkArguments.Query, "写头两章"),
            (WorkArguments.Scope, volume.Id),
            (WorkArguments.Count, 2));

        IReadOnlyList<WorkIndexEntry> rows = fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey);

        Assert.Equal(2, rows.Count);

        List<int> numbers = [];

        foreach (WorkIndexEntry row in rows)
        {
            IReadOnlyDictionary<string, JsonElement> fields = await fixture.Entries.ReadAsync(
                work.Id,
                WorkDomains.ChapterKey,
                row.Id,
                Token);

            numbers.Add(fields[WorkEntries.ChapterNumberField].GetInt32());
        }

        Assert.Equal([plan.Volumes[0].StartChapter, plan.Volumes[0].StartChapter + 1], numbers);
        Assert.DoesNotContain(999, numbers);
    }

    [Fact]
    public async Task TheOutlineLandsTheCodeComputedStructureBesideWhatTheAgentWrote()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkAllocationPlan plan = await fixture.SeedAsync(work.Id, 20, Token);
        fixture.SetScale(work.Id, plan);

        const string generated = """
            { "title": "全书大纲", "Theme": "以剑证道", "Overview": "六卷推进" }
            """;

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.OutlineKey,
            generated,
            (WorkArguments.Query, "写全书大纲"),
            ("Protagonist", "Character-0001"),
            ("Antagonist", "Character-0002"));

        WorkIndexEntry row = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.OutlineKey));

        IReadOnlyDictionary<string, JsonElement> fields = await fixture.Entries.ReadAsync(
            work.Id,
            WorkDomains.OutlineKey,
            row.Id,
            Token);

        Assert.Equal("以剑证道", fields["Theme"].GetString());
        Assert.Equal(plan.TotalVolumes, fields[WorkAllocationPlan.VolumesField].GetInt32());
        Assert.Equal(plan.TotalChapters, fields[WorkAllocationPlan.ChaptersField].GetInt32());
        Assert.Equal(plan.TotalVolumes, fields[WorkAllocationPlan.RowsField].GetArrayLength());

        WorkAllocationPlan read = WorkAllocationPlan.Read(fields);

        Assert.True(read.IsUsable);
        Assert.Equal(plan.Volumes[0].EndChapter, read.Volumes[0].EndChapter);
    }

    [Fact]
    public async Task TheLengthTheAuthorAskedForIsTheOneThatEndsUpOnDisk()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkAllocationPlan auto = await fixture.SeedAsync(work.Id, 20, Token);
        Assert.True(fixture.Scale.TrySave(work.Id, null, new WorkScalePlan { TotalChapters = 90, TotalVolumes = 1, AskedVolumes = 1 }, out _));

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.OutlineKey,
            """{ "title": "全书大纲", "Theme": "以剑证道", "Overview": "按作者要的长度" }""",
            (WorkArguments.Query, "写全书大纲，全书 90 章"),
            (WorkArguments.TotalChapters, 90),
            ("Protagonist", "Character-0001"),
            ("Antagonist", "Character-0002"));

        WorkIndexEntry row = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.OutlineKey));

        WorkAllocationPlan stored = WorkAllocationPlan.Read(
            await fixture.Entries.ReadAsync(work.Id, WorkDomains.OutlineKey, row.Id, Token));

        Assert.NotEqual(auto.TotalChapters, stored.TotalChapters);
        Assert.Equal(90, stored.TotalChapters);
        Assert.Equal(1, stored.TotalVolumes);
        Assert.Single(stored.Volumes);
        Assert.Equal(1, stored.Volumes[0].StartChapter);
        Assert.Equal(90, stored.Volumes[^1].EndChapter);
        Assert.True(stored.IsUsable);
    }

    [Fact]
    public async Task AskingForBothCountsLandsBothAndTheVolumeStepStopsAtThatMany()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        Assert.True(fixture.Scale.TrySave(work.Id, null, new WorkScalePlan { TotalChapters = 100, TotalVolumes = 5, AskedVolumes = 5 }, out _));

        await fixture.SeedAsync(work.Id, 20, Token);

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.OutlineKey,
            """{ "title": "全书大纲", "Theme": "以剑证道", "Overview": "五卷一百章" }""",
            (WorkArguments.Query, "写全书大纲，一百章分五卷"),
            (WorkArguments.TotalChapters, 100),
            (WorkArguments.TotalVolumes, 5),
            ("Protagonist", "Character-0001"),
            ("Antagonist", "Character-0002"));

        WorkIndexEntry row = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.OutlineKey));

        WorkAllocationPlan stored = WorkAllocationPlan.Read(
            await fixture.Entries.ReadAsync(work.Id, WorkDomains.OutlineKey, row.Id, Token));

        Assert.Equal(100, stored.TotalChapters);
        Assert.Equal(5, stored.TotalVolumes);

        AgentDomainCall volumes = (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.VolumeKey)!,
            new AgentDomainCall(work.Id, WorkDomains.VolumeKey)
            {
                Arguments = Parsed(
                    "{\"" + WorkArguments.Query + "\":\"铺分卷\","
                    + "\"" + WorkArguments.Count + "\":9}"),
                Batch = WorkAgentDomains.Many
            },
            Token)).Call;

        Assert.Equal(5, volumes.Batch);
    }

    [Fact]
    public async Task TheWholeChainRunsFromThePlotsDownToTheBlueprints()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkAllocationPlan plan = await fixture.SeedAsync(work.Id, 20, Token);
        fixture.SetScale(work.Id, plan);

        Assert.True(plan.IsUsable);

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.OutlineKey,
            """{ "title": "全书大纲", "Theme": "以剑证道", "Overview": "逐卷推进" }""",
            (WorkArguments.Query, "写全书大纲"),
            ("Protagonist", "Character-0001"),
            ("Antagonist", "Character-0002"));

        WorkIndexEntry outline = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.OutlineKey));

        WorkAllocationPlan onDisk = WorkAllocationPlan.Read(
            await fixture.Entries.ReadAsync(work.Id, WorkDomains.OutlineKey, outline.Id, Token));

        Assert.Equal(plan.TotalVolumes, onDisk.TotalVolumes);

        object? volumes = await Invoke(
            fixture,
            work.Id,
            WorkDomains.VolumeKey,
            Batch(plan.TotalVolumes, index => $$"""
                { "index": {{index}}, "title": "第{{index}}卷", "Theme": "卷主题{{index}}",
                  "EndingState": "卷末状态{{index}}" }
                """),
            (WorkArguments.Query, "把全书划分到各卷"),
            (WorkArguments.Count, plan.TotalVolumes));

        Assert.Equal(plan.TotalVolumes, Written(volumes).Count);

        WorkIndexEntry first = fixture.Storage.Entries(work.Id, WorkDomains.VolumeKey)[0];

        object? chapters = await Invoke(
            fixture,
            work.Id,
            WorkDomains.ChapterKey,
            Batch(WorkAgentDomains.Many, index => $$"""
                { "index": {{index}}, "title": "第{{index}}章", "MainGoal": "目标{{index}}" }
                """),
            (WorkArguments.Query, "写头几章"),
            (WorkArguments.Scope, first.Id),
            (WorkArguments.Count, WorkAgentDomains.Many));

        Assert.Equal(WorkAgentDomains.Many, Written(chapters).Count);

        object? blueprints = await Invoke(
            fixture,
            work.Id,
            WorkDomains.BlueprintKey,
            Batch(WorkAgentDomains.Many, index => $$"""
                { "index": {{index}}, "title": "第{{index}}章蓝图", "OneLineStructure": "结构{{index}}" }
                """),
            (WorkArguments.Query, "拆这几章的场景"),
            (WorkArguments.Scope, first.Id),
            (WorkArguments.Count, WorkAgentDomains.Many));

        IReadOnlyList<AgentEntryRef> written = Written(blueprints);

        Assert.Equal(WorkAgentDomains.Many, written.Count);

        string[] chapterIds =
        [
            .. fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey).Select(row => row.Id)
        ];

        foreach (AgentEntryRef blueprint in written)
        {
            IReadOnlyDictionary<string, JsonElement> fields = await fixture.Entries.ReadAsync(
                work.Id,
                WorkDomains.BlueprintKey,
                blueprint.EntryId,
                Token);

            Assert.Contains(fields[WorkEntries.BlueprintChapterField].GetString(), chapterIds);
        }
    }

    [Fact]
    public async Task ABatchOfThreeWritesTheIndexTwiceInsteadOfOncePerEntry()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        string index = fixture.Layout.DomainIndexFile(work.Id, WorkDomains.CharacterKey);
        string generated = Batch(
            3,
            number => "{\"index\":" + number + ",\"title\":\"角色 " + number
                + "\",\"categoryKey\":\"Major\",\"Gender\":\"男\"}");

        fixture.Store.Writes.Clear();

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            generated,
            (WorkArguments.Query, "铺一批角色"),
            ("Identity", "御剑宗门人"));

        Assert.Equal(3, fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey).Count);

        string vectors = fixture.Layout.EntityVectorFile(work.Id, WorkDomains.CharacterKey);

        Assert.Equal(2, fixture.Store.Writes.Count(path => path == index));
        Assert.Equal(3, fixture.Store.Writes.Count(path => path != index && path != vectors));
        Assert.Equal(1, fixture.Store.Writes.Count(path => path == vectors));
    }

    [Fact]
    public async Task ASliceThatNeverGivesACategoryIsThrownAwayInsteadOfLandingUnsorted()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        AgentDomains domains = Domains(fixture);
        IAgentDomain character = domains.Find(WorkDomains.CharacterKey)!;

        RecordingDomainHost host = new((_, call, _, _) => ValueTask.FromResult<AgentDomainRun?>(
            new AgentDomainRun(Parsed(Sorted(call.Batch, null)), 0, 0, 0)));

        AgentPreparation prepared = await character.PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Arguments = Asked(WorkAgentDomains.Many),
                Batch = character.Batch
            },
            Token);

        Assert.True(prepared.Call.Batch > character.Stride);

        AgentAttempt attempt = Assert.IsType<AgentAttempt>(
            await AgentRewrites.RunAsync(character, prepared, host, null, null, Token));

        Assert.False(attempt.Review.Passed);
        Assert.Contains(
            attempt.Review.Issues,
            issue => issue.Arguments.Any(argument =>
                argument.Contains(WorkArguments.Category, StringComparison.Ordinal)));

        Assert.Empty(attempt.Call.Entries);
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));
    }

    [Fact]
    public async Task TheSlicesThatSortedThemselvesLandEvenWhenALaterOneIsRefused()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        AgentDomains domains = Domains(fixture);
        IAgentDomain character = domains.Find(WorkDomains.CharacterKey)!;

        int slices = 0;

        RecordingDomainHost host = new((_, call, _, _) =>
        {
            if (AgentRetries.Read(call.Arguments).Length == 0)
            {
                slices++;
            }

            return ValueTask.FromResult<AgentDomainRun?>(
                new AgentDomainRun(Parsed(Sorted(call.Batch, slices == 1 ? "Major" : null)), 0, 0, 0));
        });

        AgentPreparation prepared = await character.PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Arguments = Asked(WorkAgentDomains.Many),
                Batch = character.Batch
            },
            Token);

        Assert.True(prepared.Call.Batch > character.Stride);

        await AgentRewrites.RunAsync(character, prepared, host, null, null, Token);

        IReadOnlyList<WorkIndexEntry> rows = fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey);

        Assert.Equal(character.Stride, rows.Count);
        Assert.All(rows, row => Assert.Equal("Major", row.CategoryKey));
    }

    [Fact]
    public async Task RewritingAnEntryWithACategoryThatIsNotInTheTableIsRefused()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry seeded = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            categoryKey: "Major",
            token: Token))!;

        object? result = await InvokeRaw(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            "{ \"title\": \"叶重霄\", \"categoryKey\": \"根本没有这一类\", \"Personality\": \"外冷内热\" }",
            (WorkArguments.Query, "改一下性格"),
            ("Identity", "大师兄"),
            (WorkArguments.Entry, seeded.Id));

        Assert.IsType<string>(result);

        Assert.Equal(
            "Major",
            Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey)).CategoryKey);
    }

    [Fact]
    public async Task RewritingAnEntryMustCarryItsCategoryTooSoNothingSlidesIntoTheFallbackBucket()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry seeded = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            categoryKey: "KeySupporting",
            token: Token))!;

        object? refused = await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            "{ \"title\": \"叶重霄\", \"Personality\": \"沉默寡言\" }",
            (WorkArguments.Query, "改一下性格"),
            ("Identity", "大师兄"),
            (WorkArguments.Entry, seeded.Id));

        Assert.IsType<string>(refused);

        await Invoke(
            fixture,
            work.Id,
            WorkDomains.CharacterKey,
            "{ \"title\": \"叶重霄\", \"categoryKey\": \"KeySupporting\", \"Personality\": \"沉默寡言\" }",
            (WorkArguments.Query, "改一下性格"),
            ("Identity", "大师兄"),
            (WorkArguments.Entry, seeded.Id));

        Assert.Equal(
            "KeySupporting",
            Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey)).CategoryKey);
    }

    [Fact]
    public async Task AnEntryThatSomehowSitsUnsortedIsHealedTheNextTimeAnythingIsWrittenToIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry seeded = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            categoryKey: "Major",
            token: Token))!;

        fixture.Storage.Mutate(
            work.Id,
            WorkDomains.CharacterKey,
            entries =>
            {
                entries.Single(entry => entry.Id == seeded.Id).CategoryKey = null;

                return true;
            });

        Assert.Null(Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey)).CategoryKey);

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            seeded.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Personality"] = WorkPlaceholders.Word("沉默寡言")
            },
            "叶重霄",
            null,
            Token);

        Assert.Equal(
            WorkCategories.Fallback(WorkDomains.CharacterKey)!.Key,
            Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey)).CategoryKey);
    }

    private static string Sorted(int count, string? categoryKey)
    {
        string category = categoryKey is null
            ? string.Empty
            : "\"" + WorkArguments.Category + "\":\"" + categoryKey + "\",";

        return Complete(
            WorkDomains.CharacterKey,
            Batch(
                count,
                number => "{\"index\":" + number + ",\"title\":\"角色 " + number + "\"," + category
                    + "\"Gender\":\"男\"}"));
    }

    private static JsonElement Parsed(string generated)
    {
        using JsonDocument document = JsonDocument.Parse(generated);

        return document.RootElement.Clone();
    }

    private static JsonElement Asked(int count)
    {
        return Parsed(
            "{\"" + WorkArguments.Query + "\":\"铺一批角色\","
            + "\"Identity\":\"御剑宗门人\","
            + "\"" + WorkArguments.Count + "\":" + count + "}");
    }

    private static JsonElement Packed(params (string Key, string Value)[] arguments)
    {
        AIFunctionArguments packed = new();

        foreach ((string key, string value) in arguments)
        {
            packed[key] = value;
        }

        return AgentTools.Pack(packed);
    }

    [Fact]
    public async Task AnOldRowThatSatInTheUnassignedBucketIsSortedTheNextTimeAnythingWritesToIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            token: Token))!;

        fixture.Storage.Mutate(
            work.Id,
            WorkDomains.CharacterKey,
            entries =>
            {
                entries[0].CategoryKey = null;

                return true;
            });

        Assert.Null(Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey)).CategoryKey);

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            entry.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Personality"] = WorkPlaceholders.Word("外冷内热")
            },
            null,
            null,
            Token);

        WorkIndexEntry healed = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));

        Assert.Equal(WorkCategories.Fallback(WorkDomains.CharacterKey)!.Key, healed.CategoryKey);
        Assert.NotEqual(WorkCategories.UnassignedKey, healed.CategoryKey);
    }

    [Fact]
    public async Task AnEntryThatAlreadySitsInAChosenCategoryIsNotDraggedToTheFallbackByAPlainEdit()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            categoryKey: "Protagonist",
            token: Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            entry.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Personality"] = WorkPlaceholders.Word("沉默寡言")
            },
            null,
            null,
            Token);

        Assert.Equal(
            "Protagonist",
            Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey)).CategoryKey);
    }

    private static IReadOnlyList<AgentEntryRef> Written(object? result)
    {
        return Assert.IsType<AgentDomainOutcome>(result).Entries;
    }

    private static string Batch(int count, Func<int, string> item)
    {
        return "{\"entries\":["
            + string.Join(",", Enumerable.Range(1, count).Select(item))
            + "]}";
    }

    internal static Task<object?> ProbeInvoke(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string generated,
        params (string Key, object Value)[] arguments)
    {
        return Invoke(fixture, workId, domainKey, generated, arguments);
    }

    internal static string ProbeBatch(int count, Func<int, string> item)
    {
        return Batch(count, item);
    }

    private static Task<object?> Invoke(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string generated,
        params (string Key, object Value)[] arguments)
    {
        return Run(fixture, workId, domainKey, Complete(domainKey, generated), arguments);
    }

    private static Task<object?> InvokeRaw(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string generated,
        params (string Key, object Value)[] arguments)
    {
        return Run(fixture, workId, domainKey, generated, arguments);
    }

    private static Task<object?> InvokeUncounted(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string generated,
        params (string Key, object Value)[] arguments)
    {
        return Run(fixture, workId, domainKey, Complete(domainKey, generated), arguments, false);
    }

    private static async Task<object?> Run(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string generated,
        (string Key, object Value)[] arguments,
        bool counted = true)
    {
        AgentDomains domains = Domains(fixture);

        DomainFunction function = new(
            domains.Find(domainKey)!,
            workId,
            new RecordingDomainHost(Runner(generated)),
            new DomainSink(),
            domains,
            new WorkDirectives(fixture.Schemas),
            NullLogger<AgentTools>.Instance);

        AIFunctionArguments packed = new();

        foreach ((string key, object value) in arguments)
        {
            packed[key] = value;
        }

        if (counted
            && WorkSchemas.Counted(domainKey)
            && !packed.ContainsKey(WorkArguments.Count)
            && !packed.ContainsKey(WorkArguments.Entry))
        {
            packed[WorkArguments.Count] = Produced(generated);
        }

        if (counted
            && WorkSchemas.Allocating(domainKey)
            && !packed.ContainsKey(WorkArguments.TotalChapters)
            && !packed.ContainsKey(WorkArguments.TotalVolumes))
        {
            packed[WorkArguments.Proceed] = true;
        }

        return await function.InvokeAsync(packed, Token);
    }

    private static int Produced(string generated)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(generated);

            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(WorkArguments.Entries, out JsonElement listed)
                && listed.ValueKind == JsonValueKind.Array
                    ? Math.Max(1, listed.GetArrayLength())
                    : 1;
        }
        catch (JsonException)
        {
            return 1;
        }
    }

    private static string Complete(string domainKey, string generated)
    {
        IReadOnlyList<WorkFieldRow> written = [.. WorkFields.Filled(domainKey, WorkFieldFill.Generated)];

        if (written.Count == 0)
        {
            return generated;
        }

        JsonNode? node;

        try
        {
            node = JsonNode.Parse(generated);
        }
        catch (JsonException)
        {
            return generated;
        }

        if (node is not JsonObject root)
        {
            return generated;
        }

        if (root["entries"] is JsonArray entries)
        {
            foreach (JsonNode? entry in entries)
            {
                if (entry is JsonObject row)
                {
                    FillEntry(row, written);
                }
            }
        }
        else
        {
            FillEntry(root, written);
        }

        return root.ToJsonString();
    }

    private static void FillEntry(JsonObject entry, IReadOnlyList<WorkFieldRow> written)
    {
        foreach (WorkFieldRow row in written)
        {
            if (entry.ContainsKey(row.Key))
            {
                continue;
            }

            entry[row.Key] = row.Kind switch
            {
                WorkFieldKind.Number => JsonValue.Create(1),
                WorkFieldKind.Table => row.NonEmpty ? new JsonArray(Sample(row.Children)) : new JsonArray(),
                WorkFieldKind.Reference => row.Multiple ? new JsonArray() : JsonValue.Create("示例"),
                WorkFieldKind.Choice => JsonValue.Create(row.Choices.Count > 0 ? row.Choices[0].Key : "示例"),
                _ => JsonValue.Create("示例")
            };
        }
    }

    private static JsonObject Sample(IReadOnlyList<WorkFieldRow> children)
    {
        JsonObject row = [];

        foreach (WorkFieldRow child in children)
        {
            row[child.Key] = child.Kind switch
            {
                WorkFieldKind.Number => JsonValue.Create(1),
                WorkFieldKind.Reference => child.Multiple
                    ? new JsonArray(JsonValue.Create("示例"))
                    : JsonValue.Create("示例"),
                WorkFieldKind.Choice => JsonValue.Create(child.Choices.Count > 0 ? child.Choices[0].Key : "示例"),
                _ => JsonValue.Create("示例")
            };
        }

        return row;
    }

    private static AgentDomains Domains(WorksFixture fixture)
    {
        return new AgentDomains(
            WorkAgentDomains.Keys.Select(key => (IAgentDomain)fixture.Domain(key)),
            new global::TY.Tests.Framework.Common.RecordingLogger<AgentDomains>());
    }

    private static DomainRunner Runner(string generated)
    {
        return (_, _, _, _) =>
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(generated);

                return ValueTask.FromResult<AgentDomainRun?>(
                    new AgentDomainRun(document.RootElement.Clone(), 0, 0, 0));
            }
            catch (JsonException)
            {
                return ValueTask.FromResult<AgentDomainRun?>(
                    new AgentDomainRun(Text(generated), 0, 0, 0));
            }
        };
    }

    private static JsonElement Text(string body)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStringValue(body);
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    private static string[] Files(WorksFixture fixture, string workId)
    {
        string root = fixture.Layout.WorkDirectory(workId);

        return
        [
            .. Directory
                .GetFiles(root, "*", SearchOption.AllDirectories)
                .Select(path => path.Replace(root, string.Empty))
                .Order(StringComparer.Ordinal)
        ];
    }
}
