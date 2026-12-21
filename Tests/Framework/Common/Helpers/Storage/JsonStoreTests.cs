using System;
using System.IO;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Storage;
using Xunit;

namespace TY.Tests.Framework.Common.Helpers.Storage;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(JsonStoreTests.窗口状态))]
internal sealed partial class JsonStoreTestsJson : JsonSerializerContext
{
}

public class JsonStoreTests : IDisposable
{
    private readonly string _directory;

    private readonly string _file;

    private readonly JsonStore _store = new();

    private static System.Text.Json.Serialization.Metadata.JsonTypeInfo<窗口状态> TypeInfo { get; } =
        JsonTypeInfoFactory.Readable<窗口状态>(JsonStoreTestsJson.Default);

    public JsonStoreTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _file = Path.Combine(_directory, "设置.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    [Fact]
    public void WriteThenReadRoundTrips()
    {
        _store.Write(_file, new 窗口状态(1400, 1000), TypeInfo);

        窗口状态? read = _store.Read(_file, TypeInfo);

        Assert.NotNull(read);
        Assert.Equal(1400, read!.宽);
        Assert.Equal(1000, read.高);
    }

    [Fact]
    public void WriteLeavesNoTempFile()
    {
        _store.Write(_file, new 窗口状态(1, 2), TypeInfo);

        Assert.False(File.Exists(_file + JsonStore.TempSuffix));
    }

    [Fact]
    public void SecondWriteKeepsPreviousVersionAsBackup()
    {
        _store.Write(_file, new 窗口状态(1, 1), TypeInfo);
        _store.Write(_file, new 窗口状态(2, 2), TypeInfo);

        窗口状态? backup = _store.Read(_file + JsonStore.BackupSuffix, TypeInfo);

        Assert.True(File.Exists(_file + JsonStore.BackupSuffix));
        Assert.Equal(1, backup!.宽);
    }

    [Fact]
    public void CorruptedTargetFallsBackToBackup()
    {
        _store.Write(_file, new 窗口状态(800, 600), TypeInfo);
        _store.Write(_file, new 窗口状态(1400, 1000), TypeInfo);

        File.WriteAllText(_file, "{ 这不是合法 JSON");

        窗口状态? read = _store.Read(_file, TypeInfo);

        Assert.NotNull(read);
        Assert.Equal(800, read!.宽);
    }

    [Fact]
    public void BothCorruptedReturnsNullSoCallerCanUseDefaults()
    {
        _store.Write(_file, new 窗口状态(800, 600), TypeInfo);
        _store.Write(_file, new 窗口状态(1400, 1000), TypeInfo);

        File.WriteAllText(_file, "坏了");
        File.WriteAllText(_file + JsonStore.BackupSuffix, "也坏了");

        Assert.Null(_store.Read(_file, TypeInfo));
    }

    [Fact]
    public void MissingFileReturnsNull()
    {
        Assert.Null(_store.Read(_file, TypeInfo));
    }

    [Fact]
    public void ChineseNamesAndValuesStayReadableInTheFile()
    {
        _store.Write(_file, new 窗口状态(1400, 1000), TypeInfo);

        string json = File.ReadAllText(_file);

        Assert.Contains("\"宽\"", json);
        Assert.Contains("\"高\"", json);
        Assert.DoesNotContain("\\u", json);
    }

    [Fact]
    public void ConcurrentWritesToTheSameFileAreSerialized()
    {
        const int writers = 12;

        Parallel.For(0, writers, index => _store.Write(_file, new 窗口状态(index + 1, index + 1), TypeInfo));

        窗口状态? read = _store.Read(_file, TypeInfo);

        Assert.NotNull(read);
        Assert.InRange(read!.宽, 1, writers);
        Assert.Equal(read.宽, read.高);
        Assert.False(File.Exists(_file + JsonStore.TempSuffix));
    }

    [Fact]
    public void DeleteTakesTheBackupAndTheTempFileWithTheTarget()
    {
        _store.Write(_file, new 窗口状态(800, 600), TypeInfo);
        _store.Write(_file, new 窗口状态(1400, 1000), TypeInfo);

        File.WriteAllText(_file + JsonStore.TempSuffix, "{}");

        Assert.True(File.Exists(_file + JsonStore.BackupSuffix));

        _store.Delete(_file);

        Assert.False(File.Exists(_file));
        Assert.False(File.Exists(_file + JsonStore.BackupSuffix));
        Assert.False(File.Exists(_file + JsonStore.TempSuffix));
        Assert.Null(_store.Read(_file, TypeInfo));
    }

    [Fact]
    public void DeletingWhatIsNotThereIsNotAFailure()
    {
        _store.Delete(_file);

        Assert.Null(_store.Read(_file, TypeInfo));
    }

    public sealed class 窗口状态
    {
        public 窗口状态()
        {
        }

        public 窗口状态(int 宽, int 高)
        {
            this.宽 = 宽;
            this.高 = 高;
        }

        public int 宽 { get; set; }

        public int 高 { get; set; }
    }
}
