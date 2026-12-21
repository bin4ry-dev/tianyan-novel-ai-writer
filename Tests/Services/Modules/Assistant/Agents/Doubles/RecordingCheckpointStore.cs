using System;
using System.Collections.Generic;
using System.IO;
using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed class RecordingCheckpointStore : IAgentCheckpointStore, IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "天衍检查点-" + Guid.NewGuid().ToString("N"));

    public List<string> Cleared { get; } = [];

    public string Directory(string workId)
    {
        string path = Path.Combine(_root, workId);

        System.IO.Directory.CreateDirectory(path);

        return path;
    }

    public bool Exists(string workId)
    {
        return System.IO.Directory.Exists(Path.Combine(_root, workId));
    }

    public void Clear(string workId)
    {
        Cleared.Add(workId);

        string path = Path.Combine(_root, workId);

        if (System.IO.Directory.Exists(path))
        {
            System.IO.Directory.Delete(path, true);
        }
    }

    public void Dispose()
    {
        if (System.IO.Directory.Exists(_root))
        {
            System.IO.Directory.Delete(_root, true);
        }
    }
}
