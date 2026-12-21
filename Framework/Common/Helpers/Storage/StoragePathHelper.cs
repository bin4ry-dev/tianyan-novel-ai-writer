using System;
using System.Collections.Concurrent;
using System.IO;

namespace TY.Framework.Common.Helpers.Storage;

public enum StorageLayer
{
    Framework,
    Modules,
    Services
}

public enum StorageZone
{
    Settings,
    Data,
    Cache
}

public interface IStoragePathHelper
{
    string Root { get; }

    bool IsPortable { get; }

    string ProjectsRoot { get; }

    string LogRoot { get; }

    string GetLayerRoot(StorageLayer layer);

    string GetFeaturePath(StorageLayer layer, string featurePath, StorageZone zone);
}

public sealed class StoragePathHelper : IStoragePathHelper
{
    public const string RootOverrideVariable = "TY_STORAGE_ROOT";

    public const string InstalledMarkerName = "安装版.标记";

    private const string StorageFolderName = "Storage";
    private const string InstalledFolderName = "天衍";
    private const string ProjectsFolderName = "Projects";
    private const string LogFolderName = "Log";
    private const string WriteProbePrefix = ".写入探测-";

    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();

    private static readonly char[] SegmentSeparators = ['\\', '/'];

    private readonly ConcurrentDictionary<string, string> _featurePaths = new();

    private readonly ConcurrentDictionary<StorageLayer, string> _layerRoots = new();

    private readonly ConcurrentDictionary<string, bool> _created = new();

    private string? _projectsRoot;

    private string? _logRoot;

    public StoragePathHelper(string root, bool isPortable)
    {
        Root = root;
        IsPortable = isPortable;
    }

    public string Root { get; }

    public bool IsPortable { get; }

    public string ProjectsRoot => _projectsRoot ??= EnsureDirectory(Path.Combine(Root, ProjectsFolderName));

    public string LogRoot => _logRoot ??= EnsureDirectory(Path.Combine(Root, LogFolderName));

    public static StoragePathHelper CreateDefault()
    {
        return Resolve(
            Environment.GetEnvironmentVariable(RootOverrideVariable),
            AppContext.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    }

    public static StoragePathHelper Resolve(string? overridden, string executableDirectory, string localApplicationData)
    {
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            return new StoragePathHelper(Path.GetFullPath(overridden), true);
        }

        if (File.Exists(Path.Combine(executableDirectory, InstalledMarkerName)))
        {
            string installed = Path.Combine(InstallDirectory(executableDirectory), StorageFolderName);

            if (CanWrite(installed))
            {
                return new StoragePathHelper(installed, false);
            }
        }
        else if (CanWrite(executableDirectory))
        {
            return new StoragePathHelper(Path.Combine(executableDirectory, StorageFolderName), true);
        }

        return new StoragePathHelper(Path.Combine(localApplicationData, InstalledFolderName, StorageFolderName), false);
    }

    private static string InstallDirectory(string executableDirectory)
    {
        string program = Path.TrimEndingDirectorySeparator(Path.GetFullPath(executableDirectory));

        return Path.GetDirectoryName(program) ?? program;
    }

    public string GetFeaturePath(StorageLayer layer, string featurePath, StorageZone zone)
    {
        string key = string.Concat(layer.ToString(), "|", featurePath, "|", zone.ToString());

        return _featurePaths.GetOrAdd(key, _ => ResolveFeaturePath(layer, featurePath, zone));
    }

    public string GetLayerRoot(StorageLayer layer)
    {
        return _layerRoots.GetOrAdd(layer, key => EnsureDirectory(Path.Combine(Root, key.ToString())));
    }

    private string ResolveFeaturePath(StorageLayer layer, string featurePath, StorageZone zone)
    {
        ValidateFeaturePath(featurePath);

        return EnsureDirectory(Path.Combine(Root, layer.ToString(), featurePath, zone.ToString()));
    }

    private static void ValidateFeaturePath(string featurePath)
    {
        if (string.IsNullOrWhiteSpace(featurePath))
        {
            throw new ArgumentException("功能路径不能为空", nameof(featurePath));
        }

        if (Path.IsPathRooted(featurePath))
        {
            throw new ArgumentException($"功能路径必须是相对路径：{featurePath}", nameof(featurePath));
        }

        foreach (string segment in featurePath.Split(SegmentSeparators))
        {
            if (string.IsNullOrWhiteSpace(segment) || segment == "." || segment == "..")
            {
                throw new ArgumentException($"功能路径含非法片段：{featurePath}", nameof(featurePath));
            }

            if (segment.IndexOfAny(InvalidNameChars) >= 0)
            {
                throw new ArgumentException($"功能路径含非法字符：{featurePath}", nameof(featurePath));
            }
        }
    }

    private string EnsureDirectory(string path)
    {
        if (_created.ContainsKey(path))
        {
            return path;
        }

        Directory.CreateDirectory(path);
        _created[path] = true;

        return path;
    }

    private static bool CanWrite(string directory)
    {
        string probe = Path.Combine(directory, WriteProbePrefix + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(directory);
            using FileStream stream = new(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);

            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
