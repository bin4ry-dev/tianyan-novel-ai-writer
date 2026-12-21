using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Text;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public sealed record ConversationPayload(
    string Spoken,
    IReadOnlyList<GenerationReference> References,
    IReadOnlyList<GenerationAttachment> Attachments);

public sealed class ConversationComposer
{
    private readonly WorkSessions _sessions;

    private readonly WorkTreeBuilder _builder;

    private readonly IDocumentPicker _picker;

    private readonly IConfirm _confirm;

    private string _draftWork = string.Empty;

    private string _draftSession = string.Empty;

    public ConversationComposer(
        WorkSessions sessions,
        WorkTreeBuilder builder,
        IDocumentPicker picker,
        IConfirm confirm,
        WorkScope scope,
        ILogger logger)
    {
        _sessions = sessions;
        _builder = builder;
        _picker = picker;
        _confirm = confirm;
        Drafts = new ConversationDrafts(sessions, scope, logger);
    }

    public const int ReferenceLimit = 10;

    public const int AttachmentCountLimit = 10;

    public const int AttachmentCharacterLimit = 36_000;

    public ConversationDrafts Drafts { get; }

    public ObservableCollection<GenerationReference> References { get; } = [];

    public ObservableCollection<GenerationAttachment> Attachments { get; } = [];

    public ObservableCollection<ITreeNode> Roots { get; } = [];

    public bool IsLoaded => References.Count > 0 || Attachments.Count > 0;

    public bool IsFull => References.Count >= ReferenceLimit;

    public bool Contains(GenerationReference reference)
    {
        return References.Any(existing =>
            existing.DomainKey == reference.DomainKey && existing.EntryId == reference.EntryId);
    }

    public void Attach()
    {
        if (Attachments.Count >= AttachmentCountLimit)
        {
            _confirm.Ask(new ConfirmRequest(
                WorksText.NoticeAttachmentLimitTitle,
                WorksText.NoticeAttachmentCountLimit(AttachmentCountLimit),
                FormText.Confirm)
            {
                ShowsCancelButton = false
            });

            return;
        }

        if (Attachments.Sum(attachment => attachment.Text.Length) >= AttachmentCharacterLimit)
        {
            AttachmentTextLimit();

            return;
        }

        if (!_picker.TryPick(out PickedDocument? document) || document is null)
        {
            return;
        }

        int totalCharacters = Attachments.Sum(attachment => attachment.Text.Length) + document.Text.Length;

        if (totalCharacters > AttachmentCharacterLimit)
        {
            AttachmentTextLimit();

            return;
        }

        Attachments.Add(new GenerationAttachment(document.Name, document.Text));
    }

    private void AttachmentTextLimit()
    {
        _confirm.Ask(new ConfirmRequest(
            WorksText.NoticeAttachmentLimitTitle,
            WorksText.NoticeAttachmentCharacterLimit(AttachmentCharacterLimit),
            FormText.Confirm)
        {
            ShowsCancelButton = false
        });
    }

    public void RemoveAttachment(GenerationAttachment? attachment)
    {
        if (attachment is not null)
        {
            Attachments.Remove(attachment);
        }
    }

    public bool AddReference(GenerationReference? reference)
    {
        if (reference is null || Contains(reference) || IsFull)
        {
            return false;
        }

        References.Add(reference);

        return true;
    }

    public void RemoveReference(GenerationReference? reference)
    {
        if (reference is null)
        {
            return;
        }

        GenerationReference? existing = References.FirstOrDefault(row =>
            row.DomainKey == reference.DomainKey && row.EntryId == reference.EntryId);

        if (existing is not null)
        {
            References.Remove(existing);
        }
    }

    public async Task LoadRootsAsync(string workId, CancellationToken token)
    {
        IReadOnlyList<ITreeNode> roots = await _builder.ReferenceTreeAsync(workId, token);

        Roots.Clear();

        foreach (ITreeNode root in roots)
        {
            Roots.Add(root);
        }
    }

    public ConversationPayload Take(string draft)
    {
        ConversationPayload payload = new(draft.Trim(), [.. References], [.. Attachments]);

        References.Clear();
        Attachments.Clear();

        return payload;
    }

    public void Clear()
    {
        References.Clear();
        Attachments.Clear();
        Roots.Clear();
    }

    public void PersistDraft(string draft)
    {
        QueueDraft(draft);
        _draftSession = string.Empty;
    }

    public bool TryFlushDraft(string draft)
    {
        QueueDraft(draft);

        if (!Drafts.TryFlush())
        {
            return false;
        }

        _draftSession = string.Empty;

        return true;
    }

    private void QueueDraft(string draft)
    {
        if (_draftSession.Length == 0)
        {
            return;
        }

        Drafts.Queue(
            _draftWork,
            _draftSession,
            draft,
            [
                .. References.Select(reference => new ConversationDraftReference
                {
                    DomainKey = reference.DomainKey,
                    EntryId = reference.EntryId,
                    Title = reference.Title
                })
            ]);
    }

    public async Task<ConversationSnapshot> ReadDraftAsync(
        string workId,
        ConversationChoice conversation,
        CancellationToken token)
    {
        await Drafts.WaitAsync(token).ConfigureAwait(false);

        return await _sessions.SnapshotAsync(workId, conversation.SessionKey, conversation.ScopeId, token).ConfigureAwait(false);
    }

    public string RestoreDraft(string workId, ConversationChoice conversation, ConversationRecord record)
    {
        References.Clear();

        if (conversation.IsDomain)
        {
            _draftSession = string.Empty;

            return string.Empty;
        }

        _draftWork = workId;
        _draftSession = conversation.SessionKey;

        Drafts.Overlay(workId, conversation.SessionKey, record);

        return Restored(record);
    }

    private string Restored(ConversationRecord record)
    {
        foreach (ConversationDraftReference reference in record.DraftReferences)
        {
            References.Add(new GenerationReference(reference.DomainKey, reference.EntryId, reference.Title));
        }

        return record.Draft;
    }
}
