using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace TY.Framework.Common.Helpers.Storage;

public static class JsonTypeInfoFactory
{
    public static JsonTypeInfo<T> Readable<T>(JsonSerializerContext context)
    {
        JsonSerializerOptions options = new(context.Options)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        options.MakeReadOnly();

        return (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
    }
}

public interface IJsonStore
{
    T? Read<T>(string filePath, JsonTypeInfo<T> typeInfo) where T : class;

    void Write<T>(string filePath, T value, JsonTypeInfo<T> typeInfo) where T : class;

    void Delete(string filePath);
}

public sealed class JsonStore : IJsonStore
{
    public const string TempSuffix = ".tmp";

    public const string BackupSuffix = ".bak";

    private readonly ConcurrentDictionary<string, object> _gates = new(StringComparer.OrdinalIgnoreCase);

    public T? Read<T>(string filePath, JsonTypeInfo<T> typeInfo) where T : class
    {
        return TryRead(filePath, typeInfo) ?? TryRead(filePath + BackupSuffix, typeInfo);
    }

    public void Write<T>(string filePath, T value, JsonTypeInfo<T> typeInfo) where T : class
    {
        lock (_gates.GetOrAdd(Path.GetFullPath(filePath), _ => new object()))
        {
            WriteAtomically(filePath, value, typeInfo);
        }
    }

    public void Delete(string filePath)
    {
        lock (_gates.GetOrAdd(Path.GetFullPath(filePath), _ => new object()))
        {
            Remove(filePath);
            Remove(filePath + BackupSuffix);
            Remove(filePath + TempSuffix);
        }
    }

    private static void Remove(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static void WriteAtomically<T>(string filePath, T value, JsonTypeInfo<T> typeInfo) where T : class
    {
        string? directory = Path.GetDirectoryName(filePath);

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = filePath + TempSuffix;
        string backupPath = filePath + BackupSuffix;

        try
        {
            using (FileStream stream = new(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value, typeInfo);
                stream.Flush(true);
            }

            if (File.Exists(filePath))
            {
                File.Replace(tempPath, filePath, backupPath, true);
            }
            else
            {
                File.Move(tempPath, filePath);
            }
        }
        catch (Exception writeFailure)
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (IOException cleanupFailure)
            {
                throw new AggregateException(writeFailure, cleanupFailure);
            }

            throw;
        }
    }

    private static T? TryRead<T>(string path, JsonTypeInfo<T> typeInfo) where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using FileStream stream = File.OpenRead(path);

            return JsonSerializer.Deserialize(stream, typeInfo);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
