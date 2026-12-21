using System.IO;
using Microsoft.Data.Sqlite;
using global::TY.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public sealed class ModelsUsageTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EveryReturnedWriteIsCommittedVisibleAndDoesNotLeaveTheDatabaseLocked()
    {
        using ModelsFixture fixture = new();

        for (int index = 0; index < 4; index++)
        {
            Assert.True(await fixture.Usage.TryRecordAsync(new("厂商", "模型", ModelKind.Chat, 11, 7, index % 2 == 0), Token));
            UsageSummary row = Assert.Single(await fixture.Usage.ReadAsync(Token));
            Assert.Equal(index + 1, row.Calls);
            Assert.Equal((index + 1) * 11, row.InputTokens);
            using FileStream exclusive = new(fixture.Usage.FilePath, FileMode.Open, FileAccess.Read, FileShare.None);
        }

        using SqliteConnection read = new(new SqliteConnectionStringBuilder { DataSource = fixture.Usage.FilePath, Pooling = false }.ToString());
        read.Open();
        using SqliteCommand command = read.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";
        Assert.Equal("delete", command.ExecuteScalar());
        command.CommandText = "PRAGMA synchronous;";
        Assert.Equal(2L, command.ExecuteScalar());
        command.CommandText = "SELECT COUNT(*),SUM(Input),SUM(Output),SUM(Failed) FROM Calls;";
        using SqliteDataReader rows = command.ExecuteReader();
        Assert.True(rows.Read());
        Assert.Equal(4, rows.GetInt64(0));
        Assert.Equal(44, rows.GetInt64(1));
        Assert.Equal(28, rows.GetInt64(2));
        Assert.Equal(2, rows.GetInt64(3));
    }

    [Fact]
    public async Task ConcurrentRecordsKeepExactCountsAndCancellationBeforeEntryDoesNotWrite()
    {
        using ModelsFixture fixture = new();
        using CancellationTokenSource stop = new();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Usage.TryRecordAsync(new("甲", "乙", ModelKind.Chat, 1, 2, false), stop.Token));
        Assert.False(File.Exists(fixture.Usage.FilePath));
        await Task.WhenAll(Enumerable.Range(0, 30).Select(index => fixture.Usage.TryRecordAsync(
            new("甲", "乙", ModelKind.Chat, index, 2, index % 3 == 0),
            Token)));
        UsageSummary row = Assert.Single(await fixture.Usage.ReadAsync(Token));
        Assert.Equal(30, row.Calls);
        Assert.Equal(435, row.InputTokens);
        Assert.Equal(60, row.OutputTokens);
        Assert.Equal(10, row.Failures);
    }

    [Fact]
    public async Task AFailedOpenCanBeRetriedWithoutKeepingAConnectionOrCommandAttached()
    {
        using ModelsFixture fixture = new();
        Directory.CreateDirectory(fixture.Usage.DirectoryPath);
        Directory.CreateDirectory(fixture.Usage.FilePath);
        Assert.False(await fixture.Usage.TryRecordAsync(new("甲", "乙", ModelKind.Chat, 1, 2, false), Token));
        Directory.Delete(fixture.Usage.FilePath);
        Assert.True(await fixture.Usage.TryRecordAsync(new("甲", "乙", ModelKind.Chat, 1, 2, false), Token));
        Assert.Equal(1, Assert.Single(await fixture.Usage.ReadAsync(Token)).Calls);
    }

    [Fact(Explicit = true)]
    public async Task ReportCommittedUsageRecording()
    {
        ProbeReport report = new("用量统计提交");
        using ModelsFixture fixture = new();

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;
            Assert.True(await report.MeasureAsync("B12 逐条提交", () => fixture.Usage.TryRecordAsync(
                new("甲", "乙", ModelKind.Chat, 10, 4, false),
                Token)));
        }

        UsageSummary row = Assert.Single(await fixture.Usage.ReadAsync(Token));
        report.Output("完整统计", $"{row.Calls}|{row.InputTokens}|{row.OutputTokens}|{row.Failures}");
        report.Write(TestContext.Current.TestOutputHelper!);
    }
}
