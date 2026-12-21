using System;
using System.Collections.Generic;
using global::TY.Framework.UI.Shell;

namespace TY.Tests.Framework.UI.Shell;

public sealed class RecordingBusyRegistry : IBusyRegistry
{
    private readonly List<string> _running = [];

    public List<string> Entered { get; } = [];

    public IReadOnlyList<string> Busy => [.. _running];

    public IDisposable Enter(string label)
    {
        Entered.Add(label);
        _running.Add(label);

        return new Ticket(this, label);
    }

    private void Leave(string label)
    {
        _running.Remove(label);
    }

    private sealed class Ticket : IDisposable
    {
        private readonly RecordingBusyRegistry _registry;

        private readonly string _label;

        public Ticket(RecordingBusyRegistry registry, string label)
        {
            _registry = registry;
            _label = label;
        }

        public void Dispose()
        {
            _registry.Leave(_label);
        }
    }
}
