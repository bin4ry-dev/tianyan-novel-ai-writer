using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Assistant.Models;

public sealed record UsageRecord(
    string ProviderKey,
    string ModelId,
    ModelKind Kind,
    long InputTokens,
    long OutputTokens,
    bool Failed);

public sealed record UsageSummary(
    string ProviderKey,
    string ModelId,
    long Calls,
    long Failures,
    long InputTokens,
    long OutputTokens)
{
    public double FailureRate => Calls == 0 ? 0 : (double)Failures / Calls;
}

public sealed class ModelUsageStore : IDisposable
{
    public const string FileName = "统计.db";

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS Calls (
            At TEXT NOT NULL,
            Provider TEXT NOT NULL,
            Model TEXT NOT NULL,
            Kind TEXT NOT NULL,
            Input INTEGER NOT NULL,
            Output INTEGER NOT NULL,
            Failed INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS CallsByModel ON Calls (Provider, Model);
        """;

    private const string Insert = """
        INSERT INTO Calls (At, Provider, Model, Kind, Input, Output, Failed)
        VALUES ($at, $provider, $model, $kind, $input, $output, $failed);
        """;

    private const string Totals = """
        SELECT Provider, Model, COUNT(*), SUM(Failed), SUM(Input), SUM(Output)
        FROM Calls
        GROUP BY Provider, Model
        ORDER BY COUNT(*) DESC;
        """;

    private readonly IStoragePathHelper _paths;

    private readonly TimeProvider _clock;

    private readonly ILogger<ModelUsageStore> _logger;

    private readonly object _gate = new();

    private bool _ready;

    private SqliteCommand? _insert;

    private bool _disposed;

    public ModelUsageStore(IStoragePathHelper paths, TimeProvider clock, ILogger<ModelUsageStore> logger)
    {
        _paths = paths;
        _clock = clock;
        _logger = logger;
    }

    public string DirectoryPath =>
        _paths.GetFeaturePath(StorageLayer.Modules, ModelsOptionsStore.FeaturePath, StorageZone.Data);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public async Task<bool> TryRecordAsync(UsageRecord record, CancellationToken cancellationToken)
    {
        return await Task.Run(() => Write(record), cancellationToken);
    }

    public async Task<IReadOnlyList<UsageSummary>> ReadAsync(CancellationToken cancellationToken)
    {
        return await Task.Run(Read, cancellationToken);
    }

    private bool Write(UsageRecord record)
    {
        lock (_gate)
        {
            try
            {
                using SqliteConnection connection = Open();
                SqliteCommand command = _insert ??= InsertCommand();
                command.Connection = connection;

                try
                {
                    command.Parameters[0].Value = _clock.GetUtcNow().ToString("O", CultureInfo.InvariantCulture);
                    command.Parameters[1].Value = record.ProviderKey;
                    command.Parameters[2].Value = record.ModelId;
                    command.Parameters[3].Value = record.Kind.ToString();
                    command.Parameters[4].Value = record.InputTokens;
                    command.Parameters[5].Value = record.OutputTokens;
                    command.Parameters[6].Value = record.Failed ? 1 : 0;
                    command.ExecuteNonQuery();

                    return true;
                }
                finally
                {
                    command.Connection = null;
                }
            }
            catch (Exception failure) when (failure is SqliteException or IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(failure, "调用统计写不进去，这一条丢了，生成本身不受影响");

                return false;
            }
        }
    }

    private IReadOnlyList<UsageSummary> Read()
    {
        lock (_gate)
        {
            try
            {
                using SqliteConnection connection = Open();
                using SqliteCommand command = connection.CreateCommand();

                command.CommandText = Totals;

                using SqliteDataReader reader = command.ExecuteReader();

                List<UsageSummary> rows = [];

                while (reader.Read())
                {
                    rows.Add(new UsageSummary(
                        reader.GetString(0),
                        reader.GetString(1),
                        reader.GetInt64(2),
                        reader.GetInt64(3),
                        reader.GetInt64(4),
                        reader.GetInt64(5)));
                }

                return rows;
            }
            catch (Exception failure) when (failure is SqliteException or IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(failure, "调用统计读不出来，按空清单处理");

                return [];
            }
        }
    }

    private static SqliteCommand InsertCommand()
    {
        SqliteCommand command = new(Insert);
        command.Parameters.Add("$at", SqliteType.Text);
        command.Parameters.Add("$provider", SqliteType.Text);
        command.Parameters.Add("$model", SqliteType.Text);
        command.Parameters.Add("$kind", SqliteType.Text);
        command.Parameters.Add("$input", SqliteType.Integer);
        command.Parameters.Add("$output", SqliteType.Integer);
        command.Parameters.Add("$failed", SqliteType.Integer);

        return command;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _insert?.Dispose();
            _insert = null;
        }
    }

    private SqliteConnection Open()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Directory.CreateDirectory(DirectoryPath);

        SqliteConnection connection = new(new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString());

        try
        {
            connection.Open();

            if (!_ready)
            {
                using SqliteCommand schema = connection.CreateCommand();
                schema.CommandText = Schema;
                schema.ExecuteNonQuery();
                _ready = true;
            }

            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}

public sealed class UsageChatClient : DelegatingChatClient
{
    private readonly ModelUsageStore _store;

    private readonly string _providerKey;

    private readonly string _modelId;

    public UsageChatClient(IChatClient inner, ModelUsageStore store, string providerKey, string modelId)
        : base(inner)
    {
        _store = store;
        _providerKey = providerKey;
        _modelId = modelId;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            ChatResponse response = await base.GetResponseAsync(messages, options, cancellationToken);

            await Record(
                response.Usage?.InputTokenCount ?? 0,
                response.Usage?.OutputTokenCount ?? 0,
                false,
                cancellationToken);

            return response;
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            await Record(0, 0, true, CancellationToken.None);

            throw;
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        long input = 0;
        long output = 0;

        IAsyncEnumerator<ChatResponseUpdate> stream =
            base.GetStreamingResponseAsync(messages, options, cancellationToken).GetAsyncEnumerator(cancellationToken);

        try
        {
            while (true)
            {
                ChatResponseUpdate update;

                try
                {
                    if (!await stream.MoveNextAsync())
                    {
                        break;
                    }

                    update = stream.Current;
                }
                catch (Exception failure) when (failure is not OperationCanceledException)
                {
                    await Record(0, 0, true, CancellationToken.None);

                    throw;
                }

                Tally(update, ref input, ref output);

                yield return update;
            }
        }
        finally
        {
            await stream.DisposeAsync();
        }

        await Record(input, output, false, cancellationToken);
    }

    private static void Tally(ChatResponseUpdate update, ref long input, ref long output)
    {
        IList<AIContent> contents = update.Contents;

        for (int index = 0; index < contents.Count; index++)
        {
            if (contents[index] is UsageContent spent)
            {
                input += spent.Details.InputTokenCount ?? 0;
                output += spent.Details.OutputTokenCount ?? 0;
            }
        }
    }

    private async Task Record(long input, long output, bool failed, CancellationToken cancellationToken)
    {
        await _store.TryRecordAsync(
            new UsageRecord(_providerKey, _modelId, ModelKind.Chat, input, output, failed),
            cancellationToken);
    }
}
