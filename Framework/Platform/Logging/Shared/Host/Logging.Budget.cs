using System;
using System.IO;
using System.Linq;
using System.Text;
using Serilog.Sinks.File;

namespace TY.Framework.Platform.Logging;

public sealed class LogFileBudget(long fileBytes, long totalBytes) : FileLifecycleHooks
{
    public override Stream OnFileOpened(string path, Stream underlyingStream, Encoding encoding)
    {
        try
        {
            FileInfo current = new(path);
            FileInfo[] others = new DirectoryInfo(current.DirectoryName!).GetFiles(LogBootstrapper.FileSearchPattern)
                .Where(file => !string.Equals(file.FullName, current.FullName, StringComparison.OrdinalIgnoreCase))
                .OrderBy(file => file.LastWriteTimeUtc)
                .ToArray();

            long remaining = others.Sum(file => file.Length);
            long budget = Math.Max(0, totalBytes - fileBytes);

            foreach (FileInfo file in others)
            {
                if (remaining <= budget)
                {
                    break;
                }

                long length = file.Length;

                try
                {
                    file.Delete();
                    remaining -= length;
                }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
            }

            if (remaining > budget)
            {
                throw new IOException("日志目录无法释放预留空间，本次停止追加");
            }

            return underlyingStream;
        }
        catch
        {
            underlyingStream.Dispose();

            throw;
        }
    }
}
