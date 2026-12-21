using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.General.Notifications;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(NotificationLog))]
internal sealed partial class NotificationLogJson : JsonSerializerContext
{
}

public sealed class NotificationRecord
{
    public DateTimeOffset Moment { get; set; }

    public NotificationLevel Level { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    [JsonIgnore]
    public string MomentText => Moment.LocalDateTime.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);

    [JsonIgnore]
    public string LevelName => NotificationLevels.Describe(Level);

    public string Describe()
    {
        return $"{Moment.LocalDateTime:yyyy-MM-dd HH:mm:ss}　{LevelName}　{Title}　{Message}";
    }
}

public sealed class NotificationLog
{
    public List<NotificationRecord> Records { get; set; } = new();
}

public sealed class NotificationHistory : IDisposable
{
    public const string FileName = "历史.json";

    public const int Capacity = 100;

    private static readonly JsonTypeInfo<NotificationLog> TypeInfo =
        JsonTypeInfoFactory.Readable<NotificationLog>(NotificationLogJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private readonly ILogger<NotificationHistory> _logger;

    private readonly object _gate = new();

    private readonly object _loadGate = new();

    private readonly List<NotificationRecord> _fresh = [];

    private List<NotificationRecord>? _stored;

    private IReadOnlyList<NotificationRecord>? _snapshot;

    private bool _dirty;

    public NotificationHistory(IStoragePathHelper paths, IJsonStore store, ILogger<NotificationHistory> logger)
    {
        _paths = paths;
        _store = store;
        _logger = logger;
    }

    public event EventHandler? Changed;

    public bool IsLoaded
    {
        get
        {
            lock (_gate)
            {
                return _stored is not null;
            }
        }
    }

    public string DirectoryPath =>
        _paths.GetFeaturePath(StorageLayer.Framework, NotificationOptionsStore.FeaturePath, StorageZone.Data);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public IReadOnlyList<NotificationRecord> Records
    {
        get
        {
            EnsureStored();

            lock (_gate)
            {
                return _snapshot ??= Compose();
            }
        }
    }

    public void Add(NotificationLevel level, string title, string message)
    {
        NotificationRecord record = new()
        {
            Moment = DateTimeOffset.Now,
            Level = level,
            Title = title,
            Message = message
        };

        lock (_gate)
        {
            _fresh.Insert(0, record);

            if (_fresh.Count > Capacity)
            {
                _fresh.RemoveRange(Capacity, _fresh.Count - Capacity);
            }

            _snapshot = null;
            _dirty = true;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        lock (_gate)
        {
            _fresh.Clear();
            _stored = [];
            _snapshot = [];
            _dirty = true;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Flush()
    {
        NotificationLog? snapshot = TakeDirtySnapshot();

        if (snapshot is null)
        {
            return;
        }

        try
        {
            _store.Write(FilePath, snapshot, TypeInfo);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or AggregateException)
        {
            _logger.LogWarning(failure, "通知历史写入失败");
        }
    }

    public void Dispose()
    {
        Flush();
    }

    private bool IsDirty
    {
        get
        {
            lock (_gate)
            {
                return _dirty;
            }
        }
    }

    private NotificationLog? TakeDirtySnapshot()
    {
        if (!IsDirty)
        {
            return null;
        }

        EnsureStored();

        lock (_gate)
        {
            if (!_dirty)
            {
                return null;
            }

            _dirty = false;

            return new NotificationLog { Records = [.. Compose()] };
        }
    }

    private void EnsureStored()
    {
        if (IsLoaded)
        {
            return;
        }

        lock (_loadGate)
        {
            if (IsLoaded)
            {
                return;
            }

            List<NotificationRecord> loaded = Load();

            lock (_gate)
            {
                _stored ??= loaded;
            }
        }
    }

    private IReadOnlyList<NotificationRecord> Compose()
    {
        List<NotificationRecord> stored = _stored ?? [];

        if (_fresh.Count == 0)
        {
            return stored;
        }

        List<NotificationRecord> merged = new(Math.Min(Capacity, _fresh.Count + stored.Count));

        merged.AddRange(_fresh);
        merged.AddRange(stored.Take(Capacity - _fresh.Count));

        return merged;
    }

    private List<NotificationRecord> Load()
    {
        try
        {
            return _store.Read(FilePath, TypeInfo)?.Records ?? [];
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "通知历史读取失败");

            return [];
        }
    }
}
