using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.UI.Dialogs;

namespace TY.Tests.Framework.UI.Dialogs;

public sealed class RecordingProgressDialog : IProgressDialog
{
    public List<ProgressRequest> Shown { get; } = new();

    public List<double> Reports { get; } = new();

    public Task<T> RunAsync<T>(
        ProgressRequest request,
        Func<IProgress<double>, CancellationToken, Task<T>> work,
        CancellationToken token)
    {
        Shown.Add(request);

        return work(new Reporter(Reports), token);
    }

    private sealed class Reporter : IProgress<double>
    {
        private readonly List<double> _reports;

        public Reporter(List<double> reports)
        {
            _reports = reports;
        }

        public void Report(double value)
        {
            _reports.Add(value);
        }
    }
}
