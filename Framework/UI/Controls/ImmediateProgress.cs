using System;

namespace TY.Framework.UI.Controls;

public sealed class ImmediateProgress : IProgress<int>
{
    private readonly Action<int> _report;

    public ImmediateProgress(Action<int> report)
    {
        _report = report;
    }

    public void Report(int value)
    {
        _report(value);
    }
}
