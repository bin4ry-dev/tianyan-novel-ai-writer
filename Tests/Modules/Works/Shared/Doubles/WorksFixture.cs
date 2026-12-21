using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.UI.Documents;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using global::TY.Tests.Framework.UI.Dialogs;
using global::TY.Tests.Framework.UI.Shell;
using global::TY.Tests.Modules.Works.Conversation;

namespace TY.Tests.Modules.Works;

[System.Text.Json.Serialization.JsonSerializable(typeof(WorkScaleRecord))]
internal sealed partial class WorksFixtureJson : System.Text.Json.Serialization.JsonSerializerContext
{
}

public sealed class WorksFixture : IDisposable
{
    public WorksFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "天衍作品测试-" + Guid.NewGuid().ToString("N"));

        StoragePathHelper paths = new(Root, true);

        Paths = paths;
        Store = new CountingJsonStore();
        Layout = new WorkLayout(() => paths.ProjectsRoot, () => paths.GetFeaturePath(
            StorageLayer.Modules,
            WorkLayout.FeaturePath,
            StorageZone.Cache));
        Storage = new WorkStorage(Layout, Store);
        Scope = new WorkScope();
        Activation = new WorkActivation(paths, Store, Storage, Scope, new RecordingLogger<WorkActivation>());
        Clock = new FixedClock();
        Input = new RecordingInput();
        Confirm = new RecordingConfirm();
        LibraryLog = new RecordingLogger<WorkLibrary>();
        StructureLog = new RecordingLogger<WorkStructure>();
        Library = new WorkLibrary(Storage, Scope, Store, Clock, LibraryLog);
        GenreLink = new StubManuscriptGenreLink();
        Reciprocity = new WorkReciprocity(Storage, Store, new RecordingLogger<WorkReciprocity>());
        Scale = new WorkScaleStore(Layout, Storage, Store, Clock, new RecordingLogger<WorkScaleStore>());
        Positions = new WorkPositions(Storage, Scale, Store, new RecordingLogger<WorkPositions>());
        Entries = new WorkEntries(Storage, Store, GenreLink, Reciprocity, Scale, Positions, new RecordingLogger<WorkEntries>());
        Watermarks = new WorkWatermarks(Storage, Store, new RecordingLogger<WorkWatermarks>());
        Planner = new RecordingPlanner();
        Notifier = new RecordingNotifier();
        Seal = new WorkSeal(Storage, Entries, Watermarks, Scale);
        Entities = new WorkEntities(Storage, Store);
        Ledger = new WorkLedgerStore(Storage, Entities, Store);
        ManuscriptLog = new RecordingLogger<WorkManuscript>();
        Manuscript = new WorkManuscript(Storage, Clock, Positions, ManuscriptLog, Store);
        Source = new WorkSource(Layout, Store, Clock, new RecordingLogger<WorkSource>());
        Embeddings = new FixedEmbeddings();
        Vectors = new WorkVectors(Storage, Embeddings, Manuscript, Store);
        EntityVectors = new WorkEntityVectors(Storage, Embeddings, Entries, Store);
        Memory = new WorkMemory(Storage, Ledger, Manuscript, Store);
        Issues = new WorkIssues(Storage, Store);
        Structure = new WorkStructure(Storage, Ledger, Memory, Issues, Reciprocity, Watermarks, Positions, StructureLog);
        Packages = new WorkPackages(Storage, Store, Positions);
        Packager = new WorkPackager(Storage, Entries, Packages, Ledger, Scope);
        Builder = new WorkTreeBuilder(Structure, Entries);
        Erasures = new WorkErasures(Layout, Storage, Store, Clock);
        Removals = new WorkRemovals(
            Storage,
            Entries,
            Manuscript,
            Ledger,
            Vectors,
            EntityVectors,
            Erasures,
            Memory,
            Issues,
            Store,
            new RecordingLogger<WorkRemovals>());
        Revisions = new WorkRevisions(Storage, Removals);
        Exports = new WorkExports(Storage, Entries, Manuscript, Ledger, Scope, () => Root, new RecordingLogger<WorkExports>());
        Shell = new RecordingStorageShell();
        Sessions = new WorkSessions(Storage, Store, Clock);
        SessionStore = new WorkSessionStore(Sessions);
        Checkpoints = new WorkCheckpointStore(Layout, Storage, new RecordingLogger<WorkCheckpointStore>());
        Gates = new WorkWordGateStore(paths, Store);
        Schemas = new WorkSchemas(new RecordingLogger<WorkSchemas>(), Gates);
        Budget = new WorkBudget(Schemas);
        Budgets = new FixedBudgets();
        Recall = new WorkRecall(Memory, Schemas, Budgets);
        Retrieval = new WorkRetrieval(Storage, Ledger, Vectors, Manuscript, Embeddings);
        Canonical = new WorkCanonical(Storage, Entities, Ledger);
        Prompts = new StubPromptCatalog();
        Envelope = new WorkBudgetEnvelope(Schemas, Prompts);
        Review = new WorkReview(Storage, Entities, Ledger, Canonical, Entries, Manuscript, Prompts, Gates);
        Dispatch = new WorkDispatch(Storage, Entries, Ledger, Entities, Memory, Vectors, Issues);
        Audits = new WorkAuditStore(Storage, Store);
        Audit = new WorkAudit(Storage, Manuscript, Ledger, Review, Issues, Audits, Clock);
        Rewrite = new WorkRewrite(Schemas);
        Polish = new WorkPolish(Review);
        Runner = new RecordingRunner();
        Busy = new RecordingBusyRegistry();
        Runs = new LedgerRuns(Runner, Busy, Scope);
        Deletion = new WorkDeletion(Library, Activation, Scope, Runner);
        Gate = new WorkGate(Storage, Manuscript, Packages, Schemas, Issues, new RecordingLogger<WorkGate>());
        InjectionPlan = new WorkInjectionPlan(
            Storage,
            Entries,
            Scale,
            Manuscript,
            Positions,
            new RecordingLogger<WorkInjectionPlan>());
        InjectionTask = new WorkInjectionTask(Schemas, Source, Manuscript, Review, Prompts, new RecordingLogger<WorkInjectionTask>());
        Composer = new WorkComposer(Storage, Entries, Ledger, Packages, Budget, Envelope, Schemas, Manuscript, Recall, Retrieval, EntityVectors, Embeddings, Gate, InjectionPlan, Budgets, Prompts);
        Injection = new WorkInjection(Storage, Entries, Schemas, Source, Erasures, EntityVectors, Embeddings, Gate, InjectionPlan, InjectionTask, Composer, Scale, new RecordingLogger<WorkInjection>());
        Documents = new DocumentTabHost(new RecordingLogger<DocumentTabHost>(), () => new object());
        Mode = new SheetMode();
        Sheets = new SheetPages(Documents, Entries, Revisions, Storage, Scope, Clock, Mode, NullLoggerFactory.Instance);
        Prose = new ProsePages(Documents, Manuscript, Storage, Scope, Clock, NullLoggerFactory.Instance);
        Navigator = new WorkNavigator(Sheets, Prose);
        Planning = new WorkPlanning(
            Scale,
            Storage,
            Entries,
            Prompts,
            Planner,
            new RecordingLogger<WorkPlanning>());
    }

    public string Root { get; }

    public CountingJsonStore Store { get; }

    public WorkLayout Layout { get; }

    public WorkPositions Positions { get; }

    public WorkScaleStore Scale { get; }

    public RecordingPlanner Planner { get; }

    public RecordingNotifier Notifier { get; }

    public WorkPlanning Planning { get; }

    public WorkStorage Storage { get; }

    public IStoragePathHelper Paths { get; }

    public WorkActivation Activation { get; }

    public FixedClock Clock { get; }

    public RecordingInput Input { get; }

    public RecordingConfirm Confirm { get; }

    public WorkScope Scope { get; }

    public RecordingLogger<WorkLibrary> LibraryLog { get; }

    public RecordingLogger<WorkStructure> StructureLog { get; }

    public WorkLibrary Library { get; }

    public WorkStructure Structure { get; }

    public WorkTreeBuilder Builder { get; }

    public WorkRemovals Removals { get; }

    public WorkRevisions Revisions { get; }

    public WorkDeletion Deletion { get; }

    public WorkErasures Erasures { get; }

    public WorkExports Exports { get; }

    public RecordingStorageShell Shell { get; }

    public WorkReciprocity Reciprocity { get; }

    public WorkWatermarks Watermarks { get; }

    public WorkSeal Seal { get; }

    public WorkEntries Entries { get; }

    public StubManuscriptGenreLink GenreLink { get; }

    public WorkEntities Entities { get; }

    public WorkLedgerStore Ledger { get; }

    public FixedEmbeddings Embeddings { get; }

    public WorkVectors Vectors { get; }

    public WorkEntityVectors EntityVectors { get; }

    public WorkMemory Memory { get; }

    public FixedBudgets Budgets { get; }

    public WorkRecall Recall { get; }

    public WorkRetrieval Retrieval { get; }

    public WorkPackages Packages { get; }

    public WorkPackager Packager { get; }

    public WorkBudget Budget { get; }

    public WorkBudgetEnvelope Envelope { get; }

    public WorkCanonical Canonical { get; }

    public StubPromptCatalog Prompts { get; }

    public WorkReview Review { get; }

    public WorkDispatch Dispatch { get; }

    public WorkIssues Issues { get; }

    public WorkAuditStore Audits { get; }

    public WorkAudit Audit { get; }

    public WorkRewrite Rewrite { get; }

    public WorkPolish Polish { get; }

    public RecordingRunner Runner { get; }

    public RecordingBusyRegistry Busy { get; }

    public LedgerRuns Runs { get; }

    public WorkManuscript Manuscript { get; }

    public WorkSource Source { get; }

    public RecordingLogger<WorkManuscript> ManuscriptLog { get; }

    public WorkSessions Sessions { get; }

    public WorkSessionStore SessionStore { get; }

    public WorkCheckpointStore Checkpoints { get; }

    public WorkWordGateStore Gates { get; }

    public WorkSchemas Schemas { get; }

    public WorkGate Gate { get; }

    public WorkInjectionPlan InjectionPlan { get; }

    public WorkInjectionTask InjectionTask { get; }

    public WorkComposer Composer { get; }

    public WorkInjection Injection { get; }

    public DocumentTabHost Documents { get; }

    public SheetMode Mode { get; }

    public SheetPages Sheets { get; }

    public ProsePages Prose { get; }

    public WorkNavigator Navigator { get; }

    public WorkDomainAgent Domain(string domainKey)
    {
        return Domain(domainKey, null);
    }

    public WorkDomainAgent Domain(string domainKey, Func<IAgentDomainSource>? domains)
    {
        return new WorkDomainAgent(
            domainKey,
            Schemas,
            Storage,
            Structure,
            Entries,
            Manuscript,
            Injection,
            Review,
            Dispatch,
            Rewrite,
            Polish,
            EntityVectors,
            Revisions,
            Seal,
            Scale,
            Notifier,
            domains ?? (() => new StubDomainSource()),
            Scope,
            new GenerationScope(),
            new RecordingLogger<WorkDomainAgent>());
    }

    public AgentDomainCall Stamped(AgentDomainCall call)
    {
        return call with
        {
            Arguments = WorkInjectionJson.Merge(call.Arguments,
                new Dictionary<string, JsonElement> { [WorkArguments.FrameStamp] = WorkPlaceholders.Word(Positions.Stamp(call.WorkId)) })
        };
    }

    public async Task<WorkItem> CreateAsync(CancellationToken token = default)
    {
        WorkItem work = await Library.CreateAsync(token);

        if (!Scale.TrySave(work.Id, null, new WorkScalePlan { TotalChapters = 3000, TotalVolumes = 6 }, out _))
        {
            throw new InvalidOperationException("测试规模建立失败");
        }

        return work;
    }

    public void SetScale(string workId, WorkAllocationPlan plan)
    {
        plan = plan with { Volumes = [.. plan.Volumes.Select(row => row.Quotas.Count == 0 ? row with { Spare = row.Chapters } : row)] };
        WorkScaleRecord record = new()
        {
            TotalChapters = plan.TotalChapters,
            TotalVolumes = plan.TotalVolumes,
            AskedVolumes = plan.TotalVolumes,
            Volumes = [.. plan.Volumes],
            Stamp = Guid.NewGuid().ToString("N"),
            At = Clock.GetUtcNow()
        };
        Store.Write(Layout.ScaleFile(workId), record, WorksFixtureJson.Default.WorkScaleRecord);
    }

    public async Task CoverAsync(string workId, CancellationToken token)
    {
        foreach (WorkIndexEntry volume in Storage.Entries(workId, WorkDomains.VolumeKey))
        {
            while (WorkChapterNumbers.Uncovered(
                Storage.Entries(workId, WorkDomains.ChapterKey),
                volume.Id,
                Positions.Covered(workId)).Count > 0)
            {
                if (await Structure.CreateAsync(workId, WorkDomains.BlueprintKey, volume.Id, null, token) is null)
                {
                    throw new InvalidOperationException("测试补蓝图失败：" + volume.Id);
                }
            }
        }
    }

    public async Task PackAsync(string workId, CancellationToken token)
    {
        await CoverAsync(workId, token);

        WorkPackageReport report = await Packager.PackAsync(workId, null, token);

        if (!report.Packed)
        {
            throw new InvalidOperationException(
                "打包没成功：" + string.Join("，", report.Issues.Select(issue => issue.RuleKey)));
        }
    }

    public async Task<WorkAllocationPlan> SeedAsync(
        string workId,
        int plots,
        CancellationToken token,
        WorkAllocationOptions? options = null)
    {
        string[] stages = [.. WorkCategories.Fixed(WorkDomains.PlotKey).Select(row => row.Key)];

        for (int index = 0; index < plots; index++)
        {
            string stage = stages[index % stages.Length];

            WorkIndexEntry entry = (await Structure.CreateAsync(
                workId,
                WorkDomains.PlotKey,
                null,
                stage,
                token))!;

            Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal)
            {
                ["EventType"] = WorkPlaceholders.Word(
                    index % 3 == 0 ? WorkPlotFields.MainPlot : WorkPlotFields.SidePlot),
                ["Storyline"] = WorkPlaceholders.Word("主线")
            };

            await Entries.WriteAsync(workId, WorkDomains.PlotKey, entry.Id, fields, null, stage, token);
        }

        return WorkAllocation.Allocate([.. await EventsAsync(workId, token)], options);
    }

    public async Task<WorkAllocationPlan> AllocateAsync(
        string workId,
        int plots,
        CancellationToken token,
        WorkAllocationOptions? options = null)
    {
        WorkAllocationPlan plan = await SeedAsync(workId, plots, token, options);
        SetScale(workId, plan);

        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);

        foreach ((string key, JsonElement value) in WorkPlaceholders.Structure(WorkInjection.Describe(plan)))
        {
            fields[key] = value;
        }

        WorkIndexEntry outline = (await Structure.CreateAsync(
            workId,
            WorkDomains.OutlineKey,
            null,
            null,
            token))!;

        await Entries.WriteAsync(workId, WorkDomains.OutlineKey, outline.Id, fields, null, null, token);

        return plan;
    }

    private async Task<List<WorkPlotEvent>> EventsAsync(string workId, CancellationToken token)
    {
        List<WorkPlotEvent> events = [];

        foreach (WorkIndexEntry entry in Storage.Entries(workId, WorkDomains.PlotKey))
        {
            IReadOnlyDictionary<string, JsonElement> fields = await Entries.ReadAsync(
                workId,
                WorkDomains.PlotKey,
                entry.Id,
                token);

            events.Add(new WorkPlotEvent(
                entry.Id,
                fields["EventType"].GetString() ?? string.Empty,
                fields["Storyline"].GetString() ?? string.Empty,
                entry.CategoryKey ?? string.Empty));
        }

        return events;
    }

    public CatalogViewModel ViewModel(Func<string, bool, CancellationToken, Task>? generateScale = null)
    {
        return new CatalogViewModel(
            Library,
            Structure,
            Storage,
            Builder,
            Scope,
            Activation,
            Input,
            Confirm,
            Removals,
            Revisions,
            Deletion,
            Exports,
            Shell,
            Sheets,
            Prose,
            new PackagingPages(Documents, ViewModelPackaging()),
            new LedgerPages(Documents, ViewModelLedger()),
            new PreviewPages(Documents, ViewModelPreview()),
            new AuditPages(Documents, ViewModelAudit()),
            Ledger,
            Navigator,
            Planning,
            new RecordingLogger<CatalogViewModel>(),
            generateScale ?? ((_, _, _) => Task.CompletedTask));
    }

    public AuditViewModel ViewModelAudit()
    {
        return new AuditViewModel(Scope, Audit, Audits, Storage, Issues, Prose);
    }

    public PackagingViewModel ViewModelPackaging()
    {
        return new PackagingViewModel(Scope, Packager, Packages, Storage, Confirm);
    }

    public ConversationHandoff Handoff()
    {
        return new ConversationHandoff(
            Scope,
            Storage,
            Entries,
            Packager,
            Packages,
            new PackagingPages(Documents, ViewModelPackaging()),
            Confirm);
    }

    public PreviewViewModel ViewModelPreview()
    {
        return new PreviewViewModel(
            Scope,
            Packages,
            Storage,
            Composer,
            Manuscript,
            new RecordingLogger<PreviewViewModel>());
    }

    public LedgerViewModel ViewModelLedger()
    {
        return new LedgerViewModel(
            Scope,
            Ledger,
            Entities,
            Memory,
            Issues,
            Vectors,
            EntityVectors,
            Manuscript,
            Storage,
            Structure,
            Runs,
            Revisions,
            Input,
            Confirm);
    }

    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, true);
        }

        GC.SuppressFinalize(this);
    }
}
