using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Resources;

namespace TY.Framework.UI.Icons;

public static class IconCache
{
    private const string PackPrefix = "pack://application:,,,/";

    private const string ComponentSuffix = ";component/";

    private static readonly ConcurrentDictionary<(string Path, int Width), BitmapSource> Decoded = new();

    private static readonly ConcurrentDictionary<(string Path, int Pixels), BitmapSource> Frames = new();

    private static string? _root;

    public static BitmapSource Load(string path, int decodePixelWidth = 0)
    {
        return Decoded.GetOrAdd((path, decodePixelWidth), key => Decode(key.Path, key.Width));
    }

    public static BitmapSource LoadFrame(string path, int targetPixels)
    {
        return Frames.GetOrAdd((path, targetPixels), key => PickFrame(key.Path, key.Pixels));
    }

    public static ImageSource? TryLoad(string path, int decodePixelWidth = 0)
    {
        return Guarded(() => Load(path, decodePixelWidth));
    }

    public static ImageSource? TryLoadFrame(string path, int targetPixels)
    {
        return Guarded(() => LoadFrame(path, targetPixels));
    }

    private static ImageSource? Guarded(Func<BitmapSource> load)
    {
        try
        {
            return load();
        }
        catch (Exception failure) when (failure is UriFormatException
            or IOException
            or NotSupportedException
            or InvalidOperationException)
        {
            return null;
        }
    }

    private static BitmapSource PickFrame(string path, int targetPixels)
    {
        StreamResourceInfo resource = Application.GetResourceStream(Resolve(path))
            ?? throw new IOException($"找不到图标资源：{path}");

        using Stream stream = resource.Stream;

        BitmapDecoder decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);

        BitmapFrame frame = decoder.Frames
            .OrderBy(candidate => Math.Abs(candidate.PixelWidth - targetPixels))
            .ThenByDescending(candidate => candidate.PixelWidth)
            .First();

        frame.Freeze();

        return frame;
    }

    private static BitmapSource Decode(string path, int decodePixelWidth)
    {
        BitmapImage image = new();

        image.BeginInit();
        image.UriSource = Resolve(path);
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.None;

        if (decodePixelWidth > 0)
        {
            image.DecodePixelWidth = decodePixelWidth;
        }

        image.EndInit();
        image.Freeze();

        return image;
    }

    private static Uri Resolve(string path)
    {
        return Uri.TryCreate(path, UriKind.Absolute, out Uri? absolute)
            ? absolute
            : new Uri(Root() + path.TrimStart('/'), UriKind.Absolute);
    }

    private static string Root()
    {
        return _root ??= PackPrefix
            + typeof(IconCache).Assembly.GetName().Name
            + ComponentSuffix;
    }
}
