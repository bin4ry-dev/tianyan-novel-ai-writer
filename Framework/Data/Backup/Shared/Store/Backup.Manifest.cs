using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.Data.Backup;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(BackupManifest))]
internal sealed partial class BackupManifestJson : JsonSerializerContext
{
}

public sealed class BackupScope
{
    public string Key { get; set; } = string.Empty;

    public int FileCount { get; set; }

    public long Bytes { get; set; }
}

public sealed class BackupManifest
{
    public const int CurrentVersion = 1;

    public const string FileName = "备份信息.json";

    public static JsonTypeInfo<BackupManifest> TypeInfo { get; } =
        JsonTypeInfoFactory.Readable<BackupManifest>(BackupManifestJson.Default);

    public int Version { get; set; } = CurrentVersion;

    public DateTimeOffset CreatedAt { get; set; }

    public string AppVersion { get; set; } = string.Empty;

    public int SkippedCount { get; set; }

    public List<BackupScope> Scopes { get; set; } = [];

    [JsonIgnore]
    public int FileCount => Scopes.Sum(scope => scope.FileCount);

    [JsonIgnore]
    public long TotalBytes => Scopes.Sum(scope => scope.Bytes);

    [JsonIgnore]
    public bool IsReadable => Version >= 1 && Version <= CurrentVersion;

    public static string ReadAppVersion()
    {
        return TY.Framework.Common.Helpers.Versioning.AppVersion.Current.ToString();
    }
}
