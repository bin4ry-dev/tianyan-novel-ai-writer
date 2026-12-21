using System;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.General.Windowing;
using global::TY.Tests.Framework.UI;
using global::TY.Tests.Framework.UI.Dialogs;
using Xunit;

namespace TY.Tests.Framework.General.Windowing;

public class WindowTrayTests
{
    private readonly RecordingConfirm _confirm = new();

    [Theory]
    [InlineData(NotificationLevel.Information, NotificationIcon.Info)]
    [InlineData(NotificationLevel.Success, NotificationIcon.Info)]
    [InlineData(NotificationLevel.Warning, NotificationIcon.Warning)]
    [InlineData(NotificationLevel.Error, NotificationIcon.Error)]
    public void LevelMapsToTheSystemBubbleIcon(NotificationLevel level, NotificationIcon expected)
    {
        Assert.Equal(expected, WindowTray.Translate(level));
    }

    [Fact]
    public void EveryLevelHasABubbleIcon()
    {
        Assert.All(Enum.GetValues<NotificationLevel>(), level => WindowTray.Translate(level));
    }

    [Fact]
    public void IconIsNotCreatedUntilTheWindowAttaches()
    {
        UIThread.Run(() =>
        {
            using WindowTray tray = new(_confirm, NullLogger<WindowTray>.Instance, new global::TY.Tests.Framework.Common.Contracts.RecordingShutdown());

            Assert.False(tray.IsCreated);
            Assert.False(tray.IsWindowInForeground);
            Assert.False(tray.ShowBubble(NotificationLevel.Information, "标题", "正文", false));
        });
    }

    [Fact]
    public void AttachingCreatesTheIconAndDisposingRemovesIt()
    {
        UIThread.Run(() =>
        {
            WindowTray tray = new(_confirm, NullLogger<WindowTray>.Instance, new global::TY.Tests.Framework.Common.Contracts.RecordingShutdown());
            System.Windows.Window window = new();

            try
            {
                tray.Attach(window);

                Assert.True(tray.IsCreated);
                Assert.True(tray.ShowBubble(NotificationLevel.Warning, "标题", "正文", false));
            }
            finally
            {
                tray.Dispose();
                window.Close();
            }

            Assert.False(tray.IsCreated);
        });
    }

    [Fact]
    public void BrandIconIsTakenFromTheExecutableAtTheSystemSmallSize()
    {
        UIThread.Run(() =>
        {
            using System.Drawing.Icon? brand = WindowTray.LoadBrandIcon();

            if (brand is null)
            {
                return;
            }

            int expected = (int)System.Windows.SystemParameters.SmallIconWidth;

            Assert.Equal(expected, brand.Width);
            Assert.Equal(expected, brand.Height);
        });
    }

    [Fact]
    public void ApplicationIconIsEmbeddedInTheExecutableWithEveryPlannedSize()
    {
        string executable = System.IO.Path.Combine(
            System.IO.Path.GetDirectoryName(typeof(WindowTray).Assembly.Location)!,
            "天衍.exe");

        Assert.True(System.IO.File.Exists(executable), $"没有找到 {executable}");

        foreach (int side in new[] { 16, 20, 24, 32, 48, 64, 256 })
        {
            using System.Drawing.Icon? frame = System.Drawing.Icon.ExtractIcon(executable, 0, side);

            Assert.NotNull(frame);
            Assert.Equal(side, frame!.Width);
            Assert.Equal(side, frame.Height);
        }
    }

    [Fact]
    public void HidingTakesTheWindowOffScreenAndRestoringBringsItBack()
    {
        UIThread.Run(() =>
        {
            using WindowTray tray = new(_confirm, NullLogger<WindowTray>.Instance, new global::TY.Tests.Framework.Common.Contracts.RecordingShutdown());
            System.Windows.Window window = new();

            try
            {
                tray.Attach(window);
                window.Show();

                Assert.True(tray.IsWindowVisible);

                tray.Hide();

                Assert.False(tray.IsWindowVisible);
                Assert.False(tray.IsWindowInForeground);

                tray.Restore();

                Assert.True(tray.IsWindowVisible);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void HidingAndRestoringWithoutAWindowIsANoOp()
    {
        UIThread.Run(() =>
        {
            using WindowTray tray = new(_confirm, NullLogger<WindowTray>.Instance, new global::TY.Tests.Framework.Common.Contracts.RecordingShutdown());

            tray.Hide();
            tray.Restore();

            Assert.False(tray.IsWindowVisible);
        });
    }

    [Fact]
    public void MenuOffersRestoreHideAndExit()
    {
        UIThread.Run(() =>
        {
            using WindowTray tray = new(_confirm, NullLogger<WindowTray>.Instance, new global::TY.Tests.Framework.Common.Contracts.RecordingShutdown());

            string[] headers =
            [
                WindowingText.TrayRestore,
                WindowingText.TrayHide,
                WindowingText.TrayExit
            ];

            System.Collections.Generic.List<string> actual = [];

            foreach (object item in tray.Menu.Items)
            {
                if (item is System.Windows.Controls.MenuItem entry)
                {
                    actual.Add((string)entry.Header);
                }
            }

            Assert.Equal(headers, actual);
        });
    }

    [Fact]
    public void ClosingHidesToTrayWhenThatIsTheChosenBehaviour()
    {
        UIThread.Run(() =>
        {
            using WindowTray tray = new(_confirm, NullLogger<WindowTray>.Instance, new global::TY.Tests.Framework.Common.Contracts.RecordingShutdown());
            System.Windows.Window window = new();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                tray.Attach(window);
                tray.HidesOnClose = true;
                window.Show();

                window.Close();

                Assert.False(closed);
                Assert.False(tray.IsWindowVisible);
            }
            finally
            {
                tray.HidesOnClose = false;
                window.Close();
            }
        });
    }

    [Fact]
    public void ClosingReallyClosesWhenHidingIsNotChosen()
    {
        UIThread.Run(() =>
        {
            using WindowTray tray = new(_confirm, NullLogger<WindowTray>.Instance, new global::TY.Tests.Framework.Common.Contracts.RecordingShutdown());
            System.Windows.Window window = new();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            tray.Attach(window);
            window.Show();

            window.Close();

            Assert.True(closed);
        });
    }

    [Fact]
    public void ExitStopsTheHideOnCloseRuleSoTheProgramCanActuallyQuit()
    {
        UIThread.Run(() =>
        {
            using WindowTray tray = new(_confirm, NullLogger<WindowTray>.Instance, new global::TY.Tests.Framework.Common.Contracts.RecordingShutdown());
            System.Windows.Window window = new();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            tray.Attach(window);
            tray.HidesOnClose = true;
            window.Show();

            tray.Exit();
            window.Close();

            Assert.Single(_confirm.Asked);
            Assert.True(closed);
        });
    }

    [Fact]
    public void 退出被阻止后仍能关闭到托盘并再次退出()
    {
        UIThread.Run(() =>
        {
            global::TY.Tests.Framework.Common.Contracts.RecordingShutdown shutdown = new() { AllowExit = false };
            using WindowTray tray = new(_confirm, NullLogger<WindowTray>.Instance, shutdown);
            System.Windows.Window window = new();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                tray.Attach(window);
                tray.HidesOnClose = true;
                window.Show();
                tray.Exit();
                window.Close();

                Assert.False(closed);
                Assert.False(tray.IsWindowVisible);

                shutdown.AllowExit = true;
                tray.Exit();
                window.Close();

                Assert.True(closed);
                Assert.Equal(2, shutdown.Requested);
            }
            finally
            {
                if (!closed)
                {
                    tray.HidesOnClose = false;
                    window.Close();
                }
            }
        });
    }

    [Fact]
    public void CancellingTheTrayExitLeavesTheProgramRunning()
    {
        UIThread.Run(() =>
        {
            using WindowTray tray = new(_confirm, NullLogger<WindowTray>.Instance, new global::TY.Tests.Framework.Common.Contracts.RecordingShutdown());
            System.Windows.Window window = new();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                tray.Attach(window);
                tray.HidesOnClose = true;
                window.Show();

                _confirm.Answer = false;
                tray.Exit();
                window.Close();

                Assert.Single(_confirm.Asked);
                Assert.False(closed);
                Assert.False(tray.IsWindowVisible);
            }
            finally
            {
                tray.HidesOnClose = false;
                window.Close();
            }
        });
    }

    [Fact]
    public void HiddenTrayIconSendsNoBubbleAndShowingItAgainRestoresThat()
    {
        UIThread.Run(() =>
        {
            WindowTray tray = new(_confirm, NullLogger<WindowTray>.Instance, new global::TY.Tests.Framework.Common.Contracts.RecordingShutdown());
            System.Windows.Window window = new();

            try
            {
                tray.Attach(window);

                Assert.True(tray.ShowBubble(NotificationLevel.Information, "标题", "正文", false));

                tray.IsVisible = false;

                Assert.False(tray.ShowBubble(NotificationLevel.Information, "标题", "正文", false));

                tray.IsVisible = true;

                Assert.True(tray.ShowBubble(NotificationLevel.Information, "标题", "正文", false));
            }
            finally
            {
                tray.Dispose();
                window.Close();
            }
        });
    }

    [Fact]
    public void MinimizingHidesToTrayWhenThatIsChosen()
    {
        UIThread.Run(() =>
        {
            using WindowTray tray = new(_confirm, NullLogger<WindowTray>.Instance, new global::TY.Tests.Framework.Common.Contracts.RecordingShutdown());
            System.Windows.Window window = new();

            try
            {
                tray.Attach(window);
                tray.HidesOnMinimize = true;
                window.Show();

                window.WindowState = System.Windows.WindowState.Minimized;

                Assert.False(tray.IsWindowVisible);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void HiddenWindowIsNotTreatedAsForeground()
    {
        UIThread.Run(() =>
        {
            using WindowTray tray = new(_confirm, NullLogger<WindowTray>.Instance, new global::TY.Tests.Framework.Common.Contracts.RecordingShutdown());
            System.Windows.Window window = new();

            try
            {
                tray.Attach(window);

                Assert.False(tray.IsWindowInForeground);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
