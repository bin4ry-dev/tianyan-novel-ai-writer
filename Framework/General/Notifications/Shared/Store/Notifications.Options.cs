using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Controls;

namespace TY.Framework.General.Notifications;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(NotificationOptions))]
internal sealed partial class NotificationOptionsJson : JsonSerializerContext
{
}

[JsonConverter(typeof(JsonStringEnumConverter<NotificationPlacement>))]
public enum NotificationPlacement
{
    BottomRight,
    BottomLeft,
    BottomCenter,
    TopRight,
    TopLeft,
    TopCenter
}

public sealed class NotificationOptions
{
    public const NotificationPlacement DefaultPlacement = NotificationPlacement.BottomRight;

    public const int DefaultDurationSeconds = 5;

    public const int DefaultVisibleCount = 3;

    public const int MinimumDurationSeconds = 1;

    public const int MaximumDurationSeconds = 60;

    public const int MinimumVisibleCount = 1;

    public const int MaximumVisibleCount = 10;

    public const NotificationLevel DefaultMinimumLevel = NotificationLevel.Information;

    public const string DefaultQuietFrom = "22:00";

    public const string DefaultQuietTo = "07:00";

    public static IReadOnlyList<Choice<NotificationPlacement>> Placements { get; } =
    [
        new Choice<NotificationPlacement>(NotificationsText.PlacementBottomRight, NotificationPlacement.BottomRight),
        new Choice<NotificationPlacement>(NotificationsText.PlacementTopRight, NotificationPlacement.TopRight),
        new Choice<NotificationPlacement>(NotificationsText.PlacementBottomLeft, NotificationPlacement.BottomLeft),
        new Choice<NotificationPlacement>(NotificationsText.PlacementTopLeft, NotificationPlacement.TopLeft),
        new Choice<NotificationPlacement>(NotificationsText.PlacementBottomCenter, NotificationPlacement.BottomCenter),
        new Choice<NotificationPlacement>(NotificationsText.PlacementTopCenter, NotificationPlacement.TopCenter)
    ];

    public bool Enabled { get; set; } = true;

    public bool KeepVisibleOnHover { get; set; } = true;

    public bool Sound { get; set; } = true;

    public NotificationPlacement Placement { get; set; } = DefaultPlacement;

    public NotificationLevel MinimumLevel { get; set; } = DefaultMinimumLevel;

    public int DurationSeconds { get; set; } = DefaultDurationSeconds;

    public int VisibleCount { get; set; } = DefaultVisibleCount;

    public bool QuietHours { get; set; }

    public string QuietFrom { get; set; } = DefaultQuietFrom;

    public string QuietTo { get; set; } = DefaultQuietTo;

    public static bool TryReadTime(string text, out TimeOnly time)
    {
        return TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    public bool Allows(NotificationLevel level, TimeOnly now)
    {
        return Enabled && level >= MinimumLevel && !IsQuiet(now);
    }

    public bool IsQuiet(TimeOnly now)
    {
        if (!QuietHours || !TryReadTime(QuietFrom, out TimeOnly from) || !TryReadTime(QuietTo, out TimeOnly to))
        {
            return false;
        }

        if (from == to)
        {
            return false;
        }

        return from < to
            ? now >= from && now < to
            : now >= from || now < to;
    }
}

public sealed class NotificationOptionsStore
{
    public const string FeaturePath = @"General\Notifications";

    public const string FileName = "通知.json";

    private static readonly JsonTypeInfo<NotificationOptions> TypeInfo =
        JsonTypeInfoFactory.Readable<NotificationOptions>(NotificationOptionsJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private NotificationOptions _current;

    public NotificationOptionsStore(IStoragePathHelper paths, IJsonStore store)
    {
        _paths = paths;
        _store = store;
        _current = store.Read(FilePath, TypeInfo) ?? new NotificationOptions();
    }

    public string DirectoryPath => _paths.GetFeaturePath(StorageLayer.Framework, FeaturePath, StorageZone.Settings);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public NotificationOptions Current => _current;

    public async Task SaveAsync(NotificationOptions options)
    {
        await Task.Run(() => _store.Write(FilePath, options, TypeInfo));

        _current = options;
    }
}
