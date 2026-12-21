using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Assistant.Prompts;

public sealed class ManuscriptGenreLink : IManuscriptGenreLink
{
    private readonly PromptLibrary _library;

    private readonly PromptsOptionsStore _options;

    private readonly ILogger<ManuscriptGenreLink> _logger;

    public ManuscriptGenreLink(
        PromptLibrary library,
        PromptsOptionsStore options,
        ILogger<ManuscriptGenreLink> logger)
    {
        _library = library;
        _options = options;
        _logger = logger;
    }

    public void Enable(string genreKey)
    {
        if (string.IsNullOrWhiteSpace(genreKey))
        {
            return;
        }

        IReadOnlyList<PromptRecord> records = _library.List();

        bool matched = records.Any(record =>
            IsManuscript(record) && string.Equals(record.Key, genreKey, StringComparison.Ordinal));

        if (!matched)
        {
            _logger.LogWarning("素材题材联动找不到对应的正文提示词，这次不改启用状态：{Key}", genreKey);

            return;
        }

        List<PromptState> states = [];

        foreach (PromptRecord record in records)
        {
            bool enabled = IsManuscript(record)
                ? string.Equals(record.Key, genreKey, StringComparison.Ordinal)
                : record.IsEnabled;

            states.Add(new PromptState { Key = record.Key, IsEnabled = enabled });
        }

        _options.Save(new PromptsOptions { States = states });
    }

    private static bool IsManuscript(PromptRecord record)
    {
        return string.Equals(
            PromptCategories.Of(record.Scope),
            PromptCategories.Manuscript,
            StringComparison.Ordinal);
    }
}
