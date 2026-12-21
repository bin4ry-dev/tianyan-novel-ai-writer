using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;
using TY.Modules.Assistant.Models;
using TY.Modules.Assistant.Prompts;

namespace TY.Modules.Assistant.Skills;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(SkillDocument))]
internal sealed partial class SkillDocumentJson : JsonSerializerContext
{
}

public sealed record SkillDocument
{
    public string Key { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string PromptScope { get; set; } = string.Empty;

    public ModelPurpose Purpose { get; set; }

    public SkillOrchestration Orchestration { get; set; }

    public SkillOutput Output { get; set; }

    public string Domain { get; set; } = string.Empty;

    public List<string> Children { get; set; } = [];

    public bool IsOverride { get; set; }

    public string UpdatedAt { get; set; } = string.Empty;
}

public sealed class SkillLibrary
{
    public const string FeaturePath = @"Assistant\Skills";

    public const string FolderName = "技能";

    public const string UserPrefix = "User";

    private static readonly JsonTypeInfo<SkillDocument> TypeInfo =
        JsonTypeInfoFactory.Readable<SkillDocument>(SkillDocumentJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private readonly SkillBuiltIns _builtIns;

    private readonly SkillsOptionsStore _options;

    private readonly TimeProvider _clock;

    private readonly ILogger<SkillLibrary> _logger;

    public SkillLibrary(
        IStoragePathHelper paths,
        IJsonStore store,
        SkillBuiltIns builtIns,
        SkillsOptionsStore options,
        TimeProvider clock,
        ILogger<SkillLibrary> logger)
    {
        _paths = paths;
        _store = store;
        _builtIns = builtIns;
        _options = options;
        _clock = clock;
        _logger = logger;
    }

    public string RootPath => Path.Combine(
        _paths.GetFeaturePath(StorageLayer.Modules, FeaturePath, StorageZone.Data),
        FolderName);

    public async Task<IReadOnlyList<SkillPack>> ListAsync()
    {
        return await Task.Run(Merge);
    }

    public bool HasPacks()
    {
        string root = RootPath;

        return _builtIns.Packs.Count > 0
            || (Directory.Exists(root) && Directory.EnumerateFiles(root, "*.json").Any());
    }

    public IReadOnlyList<SkillPack> List()
    {
        return Merge();
    }

    public string? Fingerprint(PromptLibrary prompts, PromptsOptionsStore promptOptions, CancellationToken token)
    {
        try
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(Encoding.UTF8.GetBytes(CultureInfo.CurrentUICulture.Name));

            foreach (string path in Files(prompts, promptOptions))
            {
                token.ThrowIfCancellationRequested();
                hash.AppendData(Encoding.UTF8.GetBytes(path));
                hash.AppendData([0]);

                if (File.Exists(path))
                {
                    using FileStream stream = File.OpenRead(path);
                    hash.AppendData(SHA256.HashData(stream));
                }
            }

            return Convert.ToHexString(hash.GetHashAndReset());
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "技能数据指纹不可读取，本次不复用缓存");

            return null;
        }
    }

    private IEnumerable<string> Files(PromptLibrary prompts, PromptsOptionsStore promptOptions)
    {
        foreach (string path in new[] { _options.FilePath, promptOptions.FilePath })
        {
            yield return path;
            yield return path + JsonStore.BackupSuffix;
        }

        foreach (string folder in new[] { RootPath, prompts.RootPath })
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            foreach (string path in Directory.EnumerateFiles(folder, "*.json"))
            {
                yield return path;
                yield return path + JsonStore.BackupSuffix;
            }
        }
    }

    private IReadOnlyList<SkillPack> Merge()
    {
        IReadOnlyList<SkillDocument> documents = ReadAll();

        Dictionary<string, SkillDocument> overrides = new(StringComparer.Ordinal);

        foreach (SkillDocument document in documents)
        {
            if (document.IsOverride)
            {
                overrides.TryAdd(document.Key, document);
            }
        }

        List<SkillPack> packs = [];

        foreach (SkillPack builtIn in _builtIns.Packs)
        {
            overrides.TryGetValue(builtIn.Key, out SkillDocument? overriding);

            packs.Add(overriding is null
                ? builtIn with { IsEnabled = _options.Current.IsEnabled(builtIn.Key) }
                : builtIn with
                {
                    Title = overriding.Title.Length > 0 ? overriding.Title : builtIn.Title,
                    PromptScope = overriding.PromptScope.Length > 0 ? overriding.PromptScope : builtIn.PromptScope,
                    Purpose = overriding.Purpose,
                    Orchestration = overriding.Orchestration,
                    Output = overriding.Output,
                    Domain = overriding.Domain,
                    Children = overriding.Children.Count > 0 ? overriding.Children : builtIn.Children,
                    IsOverridden = true,
                    IsEnabled = _options.Current.IsEnabled(builtIn.Key)
                });
        }

        int order = 10_000;

        foreach (SkillDocument document in documents)
        {
            if (document.IsOverride)
            {
                continue;
            }

            packs.Add(new SkillPack
            {
                Key = document.Key,
                Title = document.Title,
                PromptScope = document.PromptScope,
                Purpose = document.Purpose,
                Orchestration = document.Orchestration,
                Output = document.Output,
                Domain = document.Domain,
                Children = document.Children,
                IsBuiltIn = false,
                IsEnabled = true,
                Order = order
            });

            order += 100;
        }

        return [.. packs.OrderBy(pack => pack.Order)];
    }

    public async Task SaveAsync(SkillPack pack)
    {
        SkillDocument document = new()
        {
            Key = pack.Key,
            Title = pack.Title.Trim(),
            PromptScope = pack.PromptScope,
            Purpose = pack.Purpose,
            Orchestration = pack.Orchestration,
            Output = pack.Output,
            Domain = pack.Domain,
            Children = [.. pack.Children],
            IsOverride = pack.IsBuiltIn,
            UpdatedAt = _clock.GetLocalNow().ToString("yyyy-MM-dd HH:mm")
        };

        await Task.Run(() => _store.Write(FilePath(document.Key), document, TypeInfo));
    }

    public async Task<SkillPack> CreateAsync(
        string title,
        string scope = PromptScopes.Generate,
        ModelPurpose purpose = ModelPurpose.Chat,
        SkillOrchestration orchestration = SkillOrchestration.Single,
        SkillOutput output = SkillOutput.Text,
        IReadOnlyList<string>? children = null)
    {
        IReadOnlyList<SkillDocument> documents = await Task.Run(ReadAll);

        int next = 1;

        while (documents.Any(document => document.Key == Key(next)))
        {
            next++;
        }

        SkillPack pack = new()
        {
            Key = Key(next),
            Title = title.Trim(),
            PromptScope = PromptScopes.IsSelectable(scope) ? scope : PromptScopes.Generate,
            Purpose = purpose,
            Orchestration = orchestration,
            Output = output,
            Children = children ?? [],
            IsBuiltIn = false
        };

        await SaveAsync(pack);

        return pack;
    }

    public async Task<bool> TryDeleteAsync(string key)
    {
        string path = FilePath(key);

        try
        {
            await Task.Run(() =>
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                string backup = path + JsonStore.BackupSuffix;

                if (File.Exists(backup))
                {
                    File.Delete(backup);
                }
            });

            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "删除技能包失败：{Key}", key);

            return false;
        }
    }

    private string FilePath(string key)
    {
        return Path.Combine(RootPath, key + ".json");
    }

    private static string Key(int index)
    {
        return UserPrefix + "-" + index.ToString("D4");
    }

    private IReadOnlyList<SkillDocument> ReadAll()
    {
        string root = RootPath;

        Directory.CreateDirectory(root);

        List<SkillDocument> documents = [];

        foreach (string path in Directory.GetFiles(root, "*.json"))
        {
            SkillDocument? document = _store.Read(path, TypeInfo);

            if (document is null || document.Key.Trim().Length == 0)
            {
                _logger.LogWarning("技能包文件读不出内容，已跳过：{Path}", path);

                continue;
            }

            documents.Add(document);
        }

        return documents;
    }
}
