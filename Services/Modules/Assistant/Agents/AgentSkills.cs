using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.Logging;
using TY.Modules.Assistant.Prompts;
using TY.Modules.Assistant.Skills;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentSkills
{
    private readonly SkillLibrary _packs;

    private readonly SkillsOptionsStore _options;

    private readonly PromptLibrary _prompts;

    private readonly PromptsOptionsStore _promptOptions;

    private readonly ILoggerFactory _loggers;

    private readonly ILogger<AgentSkills> _logger;

    private readonly SemaphoreSlim _readGate = new(1, 1);

    private string? _stamp;

    private IReadOnlyList<(SkillPack Pack, SkillPlan Plan)>? _kept;

    public AgentSkills(
        SkillLibrary packs,
        SkillsOptionsStore options,
        PromptLibrary prompts,
        PromptsOptionsStore promptOptions,
        ILoggerFactory loggers,
        ILogger<AgentSkills> logger)
    {
        _packs = packs;
        _options = options;
        _prompts = prompts;
        _promptOptions = promptOptions;
        _loggers = loggers;
        _logger = logger;
    }

    public static AgentSkillsProviderOptions Options()
    {
        return new AgentSkillsProviderOptions
        {
            DisableLoadSkillApproval = true,
            DisableReadSkillResourceApproval = true
        };
    }

    public async ValueTask<AgentSkillsProvider?> ProviderAsync(CancellationToken token)
    {
        IReadOnlyList<AgentSkill> skills = await ReadAsync(token);

        return skills.Count == 0 ? null : new AgentSkillsProvider(skills, Options(), _loggers);
    }

    public async ValueTask<IReadOnlyList<AgentSkill>> ReadAsync(CancellationToken token)
    {
        await _readGate.WaitAsync(token);

        try
        {
            IReadOnlyList<(SkillPack Pack, SkillPlan Plan)> entries =
                SynchronizationContext.Current is null && TaskScheduler.Current == TaskScheduler.Default
                    ? Read(token)
                    : await Task.Run(() => Read(token), token);
            List<AgentSkill> skills = [];

            foreach ((SkillPack pack, SkillPlan plan) in entries)
            {
                token.ThrowIfCancellationRequested();

                if (Create(pack, plan) is { } skill)
                {
                    skills.Add(skill);
                }
            }

            return skills;
        }
        finally
        {
            _readGate.Release();
        }
    }

    private IReadOnlyList<(SkillPack Pack, SkillPlan Plan)> Read(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        if (!_packs.HasPacks())
        {
            _stamp = null;
            _kept = null;

            return [];
        }

        string? stamp = _packs.Fingerprint(_prompts, _promptOptions, token);

        if (stamp is not null && stamp == _stamp && _kept is not null)
        {
            return _kept;
        }

        _options.Forget();
        _promptOptions.Forget();
        token.ThrowIfCancellationRequested();
        IReadOnlyList<SkillPack> packs = _packs.List();
        token.ThrowIfCancellationRequested();
        IReadOnlyList<PromptRecord> prompts = packs.Count == 0 ? [] : _prompts.List();
        SkillComposer composer = new(string.Empty, scope => string.Join(
            Environment.NewLine + Environment.NewLine,
            prompts.Where(record => record.IsEnabled
                    && string.Equals(record.Scope, scope, StringComparison.OrdinalIgnoreCase))
                .Select(record => record.Body.Trim())
                .Where(body => body.Length > 0)));
        List<(SkillPack Pack, SkillPlan Plan)> entries = [];
        long chars = 0;

        foreach (SkillPack pack in packs)
        {
            token.ThrowIfCancellationRequested();
            SkillPlan plan = composer.Compose(pack, packs);
            chars += pack.Title.Length + plan.Instructions.Length + plan.Body.Length;
            entries.Add((pack, plan));
        }

        if (stamp is not null && stamp == _packs.Fingerprint(_prompts, _promptOptions, token) && entries.Count <= 64 && chars <= 256 * 1024)
        {
            _stamp = stamp;
            _kept = entries;
        }
        else
        {
            _stamp = null;
            _kept = null;
        }

        return entries;
    }

    public AgentSkill? Create(SkillPack pack, SkillPlan plan)
    {
        if (!pack.IsEnabled || !plan.IsRunnable || plan.Body.Length == 0)
        {
            return null;
        }

        string name = Named(pack.Key);

        if (!AgentSkillFrontmatter.ValidateName(name, out string? badName))
        {
            _logger.LogWarning("技能名不合官方规范，这一条不进按需加载：{Key} {Reason}", pack.Key, badName);

            return null;
        }

        if (!AgentSkillFrontmatter.ValidateDescription(pack.Title, out string? badDescription))
        {
            _logger.LogWarning("技能描述不合官方规范，这一条不进按需加载：{Key} {Reason}", pack.Key, badDescription);

            return null;
        }

        return new AgentInlineSkill(name, pack.Title, plan.Body);
    }

    public static string Named(string key)
    {
        StringBuilder builder = new(key.Length);

        foreach (char symbol in key)
        {
            if (char.IsAsciiLetterOrDigit(symbol))
            {
                builder.Append(char.ToLowerInvariant(symbol));

                continue;
            }

            if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        while (builder.Length > 0 && builder[^1] == '-')
        {
            builder.Length--;
        }

        return builder.ToString();
    }
}
