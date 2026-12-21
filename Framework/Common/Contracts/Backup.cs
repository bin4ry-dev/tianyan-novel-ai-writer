using System;

namespace TY.Framework.Common.Contracts;

public sealed class BackupSource
{
    private readonly Func<string> _resolve;

    private string? _root;

    public BackupSource(string key, string displayName, Func<string> resolve)
    {
        Key = key;
        DisplayName = displayName;
        _resolve = resolve;
    }

    public string Key { get; }

    public string DisplayName { get; }

    public string RootPath => _root ??= _resolve();
}

public sealed class BackupGuard
{
    private readonly Func<string?> _refusal;

    private readonly Action _prepare;

    private readonly Action _settle;

    public BackupGuard(Func<string?> refusal, Action prepare, Action settle)
    {
        _refusal = refusal;
        _prepare = prepare;
        _settle = settle;
    }

    public string? Refusal()
    {
        return _refusal();
    }

    public void Prepare()
    {
        _prepare();
    }

    public void Settle()
    {
        _settle();
    }
}
