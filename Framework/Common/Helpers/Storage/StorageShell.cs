using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace TY.Framework.Common.Helpers.Storage;

public interface IStorageShell
{
    Task<bool> TryOpenDirectoryAsync(string path);
}

public sealed class StorageShell : IStorageShell
{
    private readonly ILogger<StorageShell> _logger;

    public StorageShell(ILogger<StorageShell> logger)
    {
        _logger = logger;
    }

    public Task<bool> TryOpenDirectoryAsync(string path)
    {
        return Task.Run(() => Open(path));
    }

    private bool Open(string path)
    {
        try
        {
            Directory.CreateDirectory(path);

            ProcessStartInfo info = new(path)
            {
                UseShellExecute = true
            };

            using Process? process = Process.Start(info);

            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or Win32Exception)
        {
            _logger.LogWarning(failure, "打开目录失败 {Path}", path);

            return false;
        }
    }
}
