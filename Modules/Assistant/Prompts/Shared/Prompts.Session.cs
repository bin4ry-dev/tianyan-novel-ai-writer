using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Assistant.Prompts;

public sealed partial class PromptItem : ObservableObject
{
    public PromptItem(PromptRecord record, string? scopeLabel = null)
    {
        Record = record;
        _isEnabled = record.IsEnabled;
        _scopeLabel = scopeLabel;
    }

    public PromptRecord Record { get; }

    public string Key => Record.Key;

    public string Title => Record.Title;

    public bool IsBuiltIn => Record.IsBuiltIn;

    public string Badges => _badges ??= string.Join(" · ", Marks());

    [ObservableProperty]
    private bool _isEnabled;

    private string? _badges;

    private readonly string? _scopeLabel;

    private IEnumerable<string> Marks()
    {
        yield return Record.IsBuiltIn ? PromptsText.LabelBuiltIn : PromptsText.LabelUser;

        if (Record.IsOverridden)
        {
            yield return PromptsText.LabelOverridden;
        }

        yield return _scopeLabel ?? PromptScopeText.Describe(Record.Scope);
    }
}

public sealed record PromptScopeChoice(string Key, string Title);

public sealed class PromptsSession
{
    private readonly PromptLibrary _library;

    private readonly PromptsOptionsStore _options;

    private readonly IPromptDomainCatalog _domains;

    private bool _loaded;

    private (DateTime Options, DateTime Records) _stamp;

    public PromptsSession(PromptLibrary library, PromptsOptionsStore options, IPromptDomainCatalog domains)
    {
        _library = library;
        _options = options;
        _domains = domains;

        Scopes = [.. domains.Domains.Select(domain => new PromptScopeChoice(domain.Key, domain.Name))];
    }

    private string Describe(string scope)
    {
        foreach (PromptDomainInfo domain in _domains.Domains)
        {
            if (string.Equals(domain.Key, scope, StringComparison.Ordinal))
            {
                return domain.Name;
            }
        }

        return scope;
    }

    public ObservableCollection<PromptItem> Items { get; } = [];

    public IReadOnlyList<PromptScopeChoice> Scopes { get; }

    public int Revision { get; private set; }

    public IEnumerable<PromptItem> BuiltIns => Items.Where(item => item.IsBuiltIn);

    public IEnumerable<PromptItem> Owned => Items.Where(item => !item.IsBuiltIn);

    public async Task LoadAsync()
    {
        (DateTime Options, DateTime Records) stamp = await Task.Run(Written);

        if (_loaded && stamp == _stamp)
        {
            return;
        }

        await ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        await Task.Run(_options.Forget);

        Items.Clear();

        foreach (PromptRecord record in await _library.ListAsync())
        {
            Items.Add(new PromptItem(record, Describe(record.Scope)));
        }

        _loaded = true;
        _stamp = await Task.Run(Written);

        Revision++;
    }

    public async Task<PromptRecord> CreateAsync(string title, string scope, string body)
    {
        PromptRecord record = await _library.CreateAsync(title, scope, body);

        await ReloadAsync();

        return record;
    }

    public async Task SaveAsync(PromptRecord record)
    {
        await _library.SaveAsync(record);

        await ReloadAsync();
    }

    public Task<bool> TryDeleteAsync(string key)
    {
        return _library.TryDeleteAsync(key);
    }

    public async Task SaveStatesAsync()
    {
        PromptsOptions options = new()
        {
            States =
            [
                .. Items.Select(item => new PromptState { Key = item.Key, IsEnabled = item.IsEnabled })
            ]
        };

        await _options.SaveAsync(options);

        _stamp = await Task.Run(Written);
    }

    public async Task ToggleAsync(PromptItem item)
    {
        if (item.IsEnabled)
        {
            foreach (PromptItem other in Items)
            {
                if (!ReferenceEquals(other, item)
                    && string.Equals(other.Record.Scope, item.Record.Scope, StringComparison.Ordinal))
                {
                    other.IsEnabled = false;
                }
            }
        }

        await SaveStatesAsync();
    }

    public async Task RestoreBuiltInAsync(string scope)
    {
        PromptItem? builtIn = Items.FirstOrDefault(item =>
            item.IsBuiltIn && string.Equals(item.Record.Scope, scope, StringComparison.Ordinal));

        if (builtIn is null)
        {
            return;
        }

        builtIn.IsEnabled = true;

        await ToggleAsync(builtIn);
    }

    private (DateTime Options, DateTime Records) Written()
    {
        return (
            File.Exists(_options.FilePath) ? File.GetLastWriteTimeUtc(_options.FilePath) : default,
            Directory.Exists(_library.RootPath) ? Directory.GetLastWriteTimeUtc(_library.RootPath) : default);
    }
}
