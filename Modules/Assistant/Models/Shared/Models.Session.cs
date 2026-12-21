using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using TY.Framework.Common.Helpers.Secrets;

namespace TY.Modules.Assistant.Models;

public sealed partial class ModelsSession : ObservableObject
{
    private readonly ModelsOptionsStore _store;

    private readonly ModelCatalog _catalog;

    private readonly ModelResolver _resolver;

    private readonly ModelDiscovery _discovery;

    private readonly ModelProbe _probe;

    private readonly ISecretProtector _protector;

    private readonly List<ModelItem> _rows = [];

    private readonly Dictionary<(string Owner, string Id), ModelItem> _edited = [];

    private readonly SemaphoreSlim _saveGate = new(1, 1);

    private readonly ModelsAssignments _assignments;

    private readonly SynchronizationContext? _context;

    private bool _loaded;

    private DateTime _stamp;

    public ModelsSession(
        ModelsOptionsStore store,
        ModelCatalog catalog,
        ModelResolver resolver,
        ModelDiscovery discovery,
        ModelProbe probe,
        ISecretProtector protector)
    {
        _store = store;
        _catalog = catalog;
        _resolver = resolver;
        _discovery = discovery;
        _probe = probe;
        _protector = protector;
        _context = SynchronizationContext.Current;
        _assignments = new ModelsAssignments(store, _saveGate, Settled);

        store.Changed += OnStoreChanged;
    }

    public ModelResolver Resolver => _resolver;

    public ObservableCollection<ProviderItem> Providers { get; } = [];

    public ObservableCollection<ProviderItem> Officials { get; } = [];

    public ObservableCollection<ProviderItem> Customs { get; } = [];

    public ObservableCollection<ProviderItem> Configured { get; } = [];

    public ObservableCollection<AssignmentItem> Assignments => _assignments.Items;

    public IReadOnlyList<ModelItem> Rows => _rows;

    public int Revision { get; private set; }

    public string EndpointsHint => Configured.Count == 0 ? ModelsText.EndpointsNone : string.Empty;

    [ObservableProperty]
    private ProviderItem? _currentEndpoint;

    [ObservableProperty]
    private string _catalogSummary = string.Empty;

    public async Task LoadAsync()
    {
        DateTime stamp = await Task.Run(Written);

        if (_loaded && stamp == _stamp)
        {
            return;
        }

        await Task.Run(_store.Forget);

        _loaded = true;
        _stamp = stamp;

        ModelArtifact artifact = await Task.Run(() => _catalog.Artifact);

        CatalogSummary = artifact.Facts.Count == 0
            ? ModelsText.StatusArtifactMissing
            : ModelsText.SummaryArtifact(artifact.Generated, artifact.Facts.Count);

        Compose();
    }

    public ProviderItem Draft(EndpointKind kind)
    {
        return new ProviderItem(new ProviderRow { Kind = kind, IsEnabled = true }, null);
    }

    public async Task<ProviderItem> CommitAsync(ProviderItem draft, string password)
    {
        ProviderItem? existing = Customs.FirstOrDefault(item =>
            item.Kind == draft.Kind
            && string.Equals(item.Name.Trim(), draft.Name.Trim(), StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.Name = draft.Name;
            existing.Protocol = draft.Protocol;
            existing.BaseUrl = draft.BaseUrl;
            existing.IsEnabled = true;

            await SaveAsync(existing, password);

            return existing;
        }

        ProviderItem added = new(
            new ProviderRow
            {
                Key = ModelProviders.NextCustomKey(Providers.Select(item => item.Key)),
                Kind = draft.Kind,
                Name = draft.Name,
                ProtocolKey = draft.Protocol.Key,
                BaseUrl = draft.BaseUrl,
                IsEnabled = true
            },
            null);

        Providers.Add(added);
        Customs.Add(added);

        await SaveAsync(added, password);

        return added;
    }

    public async Task RemoveEndpointAsync(ProviderItem endpoint)
    {
        await _saveGate.WaitAsync();

        try
        {
            ModelsOptions next = Collect(null, string.Empty);

            next.Providers.RemoveAll(row => row.Key == endpoint.Key);
            next.Models.RemoveAll(row => row.ProviderKey == endpoint.Key);

            await Persist(next);

            _loaded = false;

            await LoadAsync();
        }
        finally
        {
            _saveGate.Release();
        }
    }

    public async Task<int> RemoveEveryAsync()
    {
        await _saveGate.WaitAsync();

        try
        {
            int removed = _store.Current.Providers.Count;

            if (removed == 0)
            {
                return 0;
            }

            await Persist(new ModelsOptions());

            _loaded = false;

            await LoadAsync();

            return removed;
        }
        finally
        {
            _saveGate.Release();
        }
    }

    public async Task SaveAsync(ProviderItem? owner = null, string password = "")
    {
        await _saveGate.WaitAsync();

        try
        {
            await Persist(Collect(owner, password));
        }
        finally
        {
            _saveGate.Release();
        }
    }

    public async Task<bool> SaveModelStateAsync(ModelItem model)
    {
        await _saveGate.WaitAsync();

        try
        {
            ModelsOptions current = _store.Current;
            List<ModelRow> models = [];
            bool changed = false;
            ModelRow? enabled = null;

            foreach (ModelRow row in current.Models)
            {
                if (row.ProviderKey == model.Row.ProviderKey && row.Id == model.Row.Id)
                {
                    ModelRow next = row with { IsEnabled = model.IsEnabled };
                    changed = row.IsEnabled != model.IsEnabled;

                    if (model.IsEnabled)
                    {
                        enabled = next;
                    }
                    else
                    {
                        models.Add(next);
                    }
                }
                else
                {
                    models.Add(row);
                }
            }

            if (enabled is not null)
            {
                models.Add(enabled);
            }

            if (!changed)
            {
                model.Revert();

                return false;
            }

            ModelsOptions nextOptions = new()
            {
                Providers = [.. current.Providers],
                Models = models,
                Assignments = [.. current.Assignments]
            };

            await _store.SaveAsync(nextOptions);

            model.RememberEnabled(model.IsEnabled);

            _stamp = await Task.Run(Written);
            Touch();

            RefreshAssignments();

            return true;
        }
        catch
        {
            model.Revert();

            throw;
        }
        finally
        {
            _saveGate.Release();
        }
    }

    public Task<bool> SaveAssignmentAsync(AssignmentItem assignment)
    {
        return _assignments.SaveAsync(assignment);
    }

    public async Task<bool> AddModelAsync(ProviderItem endpoint, string id)
    {
        string trimmed = id.Trim();

        if (trimmed.Length == 0)
        {
            return false;
        }

        ModelsOptions next = Collect(null, string.Empty);

        if (next.Models.Any(row => row.ProviderKey == endpoint.Key && row.Id == trimmed))
        {
            return false;
        }

        next.Models.Add(_resolver.Describe(new ModelRow
        {
            ProviderKey = endpoint.Key,
            Id = trimmed,
            Kind = ModelKinds.Guess(trimmed),
            IsEnabled = true,
            IsUserAdded = true
        }));

        ModelRow added = next.Models[^1];

        if (ModelsPromotion.ChatModel(next, added))
        {
            ModelsPromotion.Promote(next, added);
        }

        await Persist(next);

        Rebuild();

        return true;
    }

    public async Task<bool> RemoveModelAsync(ModelItem model)
    {
        ModelsOptions next = Collect(null, string.Empty);

        int removed = next.Models.RemoveAll(row =>
            row.ProviderKey == model.Row.ProviderKey && row.Id == model.Row.Id);

        if (removed == 0)
        {
            return false;
        }

        await Persist(next);

        Rebuild();

        return true;
    }

    public async Task<int> SetEnabledAsync(IEnumerable<ModelItem> models, bool enabled)
    {
        List<ModelItem> touched = [];

        foreach (ModelItem item in models)
        {
            if (item.IsEnabled == enabled)
            {
                continue;
            }

            item.IsEnabled = enabled;
            touched.Add(item);
        }

        if (touched.Count == 0)
        {
            return 0;
        }

        await _saveGate.WaitAsync();

        try
        {
            ModelsOptions next = Collect(null, string.Empty);

            if (enabled)
            {
                foreach (ModelItem item in touched)
                {
                    ModelsPromotion.MoveToEnd(next, item.Row.ProviderKey, item.Row.Id);
                }
            }

            await Persist(next);
        }
        catch
        {
            foreach (ModelItem item in touched)
            {
                item.Revert();
            }

            throw;
        }
        finally
        {
            _saveGate.Release();
        }

        foreach (ModelItem item in touched)
        {
            item.RememberEnabled(enabled);
        }

        Touch();

        return touched.Count;
    }

    public async Task<ModelFetchResult> FetchAsync(ProviderItem endpoint, CancellationToken token)
    {
        ModelFetchResult result = await _discovery.FetchAsync(endpoint.Key, token);

        if (result.Succeeded)
        {
            endpoint.FetchedAt = _store.Current.Providers
                .First(row => row.Key == endpoint.Key)
                .FetchedAt;
        }

        _stamp = await Task.Run(Written);

        Rebuild();

        CurrentEndpoint = Configured.FirstOrDefault(item => item.Key == endpoint.Key) ?? CurrentEndpoint;

        return result;
    }

    public Task<ProbeResult> ProbeAsync(ProviderItem endpoint, string password, CancellationToken token)
    {
        return _probe.ProbeAsync(endpoint.Target(Secret(endpoint, password)), token);
    }

    public Task<ProbeResult> ProbeChatAsync(
        ProviderItem endpoint,
        string modelId,
        string password,
        CancellationToken token)
    {
        return _probe.ProbeChatAsync(endpoint.Target(Secret(endpoint, password)), modelId, token);
    }

    public IEnumerable<ModelItem> RowsFor(ProviderItem? endpoint)
    {
        return endpoint is null
            ? []
            : _rows.Where(item => item.Row.ProviderKey == endpoint.Key);
    }

    public ProviderItem? EndpointOf(ModelItem model)
    {
        return Configured.FirstOrDefault(item => item.Key == model.Row.ProviderKey);
    }

    private string Secret(ProviderItem endpoint, string password)
    {
        if (password.Length > 0)
        {
            return password;
        }

        return _protector.TryUnprotect(endpoint.Cipher, out string stored) ? stored : string.Empty;
    }

    private ModelsOptions Collect(ProviderItem? owner, string password)
    {
        ModelsOptions current = _store.Current;

        Dictionary<string, ProviderRow> known = new(StringComparer.Ordinal);

        foreach (ProviderRow row in current.Providers)
        {
            known.TryAdd(row.Key, row);
        }

        List<ProviderRow> providers = [];

        foreach (ProviderItem item in Providers)
        {
            bool configured = known.TryGetValue(item.Key, out ProviderRow? found);
            ProviderRow stored = found ?? new ProviderRow { Key = item.Key };

            string cipher = stored.KeyCipher;

            if (ReferenceEquals(item, owner)
                && password.Length > 0
                && _protector.TryProtect(password, out string cipherText))
            {
                cipher = cipherText;
            }

            if (!configured
                && item.IsOfficial
                && !item.IsEnabled
                && cipher.Length == 0
                && item.BaseUrl.Length == 0)
            {
                continue;
            }

            item.Cipher = cipher;

            providers.Add(new ProviderRow
            {
                Key = item.Key,
                Kind = item.Kind,
                Name = item.Name,
                ProtocolKey = item.Protocol.Key,
                BaseUrl = item.BaseUrl,
                ChatPath = item.ChatPath,
                Headers = [.. item.ParsedHeaders],
                KeyCipher = cipher,
                IsEnabled = item.IsEnabled,
                ConcurrencyLimit = item.Concurrency.Value,
                FetchedAt = stored.FetchedAt,
                Tuning = item.Template
            });
        }

        List<ModelRow> models = [];

        foreach (ModelRow row in current.Models)
        {
            models.Add(_edited.TryGetValue((row.ProviderKey, row.Id), out ModelItem? item)
                ? item.Apply()
                : row);
        }

        return new ModelsOptions
        {
            Providers = providers,
            Models = models,
            Assignments = [.. Assignments.Select(item => item.Apply())]
        };
    }

    private async Task Persist(ModelsOptions options)
    {
        try
        {
            await _store.SaveAsync(options);
        }
        catch
        {
            _loaded = false;

            throw;
        }

        _stamp = await Task.Run(Written);

        Touch();

        RefreshConfigured();
        RefreshAssignments();
    }

    private void Compose()
    {
        string? viewed = CurrentEndpoint?.Key;

        Providers.Clear();
        Officials.Clear();
        Customs.Clear();

        foreach (ModelProvider preset in ModelProviders.All)
        {
            ProviderRow row = _store.Current.Providers.FirstOrDefault(candidate => candidate.Key == preset.Key)
                ?? new ProviderRow { Key = preset.Key, IsEnabled = false };

            ProviderItem item = new(row, preset);

            Providers.Add(item);
            Officials.Add(item);
        }

        foreach (ProviderRow row in _store.Current.Providers.Where(row => ModelProviders.Find(row.Key) is null))
        {
            ProviderItem item = new(row, null);

            Providers.Add(item);
            Customs.Add(item);
        }

        Rebuild();

        CurrentEndpoint = Configured.FirstOrDefault(item => item.Key == viewed)
            ?? Configured.FirstOrDefault();
    }

    private void Rebuild()
    {
        _rows.Clear();
        _edited.Clear();

        Dictionary<string, string> protocols = new(StringComparer.Ordinal);

        foreach (ProviderRow provider in _store.Current.Providers)
        {
            protocols.TryAdd(provider.Key, provider.ProtocolKey);
        }

        Dictionary<string, string> titles = new(StringComparer.Ordinal);

        foreach (ProviderItem provider in Providers)
        {
            titles.TryAdd(provider.Key, provider.Title);
        }

        foreach (ModelRow row in _store.Current.Models
            .OrderBy(row => row.Kind)
            .ThenBy(row => row.Id, StringComparer.OrdinalIgnoreCase))
        {
            protocols.TryGetValue(row.ProviderKey, out string? owner);

            string resolved = ModelProtocols.Resolve(owner ?? string.Empty, row.ProtocolKey, row.Id);

            ModelItem item = new(
                row,
                _resolver.Resolve(row),
                ModelProtocols.Find(resolved)?.Title ?? resolved,
                ModelsPromotion.Owner(titles, row.ProviderKey));

            _rows.Add(item);
            _edited[(row.ProviderKey, row.Id)] = item;
        }

        Touch();

        RefreshConfigured();
        RefreshAssignments();
    }

    private void Touch()
    {
        Revision++;
    }

    private void RefreshConfigured()
    {
        Configured.Clear();

        foreach (ProviderItem item in Providers)
        {
            if (_store.Current.Providers.Any(row => row.Key == item.Key))
            {
                Configured.Add(item);
            }
        }

        OnPropertyChanged(nameof(EndpointsHint));

        if (CurrentEndpoint is null || !Configured.Contains(CurrentEndpoint))
        {
            CurrentEndpoint = Configured.FirstOrDefault();
        }
    }

    private void RefreshAssignments()
    {
        _assignments.Refresh(Providers);
    }

    private void OnStoreChanged()
    {
        if (!_loaded)
        {
            return;
        }

        if (_context is null || SynchronizationContext.Current == _context)
        {
            RefreshAssignments();

            return;
        }

        _context.Post(_ => RefreshAssignments(), null);
    }

    private DateTime Written()
    {
        return File.Exists(_store.FilePath) ? File.GetLastWriteTimeUtc(_store.FilePath) : default;
    }

    private async Task Settled()
    {
        _stamp = await Task.Run(Written);

        Touch();
    }
}
