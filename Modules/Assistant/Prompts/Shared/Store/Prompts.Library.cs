using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Assistant.Prompts;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(PromptDocument))]
internal sealed partial class PromptDocumentJson : JsonSerializerContext
{
}

public sealed record PromptDocument
{
    public string Key { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Scope { get; set; } = PromptScopes.Any;

    public string Body { get; set; } = string.Empty;

    public bool IsOverride { get; set; }

    public string UpdatedAt { get; set; } = string.Empty;
}

public sealed record PromptRecord
{
    public string Key { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string Scope { get; init; } = PromptScopes.Any;

    public string Body { get; init; } = string.Empty;

    public bool IsBuiltIn { get; init; }

    public bool IsOverridden { get; init; }

    public bool IsEnabled { get; init; } = true;

    public int Order { get; init; }
}

public sealed class PromptLibrary
{
    public const string FeaturePath = @"Assistant\Prompts";

    public const string FolderName = "提示词";

    public const string UserPrefix = "User";

    private static readonly JsonTypeInfo<PromptDocument> TypeInfo =
        JsonTypeInfoFactory.Readable<PromptDocument>(PromptDocumentJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private readonly PromptBuiltIns _builtIns;

    private readonly PromptsOptionsStore _options;

    private readonly TimeProvider _clock;

    private readonly ILogger<PromptLibrary> _logger;

    public PromptLibrary(
        IStoragePathHelper paths,
        IJsonStore store,
        PromptBuiltIns builtIns,
        PromptsOptionsStore options,
        TimeProvider clock,
        ILogger<PromptLibrary> logger)
    {
        _paths = paths;
        _store = store;
        _builtIns = builtIns;
        _options = options;
        _clock = clock;
        _logger = logger;
    }

    public string RootPath => Path.Combine(
        _paths.GetFeaturePath(StorageLayer.Modules, FeaturePath, StorageZone.Data),
        FolderName);

    public int Revision { get; private set; }

    public async Task<IReadOnlyList<PromptRecord>> ListAsync()
    {
        return await Task.Run(Merge);
    }

    public IReadOnlyList<PromptRecord> List()
    {
        return Merge();
    }

    private IReadOnlyList<PromptRecord> Merge()
    {
        IReadOnlyList<PromptDocument> documents = ReadAll();

        Dictionary<string, PromptDocument> overrides = new(StringComparer.Ordinal);

        foreach (PromptDocument document in documents)
        {
            if (document.IsOverride)
            {
                overrides.TryAdd(document.Key, document);
            }
        }

        List<PromptRecord> records = [];

        foreach (PromptEntry entry in _builtIns.Entries)
        {
            overrides.TryGetValue(entry.Key, out PromptDocument? overriding);

            records.Add(new PromptRecord
            {
                Key = entry.Key,
                Title = overriding?.Title.Length > 0 ? overriding.Title : entry.Title,
                Scope = overriding?.Scope ?? entry.Scope,
                Body = overriding?.Body.Length > 0 ? overriding.Body : _builtIns.Body(entry.Key),
                IsBuiltIn = true,
                IsOverridden = overriding is not null,
                IsEnabled = _options.Current.IsEnabled(entry.Key),
                Order = entry.Order
            });
        }

        int order = 10_000;

        foreach (PromptDocument document in documents)
        {
            if (document.IsOverride)
            {
                continue;
            }

            records.Add(new PromptRecord
            {
                Key = document.Key,
                Title = document.Title,
                Scope = document.Scope,
                Body = document.Body,
                IsBuiltIn = false,
                IsOverridden = false,
                IsEnabled = _options.Current.Enabled(document.Key, false),
                Order = order
            });

            order += 100;
        }

        return [.. records.OrderBy(record => record.Order)];
    }

    public async Task SaveAsync(PromptRecord record)
    {
        PromptDocument document = new()
        {
            Key = record.Key,
            Title = record.Title.Trim(),
            Scope = string.IsNullOrWhiteSpace(record.Scope) ? PromptScopes.Any : record.Scope.Trim(),
            Body = record.Body,
            IsOverride = record.IsBuiltIn,
            UpdatedAt = _clock.GetLocalNow().ToString("yyyy-MM-dd HH:mm")
        };

        await Task.Run(() => _store.Write(FilePath(document.Key), document, TypeInfo));

        Revision++;
    }

    public async Task<PromptRecord> CreateAsync(string title, string scope = PromptScopes.Any, string body = "")
    {
        IReadOnlyList<PromptDocument> documents = await Task.Run(ReadAll);

        int next = 1;

        while (documents.Any(document => document.Key == Key(next)))
        {
            next++;
        }

        PromptRecord record = new()
        {
            Key = Key(next),
            Title = title.Trim(),
            Scope = scope,
            Body = body,
            IsBuiltIn = false
        };

        await SaveAsync(record);

        return record;
    }

    public async Task<bool> TryDeleteAsync(string key)
    {
        string path = FilePath(key);

        try
        {
            await Task.Run(() =>
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                string backup = path + JsonStore.BackupSuffix;

                if (File.Exists(backup))
                {
                    File.Delete(backup);
                }
            });

            Revision++;

            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "删除提示词失败：{Key}", key);

            return false;
        }
    }

    private string FilePath(string key)
    {
        return Path.Combine(RootPath, key + ".json");
    }

    private static string Key(int index)
    {
        return UserPrefix + "-" + index.ToString("D4");
    }

    private IReadOnlyList<PromptDocument> ReadAll()
    {
        string root = RootPath;

        Directory.CreateDirectory(root);

        List<PromptDocument> documents = [];

        foreach (string path in Directory.GetFiles(root, "*.json"))
        {
            PromptDocument? document = _store.Read(path, TypeInfo);

            if (document is null || document.Key.Trim().Length == 0)
            {
                _logger.LogWarning("提示词文件读不出内容，已跳过：{Path}", path);

                continue;
            }

            documents.Add(document);
        }

        return documents;
    }
}
