using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using TY.Framework.UI.Windowing;

namespace TY;

public sealed class SingleInstance : IDisposable
{
    public const string DefaultMutexName = @"Local\天衍-单实例";

    public const string DefaultActivateMessage = "天衍-激活实例";

    public const int ActivationAttempts = 3;

    public const int ActivationRetryMilliseconds = 150;

    public const int ActivationBurstMilliseconds = ActivationAttempts * ActivationRetryMilliseconds;

    private static readonly IntPtr BroadcastTarget = new(0xFFFF);

    private readonly string _mutexName;

    private Mutex? _mutex;

    private HwndSource? _source;

    private Window? _window;

    private long _lastActivation;

    private bool _owned;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string message);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    public SingleInstance(string mutexName = DefaultMutexName, string activateMessage = DefaultActivateMessage)
    {
        _mutexName = mutexName;
        ActivateMessage = RegisterWindowMessageW(activateMessage);
    }

    public uint ActivateMessage { get; }

    public bool CanActivate => ActivateMessage != 0;

    public bool IsOwner => _owned;

    public Exception? Failure { get; private set; }

    public event EventHandler? ActivationRequested;

    public bool TryAcquire()
    {
        try
        {
            _mutex = new Mutex(true, _mutexName, out bool created);
            _owned = created;
        }
        catch (Exception failure) when (failure is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            Failure = failure;
            _mutex = null;
            _owned = false;

            return true;
        }

        if (_owned)
        {
            return true;
        }

        RequestActivation();
        Dispose();

        return false;
    }

    public void Attach(Window window)
    {
        if (!CanActivate || PresentationSource.FromVisual(window) is not HwndSource source || ReferenceEquals(_source, source))
        {
            return;
        }

        Detach();

        _window = window;
        _source = source;
        _source.AddHook(OnWindowMessage);
        _source.Disposed += OnSourceDisposed;
    }

    public void Dispose()
    {
        Detach();

        if (_mutex is null)
        {
            return;
        }

        if (_owned)
        {
            _mutex.ReleaseMutex();
            _owned = false;
        }

        _mutex.Dispose();
        _mutex = null;
    }

    private void Detach()
    {
        if (_source is null)
        {
            return;
        }

        _source.Disposed -= OnSourceDisposed;
        _source.RemoveHook(OnWindowMessage);
        _source = null;
        _window = null;
    }

    private void OnSourceDisposed(object? sender, EventArgs e)
    {
        Detach();
    }

    private void RequestActivation()
    {
        if (!CanActivate)
        {
            return;
        }

        WindowActivationHelper.AllowForegroundHandover();

        for (int attempt = 0; attempt < ActivationAttempts; attempt++)
        {
            if (attempt > 0)
            {
                Thread.Sleep(ActivationRetryMilliseconds);
            }

            PostMessageW(BroadcastTarget, ActivateMessage, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private IntPtr OnWindowMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if ((uint)message != ActivateMessage || _window is null)
        {
            return IntPtr.Zero;
        }

        handled = true;

        long now = Environment.TickCount64;

        if (now - _lastActivation < ActivationBurstMilliseconds)
        {
            return IntPtr.Zero;
        }

        _lastActivation = now;

        WindowActivationHelper.BringToFront(_window);

        ActivationRequested?.Invoke(this, EventArgs.Empty);

        return IntPtr.Zero;
    }
}
