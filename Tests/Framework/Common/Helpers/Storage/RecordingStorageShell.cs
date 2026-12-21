using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Storage;

namespace TY.Tests.Framework.Common.Helpers.Storage;

public sealed class RecordingStorageShell : IStorageShell
{
    public List<string> Opened { get; } = new();

    public List<int> OpenThreads { get; } = new();

    public bool Fails { get; init; }

    public Task<bool> TryOpenDirectoryAsync(string path)
    {
        Opened.Add(path);
        OpenThreads.Add(Environment.CurrentManagedThreadId);

        return Task.FromResult(!Fails);
    }
}
