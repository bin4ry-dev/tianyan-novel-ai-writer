using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Controls;

namespace TY.Framework.Data.Backup;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(BackupOptions))]
internal sealed partial class BackupOptionsJson : JsonSerializerContext
{
}

public sealed class BackupOptions
{
    public const int DefaultRetainedCount = 10;

    public int RetainedCount { get; set; } = DefaultRetainedCount;

    public BackupOptions Normalized()
    {
        return new BackupOptions
        {
            RetainedCount = BackupRetention.Snap(RetainedCount)
        };
    }
}

public static class BackupRetention
{
    public static IReadOnlyList<int> Counts { get; } = [3, 5, 10, 20, 50];

    public static IReadOnlyList<Choice<int>> Choices { get; } =
        [.. Counts.Select(count => new Choice<int>(BackupText.RetentionCount(count), count))];

    public static int Snap(int count)
    {
        return Counts
            .OrderBy(offered => Math.Abs(offered - count))
            .ThenBy(offered => offered)
            .First();
    }
}

public sealed class BackupOptionsStore
{
    public const string FeaturePath = @"Data\Backup";

    public const string FileName = "备份.json";

    private static readonly JsonTypeInfo<BackupOptions> TypeInfo =
        JsonTypeInfoFactory.Readable<BackupOptions>(BackupOptionsJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private BackupOptions _current;

    public BackupOptionsStore(IStoragePathHelper paths, IJsonStore store)
    {
        _paths = paths;
        _store = store;
        _current = (store.Read(FilePath, TypeInfo) ?? new BackupOptions()).Normalized();
    }

    public string DirectoryPath => _paths.GetFeaturePath(StorageLayer.Framework, FeaturePath, StorageZone.Settings);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public BackupOptions Current => _current;

    public async Task SaveAsync(BackupOptions options)
    {
        BackupOptions normalized = options.Normalized();

        await Task.Run(() => _store.Write(FilePath, normalized, TypeInfo));

        _current = normalized;
    }

    public Task ResetAsync()
    {
        return SaveAsync(new BackupOptions());
    }
}
