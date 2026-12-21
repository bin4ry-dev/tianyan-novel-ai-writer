using System.IO;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WorkApprovalRecord))]
internal sealed partial class WorkApprovalJson : JsonSerializerContext
{
}

public sealed class WorkApprovalRecord
{
    public bool Permanent { get; set; }
}

public sealed class WorkApprovalStore : IAgentApprovalStore
{
    public const string FileName = "工具授权.json";

    private static readonly JsonTypeInfo<WorkApprovalRecord> TypeInfo =
        JsonTypeInfoFactory.Readable<WorkApprovalRecord>(WorkApprovalJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private readonly Lock _gate = new();

    private volatile bool _permanent;

    public WorkApprovalStore(IStoragePathHelper paths, IJsonStore store)
    {
        _paths = paths;
        _store = store;
        _permanent = store.Read(FilePath, TypeInfo)?.Permanent ?? false;
    }

    public string DirectoryPath =>
        _paths.GetFeaturePath(StorageLayer.Modules, WorkLayout.FeaturePath, StorageZone.Settings);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public bool Permanent => _permanent;

    public void Remember()
    {
        lock (_gate)
        {
            if (_permanent)
            {
                return;
            }

            _permanent = true;
            _store.Write(FilePath, new WorkApprovalRecord { Permanent = true }, TypeInfo);
        }
    }

    public void Forget()
    {
        lock (_gate)
        {
            _store.Delete(FilePath);
            _permanent = false;
        }
    }
}
