using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Modules.Assistant.Models;

internal sealed class ModelsAssignments
{
    private readonly ModelsOptionsStore _store;

    private readonly SemaphoreSlim _saveGate;

    private readonly Func<Task> _settled;

    public ModelsAssignments(ModelsOptionsStore store, SemaphoreSlim saveGate, Func<Task> settled)
    {
        _store = store;
        _saveGate = saveGate;
        _settled = settled;
    }

    public ObservableCollection<AssignmentItem> Items { get; } = [];

    public async Task<bool> SaveAsync(AssignmentItem assignment)
    {
        await _saveGate.WaitAsync();

        try
        {
            ModelAssignment desired = assignment.Apply();
            ModelsOptions current = _store.Current;
            ModelAssignment? stored = current.Assignments
                .FirstOrDefault(item => item.Purpose == assignment.Purpose);

            if (ModelsPromotion.Same(stored, desired))
            {
                assignment.Restore(stored ?? new ModelAssignment { Purpose = assignment.Purpose });

                return false;
            }

            List<ModelAssignment> assignments = [];
            bool replaced = false;

            foreach (ModelAssignment item in current.Assignments)
            {
                if (item.Purpose == assignment.Purpose)
                {
                    assignments.Add(desired);
                    replaced = true;
                }
                else
                {
                    assignments.Add(item);
                }
            }

            if (!replaced)
            {
                assignments.Add(desired);
            }

            await _store.SaveAsync(new ModelsOptions
            {
                Providers = [.. current.Providers],
                Models = [.. current.Models],
                Assignments = assignments
            });

            await _settled();

            return true;
        }
        catch
        {
            ModelsOptions current = _store.Current;
            ModelAssignment? stored = current.Assignments
                .FirstOrDefault(item => item.Purpose == assignment.Purpose);

            assignment.Restore(stored ?? new ModelAssignment { Purpose = assignment.Purpose });

            throw;
        }
        finally
        {
            _saveGate.Release();
        }
    }

    public void Refresh(IReadOnlyList<ProviderItem> providers)
    {
        Dictionary<ModelKind, List<ModelChoice>> buckets = Buckets(providers);

        if (Aligned(buckets))
        {
            foreach (AssignmentItem item in Items)
            {
                item.Restore(Stored(item.Purpose));
            }

            return;
        }

        Items.Clear();

        foreach (ModelPurpose purpose in ModelPurposes.All)
        {
            Items.Add(new AssignmentItem(purpose, buckets[ModelPurposes.KindOf(purpose)], Stored(purpose)));
        }
    }

    private Dictionary<ModelKind, List<ModelChoice>> Buckets(IReadOnlyList<ProviderItem> providers)
    {
        Dictionary<ModelKind, List<ModelChoice>> buckets = [];

        foreach (ModelKind kind in ModelKinds.All)
        {
            buckets[kind] = [ModelChoice.Unset];
        }

        buckets[ModelKind.Embedding].Add(ModelChoice.BuiltinEmbedding);

        Dictionary<string, string> owners = new(StringComparer.Ordinal);
        HashSet<string> enabledProviders = new(StringComparer.Ordinal);

        foreach (ProviderItem item in providers)
        {
            owners.TryAdd(item.Key, item.Title);

            if (item.IsEnabled)
            {
                enabledProviders.Add(item.Key);
            }
        }

        foreach (ModelRow row in _store.Current.Models)
        {
            if (!row.IsEnabled
                || row.IsRetired
                || !enabledProviders.Contains(row.ProviderKey))
            {
                continue;
            }

            ModelChoice choice = new(row.ProviderKey, row.Id, ModelsPromotion.Owner(owners, row.ProviderKey) + " · " + row.Id);
            buckets[Enum.IsDefined(row.Kind) ? row.Kind : ModelKind.Chat].Add(choice);
        }

        return buckets;
    }

    private bool Aligned(Dictionary<ModelKind, List<ModelChoice>> buckets)
    {
        if (Items.Count != ModelPurposes.All.Count)
        {
            return false;
        }

        foreach (AssignmentItem item in Items)
        {
            if (!item.Choices.SequenceEqual(buckets[ModelPurposes.KindOf(item.Purpose)]))
            {
                return false;
            }
        }

        return true;
    }

    private ModelAssignment Stored(ModelPurpose purpose)
    {
        return _store.Current.Assignments.FirstOrDefault(row => row.Purpose == purpose)
            ?? new ModelAssignment { Purpose = purpose };
    }
}
