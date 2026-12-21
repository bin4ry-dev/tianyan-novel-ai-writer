using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Icons;

namespace TY.Framework.UI.Chat;

public enum ChatBubbleKind
{
    User,
    Assistant,
    Reasoning,
    Domain,
    Tool,
    Search,
    Approval,
    Progress,
    Issue,
    Skeleton
}

public enum ChatBubbleTone
{
    Notice,
    Warning,
    Danger
}

public sealed record ChatNotice(string Header, string Body, ChatBubbleTone Tone);

public sealed partial class ChatEntry : ObservableObject
{
    private readonly Func<ChatEntry, CancellationToken, Task>? _open;

    private readonly Func<ChatEntry, CancellationToken, Task>? _act;

    public ChatEntry(
        string domainKey,
        string entryId,
        string title,
        string iconKey,
        Func<ChatEntry, CancellationToken, Task>? open = null,
        string actionLabel = "",
        Func<ChatEntry, CancellationToken, Task>? act = null)
    {
        DomainKey = domainKey;
        EntryId = entryId;
        Title = title;
        IconKey = iconKey;
        _open = open;
        _act = act;
        ActionLabel = actionLabel;
    }

    public string DomainKey { get; }

    public string EntryId { get; }

    public string Title { get; }

    public string IconKey { get; }

    public string ActionLabel { get; }

    public bool HasAction => _act is not null && ActionLabel.Length > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ActCommand))]
    private bool _isActing;

    [RelayCommand]
    public Task OpenAsync(CancellationToken token)
    {
        return _open?.Invoke(this, token) ?? Task.CompletedTask;
    }

    private bool CanAct()
    {
        return HasAction && !IsActing;
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task ActAsync(CancellationToken token)
    {
        if (_act is null)
        {
            return;
        }

        IsActing = true;

        try
        {
            await _act(this, token);
        }
        finally
        {
            IsActing = false;
        }
    }
}

public sealed partial class ChatBubble : ObservableObject
{
    public const int MergeWindowMilliseconds = 50;

    private const string Divider = " · ";

    private StringBuilder? _pending;

    private StringBuilder? _spoken;

    private StringBuilder Pending => _pending ??= new StringBuilder(Body);

    private StringBuilder Spoken => _spoken ??= new StringBuilder();

    private readonly TimeProvider _clock;

    private DateTimeOffset? _glimpsed;

    private readonly Func<ChatBubble, bool, GenerationApprovalScope, CancellationToken, Task>? _answer;

    private readonly Func<GenerationApprovalScope, bool>? _confirmScope;

    private readonly DateTimeOffset _started;

    private DateTimeOffset _notified;

    private int _entryGroupIndex;

    private int _entryGroupSize = int.MaxValue;

    public ChatBubble(
        ChatBubbleKind kind,
        TimeProvider clock,
        string header = "",
        string body = "",
        string callId = "",
        Func<ChatBubble, bool, GenerationApprovalScope, CancellationToken, Task>? answer = null,
        DateTimeOffset? started = null,
        bool busy = false,
        Func<GenerationApprovalScope, bool>? confirmScope = null)
    {
        Kind = kind;
        _clock = clock;
        _header = header;
        CallId = callId;
        _answer = answer;
        _confirmScope = confirmScope;
        _started = started ?? clock.GetUtcNow();
        _notified = _started;
        _isBusy = busy;

        _body = body;
    }

    public DateTimeOffset Started => _started;

    public ChatBubbleKind Kind { get; }

    public string CallId { get; }

    public string Id { get; set; } = string.Empty;

    public bool CanCopy { get; init; }

    public bool CanDelete { get; init; }

    [ObservableProperty]
    private bool _showsName = true;

    public IReadOnlyList<string> Mentions { get; init; } = [];

    public ChatBubbleTone Tone { get; init; } = ChatBubbleTone.Danger;

    public bool Actionable => CanCopy || CanDelete;

    private ObservableCollection<ChatEntry>? _entries;

    private ObservableCollection<ChatEntry>? _visibleEntries;

    public ObservableCollection<ChatEntry> Entries
    {
        get
        {
            if (_entries is null)
            {
                _entries = [];
                _entries.CollectionChanged += OnEntriesChanged;
            }

            return _entries;
        }
    }

    public ObservableCollection<ChatEntry> VisibleEntries => _visibleEntries ??= [];

    public string BatchLabel { get; init; } = string.Empty;

    public Func<ChatBubble, CancellationToken, Task>? Batched { get; init; }

    public bool HasBatch => Batched is not null && BatchLabel.Length > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BatchCommand))]
    private bool _isBatching;

    private bool CanBatch()
    {
        return HasBatch && !IsBatching;
    }

    [RelayCommand(CanExecute = nameof(CanBatch))]
    private async Task BatchAsync(CancellationToken token)
    {
        if (Batched is null)
        {
            return;
        }

        IsBatching = true;

        try
        {
            await Batched(this, token);
        }
        finally
        {
            IsBatching = false;
        }
    }

    private ObservableCollection<ChatNotice>? _notices;

    public ObservableCollection<ChatNotice> Notices => _notices ??= [];

    public bool Gathers { get; init; }

    public void AddNotice(ChatNotice notice)
    {
        Notices.Add(notice);

        Pending.Clear();

        foreach (ChatNotice listed in Notices)
        {
            if (Pending.Length > 0)
            {
                Pending.Append(Environment.NewLine);
            }

            Pending.Append(listed.Body);
        }

        Body = Pending.ToString();
        _pending = null;
    }

    private ObservableCollection<ChatStep>? _steps;

    private ObservableCollection<ChatTodo>? _todos;

    public ObservableCollection<ChatStep> Steps => _steps ??= [];

    public ObservableCollection<ChatTodo> Todos => _todos ??= [];

    public bool HasTodos => Todos.Count > 0;

    public ChatTodo? Standing { get; private set; }

    public bool HasStanding => Standing is not null;

    public void Retodo(IEnumerable<ChatTodo> todos)
    {
        Todos.Clear();

        foreach (ChatTodo todo in todos)
        {
            Todos.Add(todo);
        }

        Restanding();
    }

    public void Restanding()
    {
        Standing = Running() ?? Halted();

        OnPropertyChanged(nameof(HasTodos));
        OnPropertyChanged(nameof(Standing));
        OnPropertyChanged(nameof(HasStanding));
    }

    private ChatTodo? Running()
    {
        foreach (ChatTodo todo in Todos)
        {
            if (todo.State == AgentPlanLineState.Running)
            {
                return todo;
            }
        }

        return null;
    }

    private ChatTodo? Halted()
    {
        foreach (ChatTodo todo in Todos)
        {
            if (todo.State == AgentPlanLineState.Stopped)
            {
                return todo;
            }
        }

        return null;
    }

    public int EntryGroupCount => Entries.Count == 0
        ? 0
        : 1 + (Entries.Count - 1) / _entryGroupSize;

    public bool HasEntryGroups => EntryGroupCount > 1;

    public string EntryGroupStatus => HasEntryGroups
        ? ChatText.SummaryEntryGroup(_entryGroupIndex + 1, EntryGroupCount)
        : string.Empty;

    public bool CanPreviousGroup => _entryGroupIndex > 0;

    public bool CanNextGroup => _entryGroupIndex + 1 < EntryGroupCount;

    public void SetEntryGroupSize(int size)
    {
        if (size <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size));
        }

        _entryGroupSize = size;

        RefreshEntryGroup();
    }

    public void AddEntries(IEnumerable<ChatEntry> entries)
    {
        Entries.CollectionChanged -= OnEntriesChanged;

        try
        {
            foreach (ChatEntry entry in entries)
            {
                Entries.Add(entry);
            }
        }
        finally
        {
            Entries.CollectionChanged += OnEntriesChanged;
            RefreshEntryGroup();
        }
    }

    [RelayCommand(CanExecute = nameof(CanPreviousGroup))]
    private void PreviousGroup()
    {
        ChangeGroup(_entryGroupIndex - 1);
    }

    [RelayCommand(CanExecute = nameof(CanNextGroup))]
    private void NextGroup()
    {
        ChangeGroup(_entryGroupIndex + 1);
    }

    private void ChangeGroup(int groupIndex)
    {
        if (groupIndex < 0 || groupIndex >= EntryGroupCount || groupIndex == _entryGroupIndex)
        {
            return;
        }

        _entryGroupIndex = groupIndex;

        RefreshEntryGroup();
    }

    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        RefreshEntryGroup();
    }

    private void RefreshEntryGroup()
    {
        int groupCount = EntryGroupCount;

        if (_entryGroupIndex >= groupCount)
        {
            _entryGroupIndex = Math.Max(0, groupCount - 1);
        }

        VisibleEntries.Clear();

        if (groupCount > 0)
        {
            int start = _entryGroupIndex * _entryGroupSize;
            int end = Math.Min(start + _entryGroupSize, Entries.Count);

            for (int index = start; index < end; index++)
            {
                VisibleEntries.Add(Entries[index]);
            }
        }

        OnPropertyChanged(nameof(EntryGroupCount));
        OnPropertyChanged(nameof(HasEntryGroups));
        OnPropertyChanged(nameof(EntryGroupStatus));
        PreviousGroupCommand.NotifyCanExecuteChanged();
        NextGroupCommand.NotifyCanExecuteChanged();
    }

    public bool IsUser => Kind == ChatBubbleKind.User;

    public bool Folds => Kind is ChatBubbleKind.Reasoning
        or ChatBubbleKind.Domain
        or ChatBubbleKind.Tool
        or ChatBubbleKind.Search;

    public int Notifications { get; private set; }

    public bool HadThinking { get; private set; }

    public bool WithheldThinking { get; private set; }

    public int WaitedSeconds { get; private set; }

    public bool Unthought
    {
        get
        {
            if (HadThinking || WithheldThinking)
            {
                return false;
            }

            foreach (ChatStep step in Steps)
            {
                if (step.IsNote && !step.Plain)
                {
                    return false;
                }
            }

            return true;
        }
    }

    public void MarkThinking()
    {
        HadThinking = true;
    }

    public bool Withhold(string notice, int seconds)
    {
        if (!Unthought)
        {
            return false;
        }

        WithheldThinking = true;
        WaitedSeconds = Math.Max(0, seconds);

        Steps.Insert(
            0,
            new ChatStep(
                ChatStepKind.Note,
                header: ChatText.Thought,
                body: notice,
                clock: _clock,
                iconKey: IconKeys.Think));

        return true;
    }

    public ChatStepSlot Call(string label, string body, bool busy, string iconKey = "", string? asked = null)
    {
        ChatStep step = Joined(ChatStepKind.Tool, label) ?? Opened(ChatStep.Called(label, iconKey));

        return new ChatStepSlot(step, step.Join([], body, busy, asked));
    }

    public ChatStepSlot Search(IReadOnlyList<string> keywords, string body, bool busy, string iconKey = "")
    {
        ChatStep step = Joined(ChatStepKind.Search, string.Empty) ?? Opened(ChatStep.Searched(iconKey));

        return new ChatStepSlot(step, step.Join(keywords, body, busy));
    }

    private ChatStep? Joined(ChatStepKind kind, string label)
    {
        return Steps.Count > 0 && Steps[^1].Joins(kind, label) ? Steps[^1] : null;
    }

    private ChatStep Opened(ChatStep step)
    {
        Steps.Add(step);

        return step;
    }

    [ObservableProperty]
    private string _header;

    [ObservableProperty]
    private string _body = string.Empty;

    [ObservableProperty]
    private string _action = string.Empty;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private string _markdown = string.Empty;

    [ObservableProperty]
    private string _tail = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApproveCurrentCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApproveGlobalCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApprovePermanentCommand))]
    [NotifyCanExecuteChangedFor(nameof(RejectCommand))]
    private bool _isAnswered;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _moreOpen;

    private string _liveSource = string.Empty;

    private StringBuilder? _streamedFrom;

    private int _streamedAt = -1;

    private StringBuilder? _glimpsedFrom;

    private int _glimpsedAt = -1;

    public string Live => _liveSource.Trim();

    [ObservableProperty]
    private bool _hasLive;

    [ObservableProperty]
    private string _liveMarkdown = string.Empty;

    [ObservableProperty]
    private string _liveTail = string.Empty;

    public bool Speaking => _spoken is { Length: > 0 };

    public void Speak(string delta)
    {
        if (delta.Length == 0)
        {
            return;
        }

        Spoken.Append(delta);

        DateTimeOffset now = _clock.GetUtcNow();

        if (_glimpsed is { } last && (now - last).TotalMilliseconds < MergeWindowMilliseconds)
        {
            return;
        }

        _glimpsed = now;

        Glimpse();
    }

    public string Hush()
    {
        string spoken = _spoken?.ToString() ?? string.Empty;

        _spoken = null;
        _glimpsed = null;
        _glimpsedFrom = null;
        _glimpsedAt = -1;

        _liveSource = string.Empty;
        HasLive = false;
        LiveMarkdown = string.Empty;
        LiveTail = string.Empty;

        return spoken;
    }

    private void Glimpse()
    {
        StringBuilder source = Spoken;
        string spoken = source.ToString();

        if (!ReferenceEquals(_glimpsedFrom, source))
        {
            _glimpsedFrom = source;
            _glimpsedAt = -1;
        }

        int settled = ChatSeams.Settled(spoken, Math.Max(0, _glimpsedAt));

        _liveSource = spoken;
        HasLive = !string.IsNullOrWhiteSpace(spoken);

        if (settled < 0)
        {
            LiveMarkdown = string.Empty;
            LiveTail = spoken;

            return;
        }

        if (settled != _glimpsedAt)
        {
            LiveMarkdown = spoken[..settled];
            _glimpsedAt = settled;
        }

        LiveTail = spoken[settled..];
    }

    public void Append(string delta)
    {
        if (delta.Length == 0)
        {
            return;
        }

        Pending.Append(delta);

        DateTimeOffset now = _clock.GetUtcNow();

        if ((now - _notified).TotalMilliseconds < MergeWindowMilliseconds)
        {
            return;
        }

        _notified = now;

        Publish();
    }

    public void Finish()
    {
        Publish();

        _pending = null;
        _streamedFrom = null;
        _streamedAt = -1;
        IsBusy = false;

        if (Kind == ChatBubbleKind.Assistant)
        {
            Markdown = Body;
            Tail = string.Empty;
        }
    }

    public void Reasoned()
    {
        Publish();

        _pending = null;
        IsBusy = false;
        IsExpanded = false;

        int thinking = 0;
        int calls = 0;
        List<string> parts = [];

        foreach (ChatStep step in Steps)
        {
            step.Done();

            if (step.Kind == ChatStepKind.Note)
            {
                thinking += step.Seconds;
            }
            else
            {
                calls += step.Calls;
            }
        }

        if (WithheldThinking && !HadThinking)
        {
            parts.Add(ChatText.SummaryWaited(WaitedSeconds));
        }
        else if (HadThinking && (thinking > 0 || calls == 0))
        {
            parts.Add(ChatText.SummaryReasoned(thinking));
        }

        if (calls > 0)
        {
            parts.Add(ChatText.SummaryActed(calls));
        }

        Header = parts.Count > 0 ? string.Join(Divider, parts) : ChatText.SummaryReasoned(thinking);
    }

    [RelayCommand(CanExecute = nameof(CanAnswer))]
    private Task ApproveAsync(CancellationToken token)
    {
        return AnswerAsync(true, GenerationApprovalScope.Once, token);
    }

    [RelayCommand(CanExecute = nameof(CanAnswer))]
    private Task ApproveCurrentAsync(CancellationToken token)
    {
        return ConfirmAsync(GenerationApprovalScope.Current, token);
    }

    [RelayCommand(CanExecute = nameof(CanAnswer))]
    private Task ApproveGlobalAsync(CancellationToken token)
    {
        return ConfirmAsync(GenerationApprovalScope.Global, token);
    }

    [RelayCommand(CanExecute = nameof(CanAnswer))]
    private Task ApprovePermanentAsync(CancellationToken token)
    {
        return ConfirmAsync(GenerationApprovalScope.Permanent, token);
    }

    [RelayCommand(CanExecute = nameof(CanAnswer))]
    private Task RejectAsync(CancellationToken token)
    {
        return AnswerAsync(false, GenerationApprovalScope.Once, token);
    }

    private Task ConfirmAsync(GenerationApprovalScope scope, CancellationToken token)
    {
        MoreOpen = false;

        if (_confirmScope is not null && !_confirmScope(scope))
        {
            return Task.CompletedTask;
        }

        return AnswerAsync(true, scope, token);
    }

    private bool CanAnswer()
    {
        return _answer is not null && !IsAnswered;
    }

    private async Task AnswerAsync(bool approved, GenerationApprovalScope scope, CancellationToken token)
    {
        if (_answer is null || IsAnswered)
        {
            return;
        }

        IsAnswered = true;
        MoreOpen = false;
        Header = approved ? ChatText.StatusApproved : ChatText.StatusRejected;

        await _answer(this, approved, scope, token);
    }

    private void Publish()
    {
        string merged = _pending?.ToString() ?? Body;

        if (merged == Body)
        {
            return;
        }

        Notifications++;
        Body = merged;

        if (Kind == ChatBubbleKind.Assistant)
        {
            Stream(merged);
        }
    }

    private void Stream(string merged)
    {
        if (!ReferenceEquals(_streamedFrom, _pending))
        {
            _streamedFrom = _pending;
            _streamedAt = -1;
        }

        int settled = ChatSeams.Settled(merged, Math.Max(0, _streamedAt));

        if (settled < 0)
        {
            Tail = merged;

            return;
        }

        if (settled != _streamedAt)
        {
            Markdown = merged[..settled];
            _streamedAt = settled;
        }

        Tail = merged[settled..];
    }
}
