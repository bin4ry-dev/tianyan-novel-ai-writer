using System;
using System.IO;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WorkActivationRecord))]
internal sealed partial class WorkActivationJson : JsonSerializerContext
{
}

public sealed class WorkActivationRecord
{
    public string WorkId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
}

public sealed class WorkActivation : IDisposable
{
    public const string ActivationFileName = "激活.json";

    private static readonly JsonTypeInfo<WorkActivationRecord> TypeInfo =
        JsonTypeInfoFactory.Readable<WorkActivationRecord>(WorkActivationJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private readonly WorkStorage _storage;

    private readonly WorkScope _scope;

    private readonly ILogger<WorkActivation> _logger;

    private readonly object _gate = new();

    private WorkActivationRecord? _remembered;

    private WorkActivationRecord? _pending;

    private bool _known;

    public WorkActivation(
        IStoragePathHelper paths,
        IJsonStore store,
        WorkStorage storage,
        WorkScope scope,
        ILogger<WorkActivation> logger)
    {
        _paths = paths;
        _store = store;
        _storage = storage;
        _scope = scope;
        _logger = logger;
    }

    public string DirectoryPath => _paths.GetFeaturePath(
        StorageLayer.Modules,
        WorkLayout.FeaturePath,
        StorageZone.Data);

    public string FilePath => Path.Combine(DirectoryPath, ActivationFileName);

    public void ApplyStored()
    {
        if (_scope.ActiveWorkId is not null)
        {
            return;
        }

        if (Known() is not { WorkId.Length: > 0 } record)
        {
            return;
        }

        if (!WorkIdentity.IsValid(record.WorkId, WorkIdentity.WorkPrefix)
            || _storage.ReadRecord(record.WorkId) is not { } stored)
        {
            _logger.LogWarning("上一次激活的作品 {WorkId} 已经不在或缺少作品信息，这一次不自动激活", record.WorkId);

            return;
        }

        _scope.Activate(record.WorkId, string.IsNullOrWhiteSpace(stored.Title) ? record.Title : stored.Title);
    }

    public async Task<string?> RememberedAsync(CancellationToken token = default)
    {
        lock (_gate)
        {
            if (_known)
            {
                return Identifier(_remembered);
            }
        }

        string path = FilePath;
        WorkActivationRecord? stored = await Task.Run(() => Stored(path), token);

        lock (_gate)
        {
            if (!_known)
            {
                _known = true;
                _remembered = stored;
            }

            return Identifier(_remembered);
        }
    }

    public void Remember(string workId, string title)
    {
        lock (_gate)
        {
            if (_known && _remembered is { } current && current.WorkId == workId && current.Title == title)
            {
                return;
            }

            WorkActivationRecord record = new() { WorkId = workId, Title = title };

            _known = true;
            _remembered = record;
            _pending = record;
        }
    }

    public void Forget(string workId)
    {
        if (Known() is { WorkId.Length: > 0 } current && current.WorkId != workId)
        {
            return;
        }

        lock (_gate)
        {
            _known = true;
            _remembered = null;
            _pending = null;
        }

        try
        {
            _store.Delete(FilePath);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "删掉作品 {WorkId} 之后没能清掉激活记录", workId);
        }
    }

    public void Dispose()
    {
        WorkActivationRecord? pending;

        lock (_gate)
        {
            pending = _pending;
            _pending = null;
        }

        if (pending is null)
        {
            return;
        }

        try
        {
            _store.Write(FilePath, pending, TypeInfo);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "记不下这一次激活的作品 {WorkId}", pending.WorkId);
        }
    }

    private WorkActivationRecord? Known()
    {
        lock (_gate)
        {
            if (_known)
            {
                return _remembered;
            }
        }

        WorkActivationRecord? stored = Stored(FilePath);

        lock (_gate)
        {
            if (!_known)
            {
                _known = true;
                _remembered = stored;
            }

            return _remembered;
        }
    }

    private static string? Identifier(WorkActivationRecord? record)
    {
        return record is { WorkId.Length: > 0 } filled ? filled.WorkId : null;
    }

    private WorkActivationRecord? Stored(string path)
    {
        try
        {
            return _store.Read(path, TypeInfo);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "读不出上一次激活的作品，这一次按第一部算");

            return null;
        }
    }
}
