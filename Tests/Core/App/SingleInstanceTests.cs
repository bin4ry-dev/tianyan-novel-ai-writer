using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using global::TY;
using Xunit;

namespace TY.Tests.Core.App;

public class SingleInstanceTests
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    private static string NewName()
    {
        return @"Local\天衍测试-" + Guid.NewGuid().ToString("N");
    }

    private static Window Offscreen()
    {
        return new Window
        {
            Width = 200,
            Height = 120,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None
        };
    }

    [Fact]
    public void TheActivationHookFollowsTheNewestWindowAfterThePreviousWindowCloses()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            using SingleInstance instance = new(NewName(), "天衍测试-激活-" + Guid.NewGuid().ToString("N"));

            int raised = 0;
            instance.ActivationRequested += (_, _) => raised++;

            Window previous = Offscreen();
            Window main = Offscreen();

            try
            {
                previous.Show();
                instance.Attach(previous);

                main.Show();
                instance.Attach(main);

                previous.Close();

                SendMessageW(new WindowInteropHelper(main).Handle, instance.ActivateMessage, IntPtr.Zero, IntPtr.Zero);

                Assert.Equal(1, raised);
            }
            finally
            {
                main.Close();
                previous.Close();
            }
        });
    }

    [Fact]
    public void FirstInstanceAcquiresTheLock()
    {
        using SingleInstance instance = new(NewName());

        Assert.True(instance.TryAcquire());
        Assert.True(instance.IsOwner);
        Assert.Null(instance.Failure);
    }

    [Fact]
    public void SecondInstanceIsRefusedWhileTheFirstHoldsTheLock()
    {
        string name = NewName();

        using SingleInstance first = new(name);
        Assert.True(first.TryAcquire());

        using SingleInstance second = new(name);

        Assert.False(second.TryAcquire());
        Assert.False(second.IsOwner);
    }

    [Fact]
    public void LockIsReusableAfterTheOwnerReleasesIt()
    {
        string name = NewName();

        SingleInstance first = new(name);
        Assert.True(first.TryAcquire());
        first.Dispose();

        using SingleInstance second = new(name);

        Assert.True(second.TryAcquire());
        Assert.True(second.IsOwner);
    }

    [Fact]
    public void DisposingTwiceIsSafe()
    {
        SingleInstance instance = new(NewName());

        Assert.True(instance.TryAcquire());

        instance.Dispose();
        instance.Dispose();

        Assert.False(instance.IsOwner);
    }

    [Fact]
    public void ActivateMessageIsRegisteredAndSharedByName()
    {
        using SingleInstance first = new(NewName(), "天衍测试-激活");
        using SingleInstance second = new(NewName(), "天衍测试-激活");

        Assert.NotEqual(0u, first.ActivateMessage);
        Assert.True(first.CanActivate);
        Assert.Equal(first.ActivateMessage, second.ActivateMessage);
    }

    [Fact]
    public void RefusedInstanceReleasesEverythingItTouched()
    {
        string name = NewName();

        using SingleInstance first = new(name);
        Assert.True(first.TryAcquire());

        SingleInstance second = new(name);

        Assert.False(second.TryAcquire());

        second.Dispose();
        first.Dispose();

        using SingleInstance third = new(name);

        Assert.True(third.TryAcquire());
    }

    [Fact]
    public void RetryBudgetStaysBelowHalfASecond()
    {
        Assert.True(SingleInstance.ActivationAttempts >= 2);
        Assert.True((SingleInstance.ActivationAttempts - 1) * SingleInstance.ActivationRetryMilliseconds < 500);
    }

    [Fact]
    public void BurstWindowCoversTheWholeRetrySequence()
    {
        Assert.True(SingleInstance.ActivationBurstMilliseconds
            >= (SingleInstance.ActivationAttempts - 1) * SingleInstance.ActivationRetryMilliseconds);
    }

    [Fact]
    public void DifferentMessageNamesGetDifferentIds()
    {
        using SingleInstance first = new(NewName(), "天衍测试-激活甲");
        using SingleInstance second = new(NewName(), "天衍测试-激活乙");

        Assert.NotEqual(first.ActivateMessage, second.ActivateMessage);
    }

    [Fact]
    public void ProductionNamesAreDistinct()
    {
        Assert.Contains("天衍", SingleInstance.DefaultMutexName);
        Assert.StartsWith(@"Local\", SingleInstance.DefaultMutexName);
        Assert.NotEqual(SingleInstance.DefaultMutexName, SingleInstance.DefaultActivateMessage);
    }
}
