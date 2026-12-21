using System;
using System.Collections.Generic;
using System.Linq;
using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Modules.Works;

public sealed class StubDomainSource : IAgentDomainSource
{
    private readonly Dictionary<string, IAgentDomain> _byKey;

    public StubDomainSource(params IAgentDomain[] domains)
    {
        _byKey = domains.ToDictionary(domain => domain.Key, StringComparer.Ordinal);
    }

    public IReadOnlyList<IAgentDomain> All => [.. _byKey.Values];

    public IAgentDomain? Find(string? key)
    {
        return key is { Length: > 0 } && _byKey.TryGetValue(key, out IAgentDomain? domain) ? domain : null;
    }
}
