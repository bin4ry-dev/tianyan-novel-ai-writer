using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.Common.Helpers.Storage;

public sealed class CacheWorkspace : IDisposable
{
    public CacheWorkspace()
    {
        Root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        Paths = new StoragePathHelper(Root, true);
    }

    public string Root { get; }

    public StoragePathHelper Paths { get; }

    public CacheCleaner NewCleaner()
    {
        return new CacheCleaner(Paths, NullLogger<CacheCleaner>.Instance);
    }

    public string Cache(StorageLayer layer, string featurePath)
    {
        return Paths.GetFeaturePath(layer, featurePath, StorageZone.Cache);
    }

    public string Write(string directory, string relative, string content)
    {
        string path = Path.Combine(directory, relative);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);

        return path;
    }

    public void Dispose()
    {
        if (!Directory.Exists(Root))
        {
            return;
        }

        foreach (string path in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }

        Directory.Delete(Root, true);
    }
}
