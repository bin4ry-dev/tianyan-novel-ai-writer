using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Assistant.Skills;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(SkillsOptions))]
internal sealed partial class SkillsOptionsJson : JsonSerializerContext
{
}

public sealed record SkillState
{
    public string Key { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;
}

public sealed record SkillsOptions
{
    public List<SkillState> States { get; set; } = [];

    public SkillsOptions Normalized()
    {
        List<SkillState> states = [];

        foreach (SkillState state in States)
        {
            string key = state.Key.Trim();

            if (key.Length == 0 || states.Any(row => row.Key == key))
            {
                continue;
            }

            states.Add(new SkillState { Key = key, IsEnabled = state.IsEnabled });
        }

        return new SkillsOptions { States = states };
    }

    public bool IsEnabled(string key)
    {
        SkillState? state = States.FirstOrDefault(row => row.Key == key);

        return state is null || state.IsEnabled;
    }
}

public sealed class SkillsOptionsStore
{
    public const string FeaturePath = @"Assistant\Skills";

    public const string FileName = "技能.json";

    private static readonly JsonTypeInfo<SkillsOptions> TypeInfo =
        JsonTypeInfoFactory.Readable<SkillsOptions>(SkillsOptionsJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private SkillsOptions _current;

    public SkillsOptionsStore(IStoragePathHelper paths, IJsonStore store)
    {
        _paths = paths;
        _store = store;
        _current = (store.Read(FilePath, TypeInfo) ?? new SkillsOptions()).Normalized();
    }

    public string DirectoryPath => _paths.GetFeaturePath(StorageLayer.Modules, FeaturePath, StorageZone.Settings);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public SkillsOptions Current => _current;

    public async Task SaveAsync(SkillsOptions options)
    {
        SkillsOptions normalized = options.Normalized();

        await Task.Run(() => _store.Write(FilePath, normalized, TypeInfo));

        _current = normalized;
    }

    public async Task ResetAsync()
    {
        await SaveAsync(new SkillsOptions());
    }

    public void Forget()
    {
        _current = (_store.Read(FilePath, TypeInfo) ?? new SkillsOptions()).Normalized();
    }
}
