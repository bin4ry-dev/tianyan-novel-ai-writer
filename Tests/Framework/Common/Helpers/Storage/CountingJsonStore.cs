using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization.Metadata;
using global::TY.Framework.Common.Helpers.Storage;

namespace TY.Tests.Framework.Common.Helpers.Storage;

public sealed class CountingJsonStore : IJsonStore
{
    private readonly JsonStore _inner = new();

    public List<string> Reads { get; } = [];

    public List<int> ReadThreads { get; } = [];

    public List<string> Writes { get; } = [];

    public List<int> WriteThreads { get; } = [];

    public List<string> Deletes { get; } = [];

    public bool FailWrites { get; set; }

    public Func<string, bool>? RejectWrite { get; set; }

    public Action<string>? AfterRead { get; set; }

    public Action<string>? AfterWrite { get; set; }

    public T? Read<T>(string filePath, JsonTypeInfo<T> typeInfo) where T : class
    {
        Reads.Add(filePath);
        ReadThreads.Add(Environment.CurrentManagedThreadId);

        T? value = _inner.Read(filePath, typeInfo);
        AfterRead?.Invoke(filePath);

        return value;
    }

    public void Write<T>(string filePath, T value, JsonTypeInfo<T> typeInfo) where T : class
    {
        Writes.Add(filePath);
        WriteThreads.Add(Environment.CurrentManagedThreadId);

        if (FailWrites || RejectWrite?.Invoke(filePath) == true)
        {
            throw new IOException("测试用写入失败");
        }

        _inner.Write(filePath, value, typeInfo);
        AfterWrite?.Invoke(filePath);
    }

    public void Delete(string filePath)
    {
        Deletes.Add(filePath);

        _inner.Delete(filePath);
    }
}
