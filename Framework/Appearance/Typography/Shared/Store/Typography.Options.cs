using System;
using System.IO;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.Appearance.Typography;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(TypographyOptions))]
internal sealed partial class TypographyOptionsJson : JsonSerializerContext
{
}

[JsonConverter(typeof(JsonStringEnumConverter<TypographyWeight>))]
public enum TypographyWeight
{
    Normal,
    Medium,
    SemiBold
}

public sealed class TypographyOptions
{
    public const string SystemFamily = "";

    public const string BuiltInMonoFamily = "";

    public const double DefaultSize = 13;

    public const double MinimumSize = 11;

    public const double MaximumSize = 20;

    public const double DefaultScale = 1;

    public const double MinimumScale = 0.8;

    public const double MaximumScale = 1.5;

    public string Family { get; set; } = SystemFamily;

    public string MonoFamily { get; set; } = BuiltInMonoFamily;

    public double Size { get; set; } = DefaultSize;

    public TypographyWeight Weight { get; set; } = TypographyWeight.Normal;

    public double Scale { get; set; } = DefaultScale;

    public TypographyOptions Normalized()
    {
        return new TypographyOptions
        {
            Family = Family ?? SystemFamily,
            MonoFamily = MonoFamily ?? BuiltInMonoFamily,
            Size = Math.Clamp(Math.Round(Size, MidpointRounding.AwayFromZero), MinimumSize, MaximumSize),
            Weight = Enum.IsDefined(Weight) ? Weight : TypographyWeight.Normal,
            Scale = Math.Clamp(Math.Round(Scale * 20, MidpointRounding.AwayFromZero) / 20, MinimumScale, MaximumScale)
        };
    }
}

public sealed class TypographyOptionsStore
{
    public const string FeaturePath = @"Appearance\Typography";

    public const string FileName = "字体.json";

    private static readonly JsonTypeInfo<TypographyOptions> TypeInfo =
        JsonTypeInfoFactory.Readable<TypographyOptions>(TypographyOptionsJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private TypographyOptions _current;

    public TypographyOptionsStore(IStoragePathHelper paths, IJsonStore store)
    {
        _paths = paths;
        _store = store;
        _current = (store.Read(FilePath, TypeInfo) ?? new TypographyOptions()).Normalized();
    }

    public string DirectoryPath => _paths.GetFeaturePath(StorageLayer.Framework, FeaturePath, StorageZone.Settings);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public TypographyOptions Current => _current;

    public async Task SaveAsync(TypographyOptions options)
    {
        TypographyOptions normalized = options.Normalized();

        await Task.Run(() => _store.Write(FilePath, normalized, TypeInfo));

        _current = normalized;
    }
}
