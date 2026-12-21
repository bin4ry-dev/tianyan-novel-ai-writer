using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using global::TY.Framework.UI.Documents;
using Xunit;

namespace TY.Tests.Framework.UI.Documents;

public class DocumentTabHostLoggingTests
{
    [Fact]
    public void 标签打开关闭保留和淘汰都只记录调试计数()
    {
        TabLogger logger = new();
        DocumentTabHost host = new(logger, () => new object());

        host.Open("私有标识一", "私有稿件标题一", new object());
        host.Open("私有标识二", "私有稿件标题二", new object());
        host.CloseOthersCommand.Execute(null);
        host.Close(host.ActiveTab!);

        for (int index = 0; index <= DocumentTabHost.MaxOpenDocuments; index++)
        {
            host.Open($"私有标识-{index}", $"私有稿件标题-{index}", new object());
        }

        host.CloseAllCommand.Execute(null);

        Assert.Same(host.Home, host.ActiveTab);
        Assert.NotEmpty(logger.Entries);
        Assert.All(logger.Entries, entry =>
        {
            Assert.Equal(LogLevel.Debug, entry.Level);
            Assert.Null(entry.Failure);
            Assert.DoesNotContain("私有", entry.Message, StringComparison.Ordinal);
            Assert.All(entry.Values, value => Assert.IsType<int>(value));
        });
    }

    private sealed record TabEntry(LogLevel Level, string Message, Exception? Failure, object?[] Values);

    private sealed class TabLogger : ILogger<DocumentTabHost>
    {
        public List<TabEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            object?[] values = state is IEnumerable<KeyValuePair<string, object?>> fields
                ? [.. fields.Where(field => field.Key != "{OriginalFormat}").Select(field => field.Value)]
                : [];

            Entries.Add(new TabEntry(logLevel, formatter(state, exception), exception, values));
        }
    }
}
