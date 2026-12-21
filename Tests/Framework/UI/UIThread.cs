using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO.Packaging;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Threading;

namespace TY.Tests.Framework.UI;

internal static class UIThread
{
    private static readonly string PackScheme = PackUriHelper.UriSchemePack;

    private static readonly object Gate = new();

    private static readonly SemaphoreSlim Turn = new(1, 1);

    private static Dispatcher? _dispatcher;

    public static void Run(Action action)
    {
        EnsurePackScheme();

        Dispatcher dispatcher = Dispatcher();

        if (dispatcher.CheckAccess())
        {
            action();

            return;
        }

        Exception? failure = null;

        Turn.Wait();

        try
        {
            dispatcher.Invoke(() =>
            {
                try
                {
                    action();
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            });
        }
        finally
        {
            Turn.Release();
        }

        if (failure is not null)
        {
            throw new InvalidOperationException("界面线程执行失败", failure);
        }
    }

    public static async Task RunAsync(Func<Task> action)
    {
        EnsurePackScheme();

        Dispatcher dispatcher = Dispatcher();

        if (dispatcher.CheckAccess())
        {
            await action();

            return;
        }

        await Turn.WaitAsync();

        try
        {
            await dispatcher.InvokeAsync(action).Task.Unwrap();
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException("界面线程执行失败", exception);
        }
        finally
        {
            Turn.Release();
        }
    }

    public static IReadOnlyList<ICollectionView> Watch(params IEnumerable[] collections)
    {
        return [.. collections.Select(rows => CollectionViewSource.GetDefaultView(rows))];
    }

    private static void EnsurePackScheme()
    {
        if (!UriParser.IsKnownScheme(PackScheme))
        {
            throw new InvalidOperationException($"{PackScheme} 方案未注册，pack URI 无法解析");
        }

        _ = System.Windows.Application.ResourceAssembly;
    }

    private static Dispatcher Dispatcher()
    {
        lock (Gate)
        {
            if (_dispatcher is not null)
            {
                return _dispatcher;
            }

            using ManualResetEventSlim ready = new();
            Dispatcher? created = null;

            Thread thread = new(() =>
            {
                created = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                ready.Set();

                System.Windows.Threading.Dispatcher.Run();
            })
            {
                IsBackground = true,
                Name = "测试界面线程"
            };

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait();

            _dispatcher = created;

            return _dispatcher!;
        }
    }
}
