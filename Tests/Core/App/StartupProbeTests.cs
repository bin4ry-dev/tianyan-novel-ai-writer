using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Notification.Core;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.General.Notifications;
using global::TY.Framework.General.Windowing;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.General.Notifications;
using global::TY.Tests.Framework.General.Windowing;
using global::TY.Tests.Framework.UI;
using global::TY.Tests.Modules.Works;
using Xunit;

namespace TY.Tests.Core.App;

public sealed class StartupProbeTests(ITestOutputHelper output)
{
    [Fact(Explicit = true)]
    public async Task 全新存储启动后直接显示主窗口并可正常退出()
    {
        using WorksFixture fixture = new();
        ProcessStartInfo start = new(Path.Combine(AppContext.BaseDirectory, "天衍.exe"))
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false
        };
        start.Environment["TY_STORAGE_ROOT"] = fixture.Paths.Root;
        using Process app = Process.Start(start)!;

        try
        {
            Assert.True(app.WaitForInputIdle(15000));
            app.Refresh();
            Assert.NotEqual(IntPtr.Zero, app.MainWindowHandle);
            Assert.Equal("天衍", app.MainWindowTitle);
            Assert.True(app.Responding);
        }
        finally
        {
            if (!app.HasExited)
            {
                app.CloseMainWindow();
                await app.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
            }
        }

        Assert.Equal(0, app.ExitCode);
    }

    [Fact(Explicit = true)]
    public void ReportLocalStartupAndRestoreWorkspace()
    {
        ProbeReport report = new("D2 隔离启动步骤，本机系统接口使用替身");
        using WorksFixture fixture = new();
        fixture.Storage.WriteRecord("Work-0007", new WorkRecord { Title = "合成作品" });
        fixture.Activation.Remember("Work-0007", "合成作品");
        fixture.Activation.Dispose();

        UIThread.Run(() =>
        {
            for (int round = 0; round <= report.Repeat; round++)
            {
                report.Warming = round == 0;
                RecordingTray tray = new();
                RecordingStartupEntry startup = new();
                report.Measure("D2 通知配置冷建及应用", () =>
                {
                    new NotificationService(new RecordingNotifications(), new NotificationConfiguration(),
                        new NotificationOptionsStore(fixture.Paths, new JsonStore()),
                        new NotificationHistory(fixture.Paths, new JsonStore(), NullLogger<NotificationHistory>.Instance), tray, TimeProvider.System).ApplyStored();

                    return true;
                });
                report.Measure("D2 窗口配置冷建及应用，系统接口替身", () =>
                {
                    new WindowingService(new WindowingOptionsStore(fixture.Paths, new JsonStore()), startup, tray, NullLogger<WindowingService>.Instance).ApplyStored();

                    return true;
                });
                WorkScope scope = new();
                using WorkActivation activation = new(fixture.Paths, new JsonStore(), new WorkStorage(fixture.Layout, new JsonStore()), scope, NullLogger<WorkActivation>.Instance);
                report.Measure("D2 已记住作品冷读并激活", () =>
                {
                    activation.ApplyStored();

                    return true;
                });
                Assert.Equal("Work-0007", scope.ActiveWorkId);
                Assert.Equal(1, startup.Reads);
            }
        });
        report.Write(output);
    }
}
