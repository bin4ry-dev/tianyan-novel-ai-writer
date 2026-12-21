using System;
using System.Threading;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Text;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public sealed class ConversationSelection
{
    private readonly IConfirm _confirm;

    private readonly SynchronizationContext? _context;

    private readonly Action<ITreeNode?> _setNode;

    private readonly Action<ConversationChoice?> _setChoice;

    private bool _switching;

    private ITreeNode? _previous;

    public ConversationSelection(
        IConfirm confirm,
        SynchronizationContext? context,
        Action<ITreeNode?> setNode,
        Action<ConversationChoice?> setChoice)
    {
        _confirm = confirm;
        _context = context;
        _setNode = setNode;
        _setChoice = setChoice;
    }

    public bool IsSwitching => _switching;

    public void Remember(ITreeNode? node)
    {
        _previous = node;
    }

    public void Show(ITreeNode? node, ConversationChoice? choice)
    {
        _switching = true;

        try
        {
            _setNode(node);
            _setChoice(choice);
        }
        finally
        {
            _switching = false;
        }
    }

    public void Refuse()
    {
        Post(true);
    }

    public void Revert()
    {
        Post(false);
    }

    private void Post(bool tell)
    {
        if (_context is null)
        {
            Restore(tell);

            return;
        }

        _context.Post(_ => Restore(tell), null);
    }

    private void Restore(bool tell)
    {
        ITreeNode? wanted = _previous;

        _switching = true;

        try
        {
            _setNode(wanted);
        }
        finally
        {
            _switching = false;
        }

        if (!tell)
        {
            return;
        }

        _confirm.Ask(new ConfirmRequest(
            WorksText.StatusSwitchBlockedTitle,
            WorksText.MessageSwitchBlocked,
            FormText.Confirm)
        {
            ShowsCancelButton = false
        });
    }
}
