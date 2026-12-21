using System;
using System.IO;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.General.Language;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(LanguageOptions))]
internal sealed partial class LanguageOptionsJson : JsonSerializerContext
{
}

[JsonConverter(typeof(JsonStringEnumConverter<RegionFormatSource>))]
public enum RegionFormatSource
{
    FollowLanguage,
    FollowSystem
}

public sealed class LanguageOptions
{
    public string Tag { get; set; } = LanguageCatalog.FollowSystemTag;

    public RegionFormatSource RegionFormat { get; set; } = RegionFormatSource.FollowLanguage;

    public LanguageOptions Normalized()
    {
        return new LanguageOptions
        {
            Tag = Tag is not null && LanguageCatalog.IsKnown(Tag) ? Tag : LanguageCatalog.FollowSystemTag,
            RegionFormat = Enum.IsDefined(RegionFormat) ? RegionFormat : RegionFormatSource.FollowLanguage
        };
    }
}

public sealed class LanguageOptionsStore
{
    public const string FeaturePath = @"General\Language";

    public const string FileName = "语言.json";

    private static readonly JsonTypeInfo<LanguageOptions> TypeInfo =
        JsonTypeInfoFactory.Readable<LanguageOptions>(LanguageOptionsJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private LanguageOptions _current;

    public LanguageOptionsStore(IStoragePathHelper paths, IJsonStore store)
    {
        _paths = paths;
        _store = store;
        _current = (store.Read(FilePath, TypeInfo) ?? new LanguageOptions()).Normalized();
    }

    public string DirectoryPath => _paths.GetFeaturePath(StorageLayer.Framework, FeaturePath, StorageZone.Settings);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public LanguageOptions Current => _current;

    public async Task SaveAsync(LanguageOptions options)
    {
        LanguageOptions normalized = options.Normalized();

        await Task.Run(() => _store.Write(FilePath, normalized, TypeInfo));

        _current = normalized;
    }
}
