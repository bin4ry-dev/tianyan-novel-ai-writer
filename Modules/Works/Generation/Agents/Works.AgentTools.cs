using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkDomainAgent : IAgentDomain
{
    private readonly WorkDomainRow _domain;

    private readonly WorkSchemas _schemas;

    private readonly WorkStorage _storage;

    private readonly WorkEntries _entries;

    private readonly WorkManuscript _manuscript;

    private readonly WorkInjection _injection;

    private readonly WorkReview _review;

    private readonly WorkDispatch _dispatch;

    private readonly WorkRewrite _rewrite;

    private readonly WorkPolish _polish;

    private readonly WorkEntityVectors _entityVectors;

    private readonly WorkRevisions _revisions;

    private readonly WorkSeal _seal;

    private readonly WorkScaleStore _scale;

    private readonly INotifier _notifier;

    private readonly Func<IAgentDomainSource> _domains;

    private readonly WorkScope _scope;

    private readonly WorkEntryWriter _writer;

    private readonly WorkWanted _wanted;

    private readonly WorkFieldReview _fields;

    private readonly WorkReferenceReview _integrity;

    private readonly WorkCastReview _cast;

    private readonly WorkDedup _dedup;

    private readonly WorkSlotReview _slots;

    private readonly WorkRequests _requests;

    private readonly WorkPlanSteps _steps;

    private readonly WorkSealDebts _debts;

    private readonly WorkAgentState _state;

    private readonly ILogger<WorkDomainAgent> _logger;

    public WorkDomainAgent(
        string domainKey,
        WorkSchemas schemas,
        WorkStorage storage,
        WorkStructure structure,
        WorkEntries entries,
        WorkManuscript manuscript,
        WorkInjection injection,
        WorkReview review,
        WorkDispatch dispatch,
        WorkRewrite rewrite,
        WorkPolish polish,
        WorkEntityVectors entityVectors,
        WorkRevisions revisions,
        WorkSeal seal,
        WorkScaleStore scale,
        INotifier notifier,
        Func<IAgentDomainSource> domains,
        WorkScope scope,
        IGenerationScope operations,
        ILogger<WorkDomainAgent> logger)
    {
        _domain = WorkDomains.Find(domainKey)
            ?? throw new ArgumentException($"未知的域键：{domainKey}", nameof(domainKey));

        _schemas = schemas;
        _storage = storage;
        _entries = entries;
        _manuscript = manuscript;
        _injection = injection;
        _review = review;
        _dispatch = dispatch;
        _rewrite = rewrite;
        _polish = polish;
        _entityVectors = entityVectors;
        _revisions = revisions;
        _seal = seal;
        _scale = scale;
        _notifier = notifier;
        _domains = domains;
        _scope = scope;
        _logger = logger;
        _state = new WorkAgentState(operations, storage, scope);

        WorkReferenceCanon canon = new(storage);

        _writer = new WorkEntryWriter(_domain, storage, structure, entries, canon, Taken, scale, logger);
        _wanted = new WorkWanted(storage, structure, entries, logger);
        _fields = new WorkFieldReview(_domain, schemas.Describe(_domain.Key));
        _integrity = new WorkReferenceReview(_domain, canon);
        _cast = new WorkCastReview(
            _domain,
            storage,
            entries,
            new WorkReferences(storage, entityVectors, entries));
        _dedup = new WorkDedup(_domain, storage, entityVectors);
        _slots = new WorkSlotReview(_domain, storage);
        _requests = new WorkRequests(_domain, storage);
        _steps = new WorkPlanSteps(_domain, storage, manuscript, injection, schemas, scale);
        _debts = new WorkSealDebts(_domain, storage, seal, schemas, domains, logger);
    }

    public string Key => _domain.Key;

    public string DisplayName => _schemas.Describe(_domain.Key);

    public string Instructions => _schemas.Instructions(_domain.Key);

    public string OutputContract => _schemas.OutputContract(_domain.Key);

    public IReadOnlyList<string> Requires => WorkAgentDomains.Requires(_domain.Key);

    public AgentScope Scope => AgentScope.Work;

    public AgentLane Lane => WorkAgentDomains.Lane(_domain.Key);

    public bool Searchable => WorkEntityProjection.Covers(_domain.Key);

    public int Batch => WorkAgentDomains.Batch(_domain.Key);

    public int Stride => WorkAgentDomains.Stride(_domain.Key);

    public JsonElement Slice(JsonElement arguments, int count, IReadOnlyList<string> produced)
    {
        return WorkPlaceholders.Slice(arguments, count, produced);
    }

    public async ValueTask<AgentPlanUnit?> NextAsync(
        string workId,
        AgentPlanStep step,
        AgentPlanTally tally,
        CancellationToken token)
    {
        return await _steps.NextAsync(workId, step, tally, token);
    }

    public AgentPlanStep Fit(string workId, AgentPlanStep step)
    {
        return _steps.Fit(workId, step);
    }

    public AgentPlanStep Fit(string workId, AgentPlanStep step, IReadOnlyList<AgentPlanStep> preceding, int done)
    {
        return _steps.Fit(workId, step, preceding, done);
    }

    public int Retries => _domain.Key switch
    {
        WorkDomains.ManuscriptKey => WorkLedgerThresholds.RewriteRounds,
        WorkDomains.PolishKey => WorkLedgerThresholds.PolishRounds,
        _ => WorkLedgerThresholds.StructuredRounds
    };

    public bool ResultViaTool =>
        _domain.Key is not WorkDomains.ManuscriptKey and not WorkDomains.PolishKey;

    public JsonElement InputSchema => _schemas.Input(_domain.Key);

    public JsonElement OutputSchema => _schemas.Output(_domain.Key);

    public async ValueTask<AgentPreparation> PrepareAsync(AgentDomainCall call, CancellationToken token)
    {
        AgentPreparation prepared = await _injection.PrepareAsync(_domain, call, token);

        Seed(call.WorkId, prepared, token);
        Begin(prepared);

        Remind(call.WorkId);

        await WantedAsync(prepared, token);

        if (await BlockedAsync(prepared, token) is { Length: > 0 } framed)
        {
            return new AgentPreparation(
                prepared.Call with { Arguments = Refused(prepared.Call.Arguments, framed) });
        }

        if (await _debts.PrepareAsync(prepared, token) is { Count: > 0 } debts)
        {
            prepared = prepared with { Debts = debts };
        }

        if (_domain.Key != WorkDomains.ManuscriptKey
            || prepared.Injection == AgentInjection.None
            || Chapter(prepared.Call) is not { } chapterId
            || Owed(call.WorkId, chapterId) is not { Length: > 0 } owed)
        {
            return prepared;
        }

        AgentPreparation debt = await _injection.PrepareAsync(
            _domain,
            call with { ScopeId = owed, Arguments = WorkPlaceholders.Scope(call.Arguments, owed) },
            token);

        if (debt.Injection == AgentInjection.None)
        {
            return prepared;
        }

        Seed(call.WorkId, debt, token);

        return prepared with { Debts = [.. prepared.Debts, debt with { Debts = [] }] };
    }

    private async ValueTask WantedAsync(AgentPreparation prepared, CancellationToken token)
    {
        if (_domain.Key != WorkDomains.OutlineKey
            || WorkInjection.Named(prepared.Call.Arguments, WorkArguments.Notice) is { Length: > 0 })
        {
            return;
        }

        WorkWantedResult built = await _wanted.BuildAsync(prepared.Call.WorkId, token);

        _seal.Declared(prepared.Call.WorkId, WorkDomains.CharacterKey, built.Declared);
    }

    private async ValueTask<string> BlockedAsync(AgentPreparation prepared, CancellationToken token)
    {
        if (_domain.Key != WorkDomains.OutlineKey
            || WorkInjection.Named(prepared.Call.Arguments, WorkArguments.Notice) is { Length: > 0 })
        {
            return string.Empty;
        }

        IReadOnlyList<AgentIssue> blocked = await Task.Run(
            () => _seal.Blocked(prepared.Call.WorkId),
            token);

        if (blocked.Count == 0)
        {
            return string.Empty;
        }

        string framed = string.Join("；", blocked.Select(WorkLedgerRules.Message));

        _logger.LogWarning("封口二拦下生成大纲，剧情装不进卷章框架：{Framed}", framed);

        return WorkGate.Say(_schemas.Notices.SealBlocked, framed);
    }

    private static JsonElement Refused(JsonElement arguments, string notice)
    {
        return WorkInjectionJson.Merge(
            arguments,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkArguments.Notice] = WorkPlaceholders.Word(notice)
            });
    }

    private string Owed(string workId, string chapterId)
    {
        WorkIndexEntry? chapter = _storage
            .Entries(workId, WorkDomains.ChapterKey)
            .FirstOrDefault(entry => entry.Id == chapterId);

        return chapter is null ? string.Empty : _injection.Owed(workId, chapter);
    }

    private void Begin(AgentPreparation prepared)
    {
        if (_domain.Key != WorkDomains.PolishKey
            || prepared.Injection == AgentInjection.None
            || Chapter(prepared.Call) is not { } chapterId
            || Source(prepared.Call.Arguments) is not { Length: > 0 } original)
        {
            return;
        }

        _manuscript.Polishing(prepared.Call.WorkId, chapterId, WorkManuscript.Words(original));
    }

    private void Seed(string workId, AgentPreparation prepared, CancellationToken token)
    {
        if (Chapter(prepared.Call) is not { } chapterId
            || prepared.Injection == AgentInjection.None
            || _manuscript.Standing(workId, chapterId) is not (WorkLedgerStanding.Pending
                or WorkLedgerStanding.Failed
                or WorkLedgerStanding.Stale)
            || _manuscript.Read(workId, chapterId) is not { Length: > 0 } prose)
        {
            return;
        }

        _state.Kept[Reviewed(workId, chapterId)] = prose;

        _ = token;
    }

    public async ValueTask<AgentReview> ReviewAsync(AgentDomainCall call, CancellationToken token)
    {
        if (_domain.Key != WorkDomains.ManuscriptKey && _domain.Key != WorkDomains.PolishKey)
        {
            AgentReview reviewed = await Task.Run(
                () =>
                {
                    AgentReview fields = _fields.Run(call);
                    IReadOnlyList<AgentIssue> dangling = _integrity.Run(call);
                    IReadOnlyList<AgentIssue> duplicates = _dedup.Run(call);
                    IReadOnlyList<AgentIssue> offstage = _cast.Run(call);
                    IReadOnlyList<AgentIssue> slotted = _slots.Run(call);

                    return dangling.Count == 0 && duplicates.Count == 0 && offstage.Count == 0 && slotted.Count == 0
                        ? fields
                        : new AgentReview(
                            fields.Passed && slotted.All(issue => issue.Severity != AgentIssueSeverity.Error),
                            [.. fields.Issues, .. dangling, .. duplicates, .. offstage, .. slotted]);
                },
                token);

            IReadOnlyList<AgentIssue> near = await _dedup.VectorAsync(call, token);

            return near.Count == 0 ? reviewed : new AgentReview(reviewed.Passed, [.. reviewed.Issues, .. near]);
        }

        if (Chapter(call) is not { } chapterId)
        {
            return AgentReview.Clean;
        }

        if (_domain.Key == WorkDomains.PolishKey)
        {
            return await Task.Run(() => Judge(call, chapterId), token);
        }

        return await Task.Run(
            () =>
            {
                WorkReviewResult result = _review.Run(
                    call.WorkId,
                    chapterId,
                    Prose(call.WorkId, chapterId, call.Generated));

                _state.Reviewed[Reviewed(call.WorkId, chapterId)] = result;

                return result.Review;
            },
            token);
    }

    public WorkReviewResult? Verdict(string workId, string chapterId)
    {
        return _state.Reviewed.TryGetValue(Reviewed(workId, chapterId), out WorkReviewResult? kept) ? kept : null;
    }

    public ValueTask<string> RetryAsync(AgentDomainCall call, AgentReview review, CancellationToken token)
    {
        if (_domain.Key == WorkDomains.PolishKey)
        {
            return ValueTask.FromResult(_rewrite.Repolish(review));
        }

        if (_domain.Key != WorkDomains.ManuscriptKey)
        {
            return ValueTask.FromResult(_rewrite.Refill(review));
        }

        if (Chapter(call) is not { } chapterId)
        {
            return ValueTask.FromResult(string.Empty);
        }

        bool kept = !WorkRewrite.Prose(review) && Carried(call.WorkId, chapterId);
        string asked = _rewrite.Ask(review, kept);

        if (asked.Length == 0 || !kept)
        {
            return ValueTask.FromResult(asked);
        }

        if (Verdict(call.WorkId, chapterId) is { Text.Length: > 0 } verdict)
        {
            _state.Kept[Reviewed(call.WorkId, chapterId)] = verdict.Text;
        }

        return ValueTask.FromResult(asked);
    }

    private bool Carried(string workId, string chapterId)
    {
        if (_state.Kept.TryGetValue(Reviewed(workId, chapterId), out string? standing) && standing.Length > 0)
        {
            return true;
        }

        return Verdict(workId, chapterId) is { Text.Length: > 0 };
    }

    private JsonElement Prose(string workId, string chapterId, JsonElement generated)
    {
        return _state.Kept.TryGetValue(Reviewed(workId, chapterId), out string? kept)
            ? WorkRewrite.Keep(generated, kept)
            : generated;
    }

    private AgentReview Judge(AgentDomainCall call, string chapterId)
    {
        string polished = WorkPolish.Strip(call.Generated);

        AgentReview verdict = _review.Polished(
            call.WorkId,
            chapterId,
            Source(call.Arguments),
            polished,
            Keeping(call.Arguments));

        _manuscript.Judged(
            call.WorkId,
            chapterId,
            verdict.Passed ? WorkPolishState.Running : WorkPolishState.Rejected,
            WorkManuscript.Words(polished),
            WorkPolish.Marked(verdict.Issues));

        return verdict;
    }

    private static string Source(JsonElement arguments)
    {
        return WorkOutput.Text(arguments, WorkArguments.Source) ?? string.Empty;
    }

    private static IReadOnlyList<string> Keeping(JsonElement arguments)
    {
        return WorkOutput.Text(arguments, WorkArguments.Keep) is { Length: > 0 } keep
            ? keep.Split('、', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
    }

    private static IReadOnlyList<string> Failing(AgentReview review)
    {
        return
        [
            .. review.Issues
                .Where(issue => issue.Severity == AgentIssueSeverity.Error)
                .Select(issue => issue.RuleKey)
                .Distinct(StringComparer.Ordinal)
        ];
    }

    private async ValueTask BookAsync(string workId, string chapterId, string prose, CancellationToken token)
    {
        if (Verdict(workId, chapterId) is not { } verdict)
        {
            return;
        }

        if (!verdict.Passed)
        {
            _manuscript.Mark(workId, chapterId, WorkLedgerStanding.Failed);

            return;
        }

        WorkDispatchResult booked = await _dispatch.RunAsync(
            workId,
            chapterId,
            verdict.Canonical.Changes,
            prose,
            verdict.Review.Issues,
            verdict.Canonical.Appended,
            token);

        _state.Reviewed.TryRemove(Reviewed(workId, chapterId), out _);
        _state.Kept.TryRemove(Reviewed(workId, chapterId), out _);
        _manuscript.Mark(workId, chapterId, WorkLedgerStanding.Booked);

        _logger.LogInformation(
            "章节 {ChapterId} 的变更入账：{Records} 条，另刷新 {Overdue} 条逾期，存档 {Archived} 份，记下 {Issues} 条问题",
            chapterId,
            booked.Records,
            booked.Overdue,
            booked.Archived,
            booked.Issues);
    }

    private (string Work, string Operation, string Entry) Reviewed(string workId, string chapterId)
    {
        return _state.Key(workId, chapterId);
    }

    private static string? Chapter(AgentDomainCall call)
    {
        return WorkInjection.Chapter(call);
    }

    public string Preview(string workId, JsonElement arguments)
    {
        return _requests.Preview(workId, arguments);
    }

    public string ComposeRequest(JsonElement arguments)
    {
        return WorkRequests.Compose(arguments, _schemas.Lines);
    }

    public ValueTask<IReadOnlyList<AgentEntryRef>> ListAsync(
        string workId,
        string? scopeId,
        CancellationToken token)
    {
        string carrier = _domain.HasIndex ? _domain.Key : _domain.ParentKey ?? _domain.Key;

        IEnumerable<WorkIndexEntry> rows = _storage.Entries(workId, carrier);

        if (!string.IsNullOrEmpty(scopeId) && WorkDomains.Find(carrier)?.ParentKey is not null)
        {
            rows = rows.Where(entry => entry.ParentId == scopeId);
        }

        return ValueTask.FromResult<IReadOnlyList<AgentEntryRef>>(
        [
            .. rows.Select(entry => new AgentEntryRef(_domain.Key, entry.Id, entry.Title)
            {
                Category = _domain.Key == WorkDomains.PolishKey
                    ? (entry.Polish?.State ?? WorkPolishState.None).ToString()
                    : entry.CategoryKey ?? string.Empty
            })
        ]);
    }

    public async ValueTask<IReadOnlyList<AgentEntryRef>> SearchAsync(
        string workId,
        string query,
        int limit,
        CancellationToken token)
    {
        return (await SearchDetailedAsync(workId, query, limit, token)).Entries;
    }

    public async ValueTask<AgentSearchResult> SearchDetailedAsync(
        string workId,
        string query,
        int limit,
        CancellationToken token)
    {
        if (!_domain.HasIndex || !WorkEntityProjection.Covers(_domain.Key) || query.Length == 0 || limit <= 0)
        {
            return new([]) { Diagnostic = new(GenerationCause.InvalidArguments) { Tool = GenerationTools.Search } };
        }

        WorkEntitySearch searched = await _entityVectors.SearchTextDetailedAsync(
            workId,
            _domain.Key,
            query,
            limit,
            token);

        if (searched.Diagnostic is { } diagnostic)
        {
            return new([]) { Diagnostic = diagnostic };
        }

        Dictionary<string, WorkIndexEntry> byId = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry entry in _storage.Entries(workId, _domain.Key))
        {
            byId[entry.Id] = entry;
        }

        List<AgentEntryRef> found = [];

        foreach (WorkEntityHit hit in searched.Hits)
        {
            if (byId.TryGetValue(hit.Entry, out WorkIndexEntry? row))
            {
                found.Add(new AgentEntryRef(_domain.Key, row.Id, row.Title)
                {
                    Category = row.CategoryKey ?? string.Empty
                });
            }
        }

        return new(found)
        {
            Diagnostic = found.Count == 0 ? new(GenerationCause.NoResult) { Tool = GenerationTools.Search } : null
        };
    }

    public async ValueTask<JsonElement?> ReadAsync(string workId, string entryId, CancellationToken token)
    {
        if (_domain.Key == WorkDomains.PolishKey)
        {
            return _storage
                .Entries(workId, WorkDomains.ChapterKey)
                .FirstOrDefault(entry => entry.Id == entryId) is { } chapter
                    ? WorkPolish.Report(chapter, _schemas.Notices)
                    : null;
        }

        if (!_domain.HasIndex)
        {
            string body = await _manuscript.ReadAsync(workId, entryId, token);

            return body.Length == 0 ? null : WorkOutput.Wrap(body);
        }

        IReadOnlyDictionary<string, JsonElement> fields = await _entries.ReadAsync(
            workId,
            _domain.Key,
            entryId,
            token);

        _state.Seen[Seen(workId, entryId)] = fields;

        return fields.Count == 0 ? null : WorkOutput.Pack(fields);
    }

    private IReadOnlyDictionary<string, JsonElement>? Taken(string workId, string entryId)
    {
        return _state.Seen.TryRemove(Seen(workId, entryId), out IReadOnlyDictionary<string, JsonElement>? fields)
            ? fields
            : null;
    }

    private (string Work, string Operation, string Entry) Seen(string workId, string entryId)
    {
        return _state.Key(workId, entryId);
    }

    public void Complete(string workId, string operationId)
    {
        _state.Complete(workId, operationId);
    }

    public async ValueTask<AgentDomainCall> WriteAsync(AgentDomainCall call, CancellationToken token)
    {
        if (_domain.Key == WorkDomains.PolishKey)
        {
            return await SavePolishAsync(call, token);
        }

        if (!_domain.HasIndex)
        {
            return await SaveManuscriptAsync(call, token);
        }

        HashSet<string> before = Existing(call.WorkId);

        AgentDomainCall written = await _writer.SaveAsync(call, token);

        await EmbedAsync(written, token);

        if (!WorkSealing.Patching(call.Arguments))
        {
            await ReviseAsync(call.WorkId, written, before, token);
        }

        if (call.Revises)
        {
            await AlignAsync(call);
            AnnounceWritten(written);

            return written;
        }

        await SettleAsync(call, token);

        AgentDomainCall settled = Nudged(written);
        AnnounceWritten(written);

        return settled;
    }

    private void AnnounceWritten(AgentDomainCall written)
    {
        string[] entryIds = [.. written.Entries
            .Select(entry => entry.EntryId)
            .Where(entryId => entryId.Length > 0)
            .Distinct(StringComparer.Ordinal)];

        if (entryIds.Length == 0)
        {
            return;
        }

        foreach (Exception failure in _scope.Written(written.WorkId, _domain.Key, entryIds))
        {
            _logger.LogWarning(failure, "条目刷新通知没能送出：{DomainKey} {WorkId}", _domain.Key, written.WorkId);
        }
    }

    private async ValueTask AlignAsync(AgentDomainCall call)
    {
        if (WorkSealing.Aligned(_domain.Key, call.Arguments) is not { } aligned)
        {
            return;
        }

        await Task.Run(() => _seal.Align(call.WorkId, aligned), CancellationToken.None);

        _logger.LogInformation(
            "域 {DomainKey} 对上游 {UpstreamKey} 的 {Count} 条变动已经对齐，水位跟着记上",
            _domain.Key,
            aligned.UpstreamKey,
            aligned.EntryIds.Count);
    }

    private void Remind(string workId)
    {
        if (_domain.Key != WorkDomains.PlotKey
            || _storage.Entries(workId, WorkDomains.PlotKey).Count > 0
            || _scale.Reminded(workId))
        {
            return;
        }

        _scale.Remind(workId);

        _notifier.Show(
            NotificationLevel.Information,
            WorksPlanText.NoticeScaleRemindTitle,
            WorksPlanText.NoticeScaleRemind);

        _logger.LogInformation("作品 {WorkId} 第一次生成剧情，提醒作者趁现在补实体", workId);
    }

    private AgentDomainCall Nudged(AgentDomainCall written)
    {
        List<AgentIssue> issues = [];

        if (_domain.Key is WorkDomains.AnalysisKey or WorkDomains.MaterialKey
            && _scale.Read(written.WorkId) is not ({ IsPlanned: true } or { Refused: true }))
        {
            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.ScaleUnplanned));
        }

        if (_domain.Key == WorkDomains.PlotKey)
        {
            foreach (WorkShortfall shortfall in _seal.Shortfalls(written.WorkId))
            {
                issues.Add(WorkLedgerRules.Issue(
                    WorkLedgerRules.ScaleShortfall,
                    WorkDomains.Find(shortfall.DomainKey)?.Name ?? shortfall.DomainKey,
                    WorkAllocation.Count(shortfall.Counted),
                    WorkAllocation.Count(shortfall.Floor),
                    WorkAllocation.Count(shortfall.Ceiling)));
            }
        }

        if (_domain.Key == WorkDomains.OutlineKey && !_scale.Planned(written.WorkId))
        {
            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.ScaleUnframed));
        }

        return issues.Count == 0
            ? written
            : written with { Issues = [.. written.Issues, .. issues] };
    }

    private async ValueTask SettleAsync(AgentDomainCall call, CancellationToken token)
    {
        if (_domain.Key is not (WorkDomains.PlotKey or WorkDomains.OutlineKey)
            || WorkSealing.Patching(call.Arguments))
        {
            return;
        }

        await Task.Run(() => _seal.Settle(call.WorkId), token);
    }

    private HashSet<string> Existing(string workId)
    {
        HashSet<string> ids = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry entry in _storage.Entries(workId, _domain.Key))
        {
            ids.Add(entry.Id);
        }

        return ids;
    }

    private async ValueTask ReviseAsync(
        string workId,
        AgentDomainCall written,
        HashSet<string> before,
        CancellationToken token)
    {
        List<string> edited = [.. written.Entries
            .Select(entry => entry.EntryId)
            .Where(before.Contains)];

        if (edited.Count == 0)
        {
            return;
        }

        await Task.Run(
            () =>
            {
                foreach (string entryId in edited)
                {
                    _revisions.MarkDownstream(workId, _domain.Key, entryId, token);
                }
            },
            token);
    }

    private async ValueTask EmbedAsync(AgentDomainCall written, CancellationToken token)
    {
        if (!WorkEntityProjection.Covers(_domain.Key) || written.Entries.Count == 0)
        {
            return;
        }

        await _entityVectors.IndexManyAsync(
            written.WorkId,
            _domain.Key,
            [.. written.Entries.Select(entry => entry.EntryId)],
            token);
    }

    private async ValueTask<AgentDomainCall> SavePolishAsync(AgentDomainCall call, CancellationToken token)
    {
        if (Chapter(call) is not { } chapterId)
        {
            _logger.LogWarning("润色要一个合法的章节标识才落得下去：{ScopeId}", call.ScopeId);

            return call;
        }

        if (Source(call.Arguments) is not { Length: > 0 } original)
        {
            _logger.LogWarning("章节 {ChapterId} 的待润正文没有备出来，这一次不落盘", chapterId);

            return call;
        }

        WorkPolishResult polished = await Task.Run(
            () => _polish.Run(
                call.WorkId,
                chapterId,
                original,
                Keeping(call.Arguments),
                call.Generated),
            token);

        if (!polished.Landed)
        {
            _logger.LogWarning(
                "章节 {ChapterId} 的润色没有可落盘的改写，原稿照旧：{Rules}",
                chapterId,
                string.Join("，", polished.Issues.Select(issue => issue.RuleKey).Distinct(StringComparer.Ordinal)));

            _manuscript.Judged(
                call.WorkId,
                chapterId,
                WorkPolishState.Rejected,
                WorkManuscript.Words(WorkPolish.Strip(call.Generated)),
                WorkPolish.Marked(polished.Issues));

            return call;
        }

        WorkLedgerStanding standing = _manuscript.Standing(call.WorkId, chapterId);

        if (!await _manuscript.TryWriteAsync(call.WorkId, chapterId, polished.Prose, token,
            expectedFrame: WorkInjection.Named(call.Arguments, WorkArguments.FrameStamp) ?? string.Empty))
        {
            AgentIssue unwritten = WorkLedgerRules.Issue(WorkLedgerRules.PolishWriteFailed);

            _manuscript.Judged(
                call.WorkId,
                chapterId,
                WorkPolishState.Rejected,
                WorkManuscript.Words(polished.Prose),
                WorkPolish.Marked([unwritten]));

            return call with { Issues = [unwritten] };
        }

        if (standing == WorkLedgerStanding.Booked)
        {
            _manuscript.Mark(call.WorkId, chapterId, standing);
        }

        _manuscript.Judged(
            call.WorkId,
            chapterId,
            WorkPolishState.Polished,
            WorkManuscript.Words(polished.Prose),
            []);

        await _dispatch.ReindexAsync(call.WorkId, chapterId, polished.Prose, token);

        _logger.LogInformation("章节 {ChapterId} 的润色已写回正文", chapterId);

        AgentDomainCall written = call with { Entries = [Carded(call.WorkId, chapterId)] };
        AnnounceWritten(written);

        return written;
    }

    private AgentEntryRef Carded(string workId, string chapterId)
    {
        WorkIndexEntry? chapter = _storage
            .Entries(workId, WorkDomains.ChapterKey)
            .FirstOrDefault(entry => entry.Id == chapterId);

        return new AgentEntryRef(_domain.Key, chapterId, chapter?.Title ?? chapterId);
    }

    private async ValueTask<AgentDomainCall> SaveManuscriptAsync(AgentDomainCall call, CancellationToken token)
    {
        string? chapterId = Chapter(call);

        if (chapterId is null)
        {
            _logger.LogWarning(
                "正文要一个合法的章节标识才写得下去：{ScopeId}",
                WorkOutput.Text(call.Arguments, WorkArguments.Scope) ?? call.ScopeId);

            return call;
        }

        string body = WorkOutput.Written(Prose(call.WorkId, chapterId, call.Generated));

        if (body.Trim().Length == 0)
        {
            _logger.LogWarning("正文是空的，不写盘：{ChapterId}", chapterId);

            return call;
        }

        if (Verdict(call.WorkId, chapterId) is { Passed: false } refused)
        {
            _logger.LogWarning(
                "章节 {ChapterId} 没过校验，正文不写盘：{Rules}",
                chapterId,
                string.Join("，", Failing(refused.Review)));

            return call;
        }

        if (!await _manuscript.TryWriteAsync(call.WorkId, chapterId, body, token, unpolish: true,
            expectedFrame: WorkInjection.Named(call.Arguments, WorkArguments.FrameStamp) ?? string.Empty))
        {
            return call;
        }

        await BookAsync(call.WorkId, chapterId, body, token);

        AgentDomainCall written = call with { Entries = [Carded(call.WorkId, chapterId)] };
        AnnounceWritten(written);

        return written;
    }
}
