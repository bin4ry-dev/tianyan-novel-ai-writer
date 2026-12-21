using System;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkIndexNotice : IDisposable
{
    private readonly IWorkEmbeddings _embeddings;

    private readonly WorkVectors _vectors;

    private readonly WorkScope _scope;

    private readonly INotifier _notifier;

    private readonly object _gate = new();

    private WorkEmbeddingStamp _previous;

    private bool _disposed;

    public WorkIndexNotice(
        IWorkEmbeddings embeddings,
        WorkVectors vectors,
        WorkScope scope,
        INotifier notifier)
    {
        _embeddings = embeddings;
        _vectors = vectors;
        _scope = scope;
        _notifier = notifier;
        _previous = embeddings.Stamp;

        _embeddings.Changed += Rerouted;
    }

    public int Told { get; private set; }

    public void Rerouted()
    {
        if (_disposed)
        {
            return;
        }

        WorkEmbeddingStamp current = _embeddings.Stamp;
        bool readable;

        lock (_gate)
        {
            readable = Readable(_previous, current);
            _previous = current;
        }

        if (readable
            || !current.IsKnown
            || _scope.ActiveWorkId is not { Length: > 0 } workId)
        {
            return;
        }

        int absent = _vectors.Absent(workId).Count;

        if (absent == 0)
        {
            return;
        }

        lock (_gate)
        {
            Told++;
        }

        _notifier.Show(
            NotificationLevel.Warning,
            WorksLedgerText.StatusIndexStaleTitle,
            WorksLedgerText.StatusIndexStaleMessage(WorkAllocation.Count(absent)));
    }

    private static bool Readable(WorkEmbeddingStamp before, WorkEmbeddingStamp after)
    {
        return WorkEmbeddingStamp.Same(after, before.Text)
            || WorkEmbeddingStamp.Same(before, after.Text);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _embeddings.Changed -= Rerouted;
    }
}
