using System;
using System.Collections.Generic;

namespace TY.Tests.Framework.Common;

public sealed class RecordingProgress : IProgress<int>
{
    public List<int> Reported { get; } = [];

    public List<int> Threads { get; } = [];

    public void Report(int value)
    {
        Reported.Add(value);
        Threads.Add(Environment.CurrentManagedThreadId);
    }
}
