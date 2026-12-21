using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.Common.Helpers.Versioning;
using TY.Framework.UI.Text;

namespace TY.Framework.Platform.About;

public sealed record AboutEntry(string Label, string Value);

public sealed class AboutInfo
{
    public static string ProductName => TY.Framework.UI.Text.AppText.Brand;

    private static string UnknownBuildTime => AboutText.UnknownBuildTime;

    private readonly IStoragePathHelper _paths;

    private string? _buildTime;

    public AboutInfo(IStoragePathHelper paths)
    {
        _paths = paths;
    }

    public string Version => AppVersion.Current.ToString();

    public string BuildTime => _buildTime ??= ReadBuildTime();

    public string Mode => _paths.IsPortable ? AboutText.ModePortable : AboutText.ModeInstalled;

    public string DataRoot => _paths.Root;

    public string LogRoot => _paths.LogRoot;

    public string Runtime => RuntimeInformation.FrameworkDescription;

    public string OperatingSystem => RuntimeInformation.OSDescription;

    public string Architecture => RuntimeInformation.ProcessArchitecture.ToString();

    public IReadOnlyList<AboutEntry> Describe()
    {
        return
        [
            new AboutEntry(FormText.Name, ProductName),
            new AboutEntry(AboutText.LabelVersion, Version),
            new AboutEntry(AboutText.LabelBuildTime, BuildTime),
            new AboutEntry(AboutText.LabelMode, Mode),
            new AboutEntry(AboutText.LabelDataRoot, DataRoot),
            new AboutEntry(AboutText.LabelLogRoot, LogRoot),
            new AboutEntry(AboutText.LabelRuntime, Runtime),
            new AboutEntry(AboutText.LabelOperatingSystem, OperatingSystem),
            new AboutEntry(AboutText.LabelArchitecture, Architecture)
        ];
    }

    public static string Format(IReadOnlyList<AboutEntry> entries)
    {
        return string.Join(
            Environment.NewLine,
            entries.Select(entry => entry.Label + "：" + entry.Value));
    }

    private static string ReadBuildTime()
    {
        string location = Assembly.GetExecutingAssembly().Location;

        if (string.IsNullOrEmpty(location) || !File.Exists(location))
        {
            return UnknownBuildTime;
        }

        return File.GetLastWriteTime(location).ToString("yyyy-MM-dd HH:mm");
    }
}
