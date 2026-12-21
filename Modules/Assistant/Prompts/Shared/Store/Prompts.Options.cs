using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Assistant.Prompts;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(PromptsOptions))]
internal sealed partial class PromptsOptionsJson : JsonSerializerContext
{
}

public sealed record PromptState
{
    public string Key { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;

    public int Order { get; set; }
}

public sealed record PromptsOptions
{
    public List<PromptState> States { get; set; } = [];

    public PromptsOptions Normalized()
    {
        List<PromptState> states = [];

        foreach (PromptState state in States)
        {
            string key = state.Key.Trim();

            if (key.Length == 0 || states.Any(row => row.Key == key))
            {
                continue;
            }

            states.Add(new PromptState
            {
                Key = key,
                IsEnabled = state.IsEnabled,
                Order = state.Order < 0 ? 0 : state.Order
            });
        }

        return new PromptsOptions { States = states };
    }

    public bool IsEnabled(string key)
    {
        PromptState? state = States.FirstOrDefault(row => row.Key == key);

        return state is null || state.IsEnabled;
    }

    public bool Enabled(string key, bool fallback)
    {
        PromptState? state = States.FirstOrDefault(row => row.Key == key);

        return state?.IsEnabled ?? fallback;
    }
}

public sealed class PromptsOptionsStore
{
    public const string FeaturePath = @"Assistant\Prompts";

    public const string FileName = "提示词.json";

    private static readonly JsonTypeInfo<PromptsOptions> TypeInfo =
        JsonTypeInfoFactory.Readable<PromptsOptions>(PromptsOptionsJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private PromptsOptions _current;

    public PromptsOptionsStore(IStoragePathHelper paths, IJsonStore store)
    {
        _paths = paths;
        _store = store;
        _current = (store.Read(FilePath, TypeInfo) ?? new PromptsOptions()).Normalized();
    }

    public string DirectoryPath => _paths.GetFeaturePath(StorageLayer.Modules, FeaturePath, StorageZone.Settings);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public PromptsOptions Current => _current;

    public int Revision { get; private set; }

    public async Task SaveAsync(PromptsOptions options)
    {
        await Task.Run(() => Save(options));
    }

    public void Save(PromptsOptions options)
    {
        PromptsOptions normalized = options.Normalized();

        _store.Write(FilePath, normalized, TypeInfo);

        _current = normalized;

        Revision++;
    }

    public async Task ResetAsync()
    {
        await SaveAsync(new PromptsOptions());
    }

    public void Forget()
    {
        _current = (_store.Read(FilePath, TypeInfo) ?? new PromptsOptions()).Normalized();
    }
}
