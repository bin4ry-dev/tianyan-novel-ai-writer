using System.Collections.Generic;
using System.Linq;
using System.Windows;
using TY.Framework.UI.Controls;

namespace TY.Framework.General.Windowing;

public sealed record StartupStateRow(StartupWindowState State, string Name, WindowState? Window);

public static class StartupStates
{
    public static IReadOnlyList<StartupStateRow> Table { get; } =
    [
        new StartupStateRow(StartupWindowState.Remember, WindowingText.StateRemember, null),
        new StartupStateRow(StartupWindowState.Normal, WindowingText.StateNormal, WindowState.Normal),
        new StartupStateRow(StartupWindowState.Maximized, WindowingText.StateMaximized, WindowState.Maximized),
        new StartupStateRow(StartupWindowState.Minimized, WindowingText.StateMinimized, WindowState.Minimized)
    ];

    public static IReadOnlyList<Choice<StartupWindowState>> Choices { get; } =
        [.. Table.Select(row => new Choice<StartupWindowState>(row.Name, row.State))];

    public static StartupStateRow Find(StartupWindowState state)
    {
        return Table.FirstOrDefault(row => row.State == state) ?? Table[0];
    }

    public static string Describe(StartupWindowState state)
    {
        return Find(state).Name;
    }

    public static WindowState Resolve(StartupWindowState state, bool storedMaximized)
    {
        return Find(state).Window ?? (storedMaximized ? WindowState.Maximized : WindowState.Normal);
    }
}

public sealed record CloseActionRow(WindowCloseAction Action, string Name, bool HidesToTray);

public static class WindowCloseActions
{
    public static IReadOnlyList<CloseActionRow> Table { get; } =
    [
        new CloseActionRow(WindowCloseAction.Exit, WindowingText.CloseActionExit, false),
        new CloseActionRow(WindowCloseAction.HideToTray, WindowingText.CloseActionHide, true)
    ];

    public static IReadOnlyList<Choice<WindowCloseAction>> Choices { get; } =
        [.. Table.Select(row => new Choice<WindowCloseAction>(row.Name, row.Action))];

    public static CloseActionRow Find(WindowCloseAction action)
    {
        return Table.FirstOrDefault(row => row.Action == action) ?? Table[0];
    }

    public static string Describe(WindowCloseAction action)
    {
        return Find(action).Name;
    }

    public static bool HidesToTray(WindowCloseAction action)
    {
        return Find(action).HidesToTray;
    }
}
