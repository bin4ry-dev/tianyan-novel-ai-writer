using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Text;

namespace TY.Modules.Works;

public enum WorkSwitchOutcome
{
    Current,
    Switched,
    Declined,
    Blocked
}

public sealed class WorkSwitch
{
    private readonly WorkScope _scope;

    private readonly WorkLibrary _library;

    private readonly IConfirm _confirm;

    public WorkSwitch(WorkScope scope, WorkLibrary library, IConfirm confirm)
    {
        _scope = scope;
        _library = library;
        _confirm = confirm;
    }

    public WorkSwitchOutcome Request(string workId, string title)
    {
        WorkSwitchOutcome outcome = Judge(workId, title);

        if (outcome == WorkSwitchOutcome.Switched)
        {
            _scope.Activate(workId, title);
        }

        return outcome;
    }

    public bool Admits(string workId, string title)
    {
        return Judge(workId, title) is WorkSwitchOutcome.Current or WorkSwitchOutcome.Switched;
    }

    private WorkSwitchOutcome Judge(string workId, string title)
    {
        if (_scope.ActiveWorkId == workId)
        {
            return WorkSwitchOutcome.Current;
        }

        if (Refused(workId))
        {
            return WorkSwitchOutcome.Blocked;
        }

        if (_scope.ActiveWorkId is not null
            && !_confirm.Ask(new ConfirmRequest(
                WorksText.MenuSwitchWork,
                WorksText.MessageSwitchWork(title),
                WorksText.MenuSwitchWork)))
        {
            return WorkSwitchOutcome.Declined;
        }

        return WorkSwitchOutcome.Switched;
    }

    public WorkSwitchOutcome Adopt(string workId, string title)
    {
        if (_scope.ActiveWorkId == workId)
        {
            return WorkSwitchOutcome.Current;
        }

        if (Refused(workId))
        {
            return WorkSwitchOutcome.Blocked;
        }

        _scope.Activate(workId, title);

        return WorkSwitchOutcome.Switched;
    }

    public bool Releasable(string workId, string title)
    {
        if (!_scope.Holds(workId))
        {
            return true;
        }

        Tell(WorksText.StatusWorkBusyTitle, WorksText.MessageWorkBusy(title));

        return false;
    }

    private bool Refused(string workId)
    {
        if (_scope.IsSealed || _scope.IsRetiring(workId))
        {
            return true;
        }

        if (_library.IsOrphaned(workId))
        {
            Tell(WorksText.StatusWorkOrphanedTitle, WorksText.MessageWorkOrphaned(workId));

            return true;
        }

        if (_scope.ActiveWorkId is { } active && _scope.Holds(active))
        {
            Tell(WorksText.StatusWorkBusyTitle, WorksText.MessageWorkBusy(_scope.ActiveTitle));

            return true;
        }

        return false;
    }

    private void Tell(string title, string message)
    {
        _confirm.Ask(new ConfirmRequest(title, message, FormText.Confirm)
        {
            ShowsCancelButton = false
        });
    }
}
