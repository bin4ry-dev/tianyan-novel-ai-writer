using System;
using System.Threading.Tasks;

namespace TY.Framework.Common.Contracts;

public sealed class DefaultsScope
{
    private readonly Func<Task> _reset;

    public DefaultsScope(string key, string displayName, Func<Task> reset)
    {
        Key = key;
        DisplayName = displayName;
        _reset = reset;
    }

    public string Key { get; }

    public string DisplayName { get; }

    public Task ResetAsync()
    {
        return _reset();
    }
}
