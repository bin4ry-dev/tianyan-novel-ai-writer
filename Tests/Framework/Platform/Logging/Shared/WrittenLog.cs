using System;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging;
using Serilog.Core;
using Serilog.Extensions.Logging;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.Platform.Logging;

namespace TY.Tests.Framework.Platform.Logging;

public sealed class WrittenLog : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "天衍日志落盘-" + Guid.NewGuid().ToString("N"));

    private readonly StoragePathHelper _paths;

    private readonly Logger _logger;

    private readonly SerilogLoggerFactory _factory;

    public WrittenLog()
    {
        _paths = new StoragePathHelper(_root, true);
        _logger = LogBootstrapper.Create(_paths, new LogOptions(), new LoggingLevelSwitch());
        _factory = new SerilogLoggerFactory(_logger, false);
    }

    public ILogger<T> For<T>()
    {
        return _factory.CreateLogger<T>();
    }

    public string Read()
    {
        _logger.Dispose();

        return string.Concat(Directory
            .GetFiles(_paths.LogRoot, LogBootstrapper.FileSearchPattern)
            .Select(File.ReadAllText));
    }

    public void Dispose()
    {
        _logger.Dispose();
        _factory.Dispose();

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }
}
