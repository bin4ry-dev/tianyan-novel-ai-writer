using System.Collections.Generic;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Shell;

namespace TY.Framework.General.Windowing;

public static class WindowExit
{
    public static ConfirmRequest Request()
    {
        return new ConfirmRequest(
            WindowingText.ExitTitle,
            WindowingText.ExitMessage,
            WindowingText.ExitConfirm);
    }

    public static ConfirmRequest Request(IReadOnlyList<string> busy)
    {
        return busy.Count == 0
            ? Request()
            : new ConfirmRequest(
                WindowingText.ExitTitle,
                WindowingText.ExitBusyMessage(string.Join("、", busy)),
                WindowingText.ExitConfirm);
    }
}

public sealed class WindowCloseGuard : ICloseGuard
{
    private readonly IWindowTray _tray;

    private readonly IBusyRegistry _busy;

    private readonly IConfirm _confirm;

    public WindowCloseGuard(IWindowTray tray, IBusyRegistry busy, IConfirm confirm)
    {
        _tray = tray;
        _busy = busy;
        _confirm = confirm;
    }

    public bool AllowsClose()
    {
        if (_tray.HidesOnClose)
        {
            return true;
        }

        return _confirm.Ask(WindowExit.Request(_busy.Busy));
    }
}
