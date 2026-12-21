using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using TY.Modules.Assistant.Models;
using TY.Modules.Assistant.Prompts;

namespace TY.Modules.Assistant.Skills;

public sealed partial class SkillItem : ObservableObject
{
    public SkillItem(SkillPack pack, SkillPlan plan)
    {
        Pack = pack;
        Plan = plan;
        _isEnabled = pack.IsEnabled;
    }

    public SkillPack Pack { get; }

    public SkillPlan Plan { get; }

    public string Key => Pack.Key;

    public string Title => Pack.Title;

    public bool IsBuiltIn => Pack.IsBuiltIn;

    public string Badges => _badges ??= string.Join(" · ", Marks());

    [ObservableProperty]
    private bool _isEnabled;

    private string? _badges;

    private IEnumerable<string> Marks()
    {
        yield return Pack.IsBuiltIn ? SkillsText.LabelBuiltIn : SkillsText.LabelUser;

        if (Pack.IsOverridden)
        {
            yield return SkillsText.LabelOverridden;
        }

        yield return PromptScopeText.Describe(Pack.PromptScope);
        yield return SkillsTextMap.Orchestration(Pack.Orchestration);
        yield return SkillsTextMap.Output(Pack.Output);

        if (Pack.Children.Count > 0)
        {
            yield return SkillsText.SummaryChildren(Pack.Children.Count);
        }

        yield return Plan.IsRunnable
            ? SkillsText.StatusRunnable
            : SkillsText.StatusMissing(string.Join("、", Plan.Missing));
    }
}

public sealed record SkillChoice(string Key, string Title);

public sealed class SkillsSession
{
    private readonly SkillLibrary _library;

    private readonly SkillsOptionsStore _options;

    private readonly PromptLibrary _prompts;

    private readonly PromptsOptionsStore _promptOptions;

    private bool _loaded;

    private SkillComposer _composer = new(string.Empty, _ => string.Empty);

    private (DateTime Options, DateTime Packs, DateTime PromptOptions, DateTime Prompts) _stamp;

    public SkillsSession(
        SkillLibrary library,
        SkillsOptionsStore options,
        PromptLibrary prompts,
        PromptsOptionsStore promptOptions)
    {
        _library = library;
        _options = options;
        _prompts = prompts;
        _promptOptions = promptOptions;

        Scopes = [.. PromptScopes.All.Select(scope => new SkillChoice(scope, PromptScopeText.Describe(scope)))];
        Orchestrations = [.. Enum.GetValues<SkillOrchestration>()
            .Select(value => new SkillChoice(value.ToString(), SkillsTextMap.Orchestration(value)))];
        Outputs = [.. Enum.GetValues<SkillOutput>()
            .Select(value => new SkillChoice(value.ToString(), SkillsTextMap.Output(value)))];
        Purposes = [.. Enum.GetValues<ModelPurpose>()
            .Where(value => value is not (ModelPurpose.Embedding or ModelPurpose.Polish))
            .Select(value => new SkillChoice(value.ToString(), SkillsTextMap.Purpose(value)))];
    }

    public ObservableCollection<SkillItem> Items { get; } = [];

    public IReadOnlyList<SkillChoice> Scopes { get; }

    public IReadOnlyList<SkillChoice> Orchestrations { get; }

    public IReadOnlyList<SkillChoice> Outputs { get; }

    public IReadOnlyList<SkillChoice> Purposes { get; }

    public int Revision { get; private set; }

    public IEnumerable<SkillItem> BuiltIns => Items.Where(item => item.IsBuiltIn);

    public IEnumerable<SkillItem> Owned => Items.Where(item => !item.IsBuiltIn);

    public async Task LoadAsync()
    {
        (DateTime Options, DateTime Packs, DateTime PromptOptions, DateTime Prompts) stamp = await Task.Run(Written);

        if (_loaded && stamp == _stamp)
        {
            return;
        }

        await ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        await Task.Run(_options.Forget);
        await Task.Run(_promptOptions.Forget);

        IReadOnlyList<PromptRecord> prompts = await _prompts.ListAsync();
        IReadOnlyList<SkillPack> packs = await _library.ListAsync();

        _composer = new SkillComposer(Preamble(prompts), scope => Scoped(prompts, scope));

        Items.Clear();

        foreach (SkillPack pack in packs)
        {
            Items.Add(new SkillItem(pack, _composer.Compose(pack, packs)));
        }

        _loaded = true;
        _stamp = await Task.Run(Written);

        Revision++;
    }

    public SkillPlan Compose(SkillPack pack)
    {
        return _composer.Compose(pack, [.. Items.Select(item => item.Pack)]);
    }

    public async Task<SkillPack> CreateAsync(
        string title,
        string scope,
        ModelPurpose purpose,
        SkillOrchestration orchestration,
        SkillOutput output,
        IReadOnlyList<string> children)
    {
        SkillPack pack = await _library.CreateAsync(title, scope, purpose, orchestration, output, children);

        await ReloadAsync();

        return pack;
    }

    public async Task SaveAsync(SkillPack pack)
    {
        await _library.SaveAsync(pack);

        await ReloadAsync();
    }

    public Task<bool> TryDeleteAsync(string key)
    {
        return _library.TryDeleteAsync(key);
    }

    public async Task SaveStatesAsync()
    {
        SkillsOptions options = new()
        {
            States =
            [
                .. BuiltIns.Select(item => new SkillState { Key = item.Key, IsEnabled = item.IsEnabled })
            ]
        };

        await _options.SaveAsync(options);

        _stamp = await Task.Run(Written);
    }

    private static string Preamble(IReadOnlyList<PromptRecord> prompts)
    {
        PromptRecord? global = prompts.FirstOrDefault(record =>
            record.Key == SkillComposer.GlobalPromptKey && record.IsEnabled);

        return global?.Body ?? string.Empty;
    }

    private static string Scoped(IReadOnlyList<PromptRecord> prompts, string scope)
    {
        return string.Join(
            Environment.NewLine + Environment.NewLine,
            prompts
                .Where(record => record.IsEnabled)
                .Where(record => string.Equals(record.Scope, scope, StringComparison.OrdinalIgnoreCase))
                .Select(record => record.Body.Trim())
                .Where(body => body.Length > 0));
    }

    private (DateTime Options, DateTime Packs, DateTime PromptOptions, DateTime Prompts) Written()
    {
        return (
            Stamp(_options.FilePath),
            Folder(_library.RootPath),
            Stamp(_promptOptions.FilePath),
            Folder(_prompts.RootPath));
    }

    private static DateTime Stamp(string path)
    {
        return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
    }

    private static DateTime Folder(string path)
    {
        return Directory.Exists(path) ? Directory.GetLastWriteTimeUtc(path) : default;
    }
}
