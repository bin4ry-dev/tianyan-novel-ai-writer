using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkLocateTool : AgentTool
{
    public const string ToolName = "LocateBook";

    private readonly INovelSource _source;

    private readonly ILogger<WorkLocateTool> _logger;

    public WorkLocateTool(INovelSource source, ILogger<WorkLocateTool> logger)
    {
        _source = source;
        _logger = logger;
    }

    public override string Name => ToolName;

    public override string Description => WorksText.ToolLocateDescription;

    public override bool IsReadOnly => true;

    protected override AgentToolSchema Describe()
    {
        return AgentToolSchema.Build(schema => schema
            .Text(WorkArguments.Query, WorksText.ToolSourceUrlArgument));
    }

    public override string Preview(JsonElement arguments)
    {
        return Optional(arguments, WorkArguments.Query) is { } query
            ? WorksText.PreviewLocateBook(query)
            : string.Empty;
    }

    public override async ValueTask<object?> InvokeAsync(AgentToolCall call, CancellationToken token)
    {
        if (Optional(call.Arguments, WorkArguments.Query) is not { } query)
        {
            return new GenerationDiagnostic(GenerationCause.InvalidArguments) { Tool = Name, Detail = WorksText.StatusSourceBadUrl };
        }

        NovelBook? book = await WorkBookSource.ResolveAsync(_source, query, token);

        if (book is null)
        {
            _logger.LogWarning("没能定位这本书：{Query}", query);

            return new GenerationDiagnostic(GenerationCause.NoResult) { Tool = Name, Detail = WorksText.StatusSourceLocateFailed };
        }

        return WorksText.SummarySourceLocated(book.Title, book.Author, book.Words, book.Chapters.Count);
    }
}

public sealed class WorkFetchTool : AgentTool
{
    public const string ToolName = "FetchSource";

    public const int PerChapterCap = 8000;

    public const int TotalBudget = 120000;

    public const int TotalTimeoutSeconds = 90;

    public const int ReuseWindowMinutes = 10;

    private readonly INovelSource _source;

    private readonly WorkSource _store;

    private readonly ILogger<WorkFetchTool> _logger;

    public WorkFetchTool(INovelSource source, WorkSource store, ILogger<WorkFetchTool> logger)
    {
        _source = source;
        _store = store;
        _logger = logger;
    }

    public override string Name => ToolName;

    public override string Description => WorksText.ToolFetchDescription;

    public override bool IsReadOnly => false;

    protected override AgentToolSchema Describe()
    {
        return AgentToolSchema.Build(schema => schema
            .Text(WorkArguments.Query, WorksText.ToolSourceUrlArgument));
    }

    public override string Preview(JsonElement arguments)
    {
        return Optional(arguments, WorkArguments.Query) is { } query
            ? WorksText.PreviewFetchSource(query)
            : string.Empty;
    }

    public override async ValueTask<object?> InvokeAsync(AgentToolCall call, CancellationToken token)
    {
        if (Optional(call.Arguments, WorkArguments.Query) is not { } query)
        {
            return new GenerationDiagnostic(GenerationCause.InvalidArguments) { Tool = Name, Detail = WorksText.StatusSourceBadUrl };
        }

        using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(token);

        budget.CancelAfter(TimeSpan.FromSeconds(TotalTimeoutSeconds));

        NovelBook? book;

        try
        {
            book = await WorkBookSource.ResolveAsync(_source, query, budget.Token);
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested && !token.IsCancellationRequested)
        {
            _logger.LogWarning("定位这本书超过了 {Seconds} 秒整体时限", TotalTimeoutSeconds);

            return new GenerationDiagnostic(GenerationCause.RequestTimeout) { Tool = Name, Limit = TotalTimeoutSeconds };
        }

        if (book is null)
        {
            return new GenerationDiagnostic(GenerationCause.NoResult) { Tool = Name, Detail = WorksText.StatusSourceLocateFailed };
        }

        if (_store.Fresh(call.WorkId, book.Title, TimeSpan.FromMinutes(ReuseWindowMinutes)) is { } reusable)
        {
            _logger.LogInformation(
                "《{Title}》刚抓过（{Count} 章），这次不重复抓，直接复用：{WorkId}",
                reusable.Title,
                reusable.Chapters.Count,
                call.WorkId);

            return WorksText.StatusSourceReused(reusable.Title, reusable.Chapters.Count);
        }

        IReadOnlyList<NovelChapterLink> picked = WorkChapterSampling.Pick(book.Chapters);
        List<WorkSourceChapter> fetched = [];
        int content = 0;

        foreach (NovelChapterLink link in picked)
        {
            if (content >= TotalBudget || budget.IsCancellationRequested)
            {
                break;
            }

            NovelChapter? chapter;

            try
            {
                chapter = await _source.TryFetchChapterAsync(link.Url, budget.Token);
            }
            catch (OperationCanceledException) when (budget.IsCancellationRequested && !token.IsCancellationRequested)
            {
                _logger.LogWarning("整体抓取超过 {Seconds} 秒，先用已抓到的 {Count} 章落盘", TotalTimeoutSeconds, fetched.Count);

                break;
            }

            if (chapter is null)
            {
                _logger.LogWarning("这一章没抓到，跳过：{Title}", link.Title);

                continue;
            }

            string body = chapter.Body.Length > PerChapterCap
                ? chapter.Body[..PerChapterCap]
                : chapter.Body;

            fetched.Add(new WorkSourceChapter(
                fetched.Count + 1,
                chapter.Title.Length > 0 ? chapter.Title : link.Title,
                body));

            content += body.Length;
        }

        if (fetched.Count == 0)
        {
            return new GenerationDiagnostic(budget.IsCancellationRequested && !token.IsCancellationRequested
                ? GenerationCause.RequestTimeout
                : GenerationCause.NoResult)
            {
                Tool = Name,
                Limit = budget.IsCancellationRequested && !token.IsCancellationRequested ? TotalTimeoutSeconds : 0,
                Detail = WorksText.StatusSourceFetchFailed
            };
        }

        WorkSourceBook stored = new(
            book.Title,
            book.Author,
            book.Genre,
            book.Words,
            book.Chapters.Count,
            WorkBookSource.ScopeSample);

        if (!_store.TryStore(call.WorkId, stored, fetched))
        {
            return new GenerationDiagnostic(GenerationCause.StorageFailure) { Tool = Name };
        }

        if (budget.IsCancellationRequested && !token.IsCancellationRequested)
        {
            return new GenerationDiagnostic(GenerationCause.RequestTimeout)
            {
                Tool = Name,
                Limit = TotalTimeoutSeconds,
                Detail = WorksText.StatusSourcePartial(book.Title, fetched.Count)
            };
        }

        return fetched.Count < picked.Count
            ? WorksText.StatusSourcePartial(book.Title, fetched.Count)
            : WorksText.StatusSourceFetched(book.Title, fetched.Count);
    }
}

public sealed class WorkRemoveTool : AgentTool
{
    public const string ToolName = "DeleteEntry";

    private readonly WorkStorage _storage;

    private readonly WorkRemovals _removals;

    private readonly WorkRevisions _revisions;

    private readonly WorkScope _scope;

    private readonly ILogger<WorkRemoveTool> _logger;

    public WorkRemoveTool(
        WorkStorage storage,
        WorkRemovals removals,
        WorkRevisions revisions,
        WorkScope scope,
        ILogger<WorkRemoveTool> logger)
    {
        _storage = storage;
        _removals = removals;
        _revisions = revisions;
        _scope = scope;
        _logger = logger;
    }

    public override string Name => ToolName;

    public override string Description => WorksText.ToolDeleteDescription;

    public override bool IsReadOnly => false;

    protected override AgentToolSchema Describe()
    {
        return AgentToolSchema.Build(schema => schema
            .Choice(
                WorkArguments.Domain,
                [.. WorkDomains.Indexed.Select(row => row.Key)],
                WorksText.ToolDeleteDomainArgument)
            .Text(WorkArguments.Entry, WorksText.ToolDeleteEntryArgument));
    }

    public override string Preview(JsonElement arguments)
    {
        if (Optional(arguments, WorkArguments.Domain) is not { } domainKey
            || Optional(arguments, WorkArguments.Entry) is not { } entryId)
        {
            return string.Empty;
        }

        return WorksText.PreviewDeleteEntry(WorkDomains.Find(domainKey)?.Name ?? domainKey, entryId);
    }

    public override async ValueTask<object?> InvokeAsync(AgentToolCall call, CancellationToken token)
    {
        if (Missing(call.Arguments).Count > 0)
        {
            return WorksText.StatusDeleteBadArguments;
        }

        string domainKey = Text(call.Arguments, WorkArguments.Domain);
        string entryId = Text(call.Arguments, WorkArguments.Entry);

        if (WorkDomains.Find(domainKey) is not { HasIndex: true } domain)
        {
            _logger.LogWarning("域 {DomainKey} 没有可删的条目", domainKey);

            return WorksText.StatusDeleteBadDomain;
        }

        if (Row(call.WorkId, domainKey, entryId) is not { } row)
        {
            _logger.LogWarning("要删的条目不在索引里：{DomainKey} {EntryId}", domainKey, entryId);

            return WorksText.StatusDeleteMissing(domain.Name, entryId);
        }

        string title = row.Title.Length > 0 ? row.Title : row.Id;

        WorkRemoval measured = await _removals.MeasureAsync(call.WorkId, domainKey, entryId, token);

        IReadOnlyList<WorkReferrer> referrers = await _removals.ReferrersAsync(
            call.WorkId,
            domainKey,
            entryId,
            token);

        if (referrers.Count > 0)
        {
            await Task.Run(() => _revisions.MarkDownstream(call.WorkId, domainKey, entryId, token), token);
        }

        WorkDetach detached = await _removals.RemoveAndDetachAsync(
            call.WorkId,
            domainKey,
            entryId,
            token);

        if (!detached.Removed)
        {
            return WorksText.StatusDeleteFailed(domain.Name, title);
        }

        _logger.LogInformation(
            "主对话删掉条目 {DomainKey} {EntryId}，摘掉 {Patched} 条上的悬空引用",
            domainKey,
            entryId,
            detached.Patched);

        _scope.Drop(call.WorkId, detached.Dropped);
        _scope.Touch(call.WorkId);

        return Spoken(domain.Name, title, measured, referrers, detached.Patched);
    }

    private WorkIndexEntry? Row(string workId, string domainKey, string entryId)
    {
        return _storage.Entries(workId, domainKey).FirstOrDefault(entry => entry.Id == entryId);
    }

    private static string Spoken(
        string domainName,
        string title,
        WorkRemoval measured,
        IReadOnlyList<WorkReferrer> referrers,
        int patched)
    {
        List<string> parts =
        [
            measured.Total > 1 || measured.Words > 0
                ? WorksText.SummaryDeleteScope(domainName, title, measured.Total, measured.Words)
                : WorksText.SummaryDeleteEntry(domainName, title)
        ];

        if (referrers.Count > 0 || patched > 0)
        {
            parts.Add(WorksText.SummaryDeleteReferrers(
                referrers.Count,
                patched,
                string.Join(
                    "；",
                    referrers.Select(referrer => WorksText.SummaryDeleteReferrer(
                        WorkDomains.Find(referrer.DomainKey)?.Name ?? referrer.DomainKey,
                        referrer.Title,
                        string.Join("、", referrer.Fields))))));
        }

        return string.Join(Environment.NewLine, parts);
    }
}
