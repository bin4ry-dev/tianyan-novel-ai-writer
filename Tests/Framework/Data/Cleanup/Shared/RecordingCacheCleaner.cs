using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Storage;

namespace TY.Tests.Framework.Data.Cleanup;

public sealed class RecordingCacheCleaner : ICacheCleaner
{
    public CacheUsage Usage { get; set; } = new(0, 0, 0, []);

    public CacheCleanResult Result { get; set; } = new(0, 0, 0, 0);

    public Exception? Failure { get; set; }

    public bool Blocks { get; set; }

    public int Measures { get; private set; }

    public int Cleans { get; private set; }

    public bool GotProgress { get; private set; }

    public IReadOnlyList<int> Pushes { get; set; } = [0, 100];

    public async Task<CacheUsage> MeasureAsync(CancellationToken token = default)
    {
        Measures++;

        await Wait(token);

        return Failure is null ? Usage : throw Failure;
    }

    public async Task<CacheCleanResult> CleanAsync(IProgress<int>? progress = null, CancellationToken token = default)
    {
        Cleans++;
        GotProgress = progress is not null;

        await Wait(token);

        if (Failure is not null)
        {
            throw Failure;
        }

        foreach (int percent in Pushes)
        {
            progress?.Report(percent);
        }

        Usage = new CacheUsage(0, 0, 0, [.. Usage.Folders.Select(folder => folder with { Bytes = 0, FileCount = 0 })]);

        return Result;
    }

    public void Fill(int skipped, params CacheFolder[] folders)
    {
        Usage = new CacheUsage(
            folders.Sum(folder => folder.Bytes),
            folders.Sum(folder => folder.FileCount),
            skipped,
            folders);

        Result = new CacheCleanResult(Usage.Bytes, Usage.FileCount, folders.Length, skipped);
    }

    private async Task Wait(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        if (Blocks)
        {
            await Task.Delay(Timeout.Infinite, token);
        }
    }
}
