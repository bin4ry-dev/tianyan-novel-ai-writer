using System;
using System.Threading.Tasks;

namespace TY.Tests;

public static class Blocking
{
    public static void Wait(Task work)
    {
        work.Wait();
    }

    public static bool Wait(Task work, TimeSpan budget)
    {
        return work.Wait(budget);
    }

    public static T Result<T>(Task<T> work)
    {
        return work.GetAwaiter().GetResult();
    }

    public static T Result<T>(ValueTask<T> work)
    {
        return work.AsTask().GetAwaiter().GetResult();
    }
}
