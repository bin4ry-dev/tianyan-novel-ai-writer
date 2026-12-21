using System;
using System.Collections.Generic;
using System.Linq;
using TY.Modules.Assistant.Models;
using TY.Modules.Assistant.Prompts;

namespace TY.Modules.Assistant.Skills;

public enum SkillOrchestration
{
    Single,
    Tools,
    Pipeline,
    Plan
}

public enum SkillOutput
{
    Text,
    Structured
}

public sealed record SkillPack
{
    public string Key { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string PromptScope { get; init; } = PromptScopes.Generate;

    public ModelPurpose Purpose { get; init; }

    public SkillOrchestration Orchestration { get; init; }

    public SkillOutput Output { get; init; }

    public string Domain { get; init; } = string.Empty;

    public IReadOnlyList<string> Children { get; init; } = [];

    public bool IsBuiltIn { get; init; }

    public bool IsOverridden { get; init; }

    public bool IsEnabled { get; init; } = true;

    public int Order { get; init; }

    public bool NeedsChildren => Orchestration is SkillOrchestration.Tools
        or SkillOrchestration.Pipeline
        or SkillOrchestration.Plan;
}

public sealed record SkillPlan
{
    public string Key { get; init; } = string.Empty;

    public string Instructions { get; init; } = string.Empty;

    public string Body { get; init; } = string.Empty;

    public ModelPurpose Purpose { get; init; }

    public SkillOrchestration Orchestration { get; init; }

    public SkillOutput Output { get; init; }

    public IReadOnlyList<SkillPack> Children { get; init; } = [];

    public IReadOnlyList<string> Missing { get; init; } = [];

    public bool IsRunnable => Missing.Count == 0 && Instructions.Length > 0;
}

public sealed class SkillComposer
{
    public const string GlobalPromptKey = "GlobalRules";

    private readonly string _preamble;

    private readonly Func<string, string> _scoped;

    private readonly Dictionary<string, ScopedPrompt> _cache = new(StringComparer.OrdinalIgnoreCase);

    public SkillComposer(string preamble, Func<string, string> scoped)
    {
        _preamble = preamble;
        _scoped = scoped;
    }

    public SkillPlan Compose(SkillPack pack, IReadOnlyList<SkillPack> all)
    {
        List<string> missing = [];

        ScopedPrompt own = Scoped(pack.PromptScope);

        if (own.Text.Length == 0)
        {
            missing.Add(PromptScopeText.Describe(pack.PromptScope));
        }

        List<SkillPack> children = [];

        foreach (string key in pack.Children)
        {
            SkillPack? child = all.FirstOrDefault(candidate =>
                string.Equals(candidate.Key, key, StringComparison.OrdinalIgnoreCase));

            if (child is null)
            {
                missing.Add(key);

                continue;
            }

            if (!child.IsEnabled)
            {
                continue;
            }

            children.Add(child);
        }

        if (pack.NeedsChildren && children.Count == 0)
        {
            missing.Add(SkillsText.FieldChildren);
        }

        return new SkillPlan
        {
            Key = pack.Key,
            Instructions = own.Instructions,
            Body = own.Body,
            Purpose = pack.Purpose,
            Orchestration = pack.Orchestration,
            Output = pack.Output,
            Children = children,
            Missing = missing
        };
    }

    private ScopedPrompt Scoped(string scope)
    {
        if (_cache.TryGetValue(scope, out ScopedPrompt? cached))
        {
            return cached;
        }

        string text = _scoped(scope);

        ScopedPrompt composed = new(text, text.Trim(), Join(_preamble, text));

        _cache[scope] = composed;

        return composed;
    }

    private static string Join(string global, string own)
    {
        if (global.Length == 0)
        {
            return own.Trim();
        }

        if (own.Length == 0)
        {
            return global.Trim();
        }

        return global.Trim() + Environment.NewLine + Environment.NewLine + own.Trim();
    }

    private sealed record ScopedPrompt(string Text, string Body, string Instructions);
}
