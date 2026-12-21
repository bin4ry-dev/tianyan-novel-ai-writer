using System;
using System.IO;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.Common.Helpers.Storage;

public class StorageShellTests : IDisposable
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);

    private readonly string _root;

    public StorageShellTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public async Task UnopenableDirectoryIsReportedInsteadOfThrowing()
    {
        RecordingLogger<StorageShell> logger = new();
        StorageShell shell = new(logger);

        Assert.False(await shell.TryOpenDirectoryAsync(BlockedPath()));
        Assert.Single(logger.Messages);
    }

    [Fact]
    public void OpeningNeverRunsOnTheCallingThread()
    {
        RecordingLogger<StorageShell> logger = new();
        StorageShell shell = new(logger);

        Assert.True(Blocking.Wait(shell.TryOpenDirectoryAsync(BlockedPath()), Budget));
        Assert.NotEqual(Environment.CurrentManagedThreadId, Assert.Single(logger.Threads));
    }

    private string BlockedPath()
    {
        string file = Path.Combine(_root, "占位.txt");

        File.WriteAllText(file, "内容");

        return Path.Combine(file, "子目录");
    }
}
