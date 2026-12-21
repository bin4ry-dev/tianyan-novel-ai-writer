using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.Appearance.Themes;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ThemeOptions))]
internal sealed partial class ThemeOptionsJson : JsonSerializerContext
{
}

public sealed class ThemeOptions
{
    public const string DefaultThemeId = ThemePalettes.LightId;

    public string ThemeId { get; set; } = DefaultThemeId;

    public List<CustomPalette> Custom { get; set; } = new();
}

public sealed class ThemeOptionsStore
{
    public const string FeaturePath = @"Appearance\Themes";

    public const string FileName = "主题.json";

    private static readonly JsonTypeInfo<ThemeOptions> TypeInfo =
        JsonTypeInfoFactory.Readable<ThemeOptions>(ThemeOptionsJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private ThemeOptions _current;

    public ThemeOptionsStore(IStoragePathHelper paths, IJsonStore store)
    {
        _paths = paths;
        _store = store;
        _current = store.Read(FilePath, TypeInfo) ?? new ThemeOptions();
    }

    public string DirectoryPath => _paths.GetFeaturePath(StorageLayer.Framework, FeaturePath, StorageZone.Settings);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public ThemeOptions Current => _current;

    public async Task SaveAsync(ThemeOptions options)
    {
        await Task.Run(() => _store.Write(FilePath, options, TypeInfo));

        _current = options;
    }
}
