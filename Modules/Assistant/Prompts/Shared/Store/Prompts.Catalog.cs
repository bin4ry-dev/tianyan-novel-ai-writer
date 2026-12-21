using System;
using System.Collections.Generic;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Assistant.Prompts;

public sealed class PromptCatalog : IPromptCatalog
{
    private readonly PromptLibrary _library;

    private readonly PromptsOptionsStore _options;

    private readonly Dictionary<string, PromptRecord?> _chosen = new(StringComparer.Ordinal);

    private readonly object _gate = new();

    private int _cached = -1;

    public PromptCatalog(PromptLibrary library, PromptsOptionsStore options)
    {
        _library = library;
        _options = options;
    }

    public int Revision => _library.Revision + _options.Revision;

    public string ForDomain(string domainKey)
    {
        return Chosen(domainKey)?.Body.Trim() ?? string.Empty;
    }

    public int TargetWords(string domainKey)
    {
        return Chosen(domainKey) is { } chosen ? PromptSpecs.TargetWords(chosen.Body) : 0;
    }

    private PromptRecord? Chosen(string domainKey)
    {
        if (string.IsNullOrEmpty(domainKey))
        {
            return null;
        }

        int revision = Revision;

        lock (_gate)
        {
            if (_cached != revision)
            {
                _chosen.Clear();
                _cached = revision;
            }
            else if (_chosen.TryGetValue(domainKey, out PromptRecord? kept))
            {
                return kept;
            }

            PromptRecord? chosen = Pick(domainKey);

            _chosen[domainKey] = chosen;

            return chosen;
        }
    }

    private PromptRecord? Pick(string domainKey)
    {
        PromptRecord? chosen = null;

        foreach (PromptRecord record in _library.List())
        {
            if (!record.IsEnabled
                || !string.Equals(record.Scope, domainKey, StringComparison.Ordinal))
            {
                continue;
            }

            if (chosen is null || (!record.IsBuiltIn && chosen.IsBuiltIn))
            {
                chosen = record;
            }
        }

        return chosen;
    }
}
