using System;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using global::TY.Framework.Common.Helpers.Storage;

namespace TY.Tests.Framework.Common.Helpers.Storage;

public sealed class BlockingJsonStore : IJsonStore, IDisposable
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);

    private readonly JsonStore _inner = new();

    public ManualResetEventSlim Entered { get; } = new();

    public ManualResetEventSlim Release { get; } = new();

    public T? Read<T>(string filePath, JsonTypeInfo<T> typeInfo) where T : class
    {
        Entered.Set();
        Release.Wait(Budget);

        return _inner.Read(filePath, typeInfo);
    }

    public void Write<T>(string filePath, T value, JsonTypeInfo<T> typeInfo) where T : class
    {
        _inner.Write(filePath, value, typeInfo);
    }

    public void Delete(string filePath)
    {
        _inner.Delete(filePath);
    }

    public void Dispose()
    {
        Entered.Dispose();
        Release.Dispose();
    }
}
