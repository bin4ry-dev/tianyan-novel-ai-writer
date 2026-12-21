using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class CatalogExportTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void ANameLosesTheCharactersAFileSystemRefusesAndNeverComesOutEmpty()
    {
        Assert.Equal("第1章 楔子", WorkExports.Clean("第1章 楔子", "Chapter-0001"));
        Assert.Equal("剑光 山门", WorkExports.Clean("剑光/山门", "Chapter-0001"));
        Assert.Equal("Chapter-0001", WorkExports.Clean("   ", "Chapter-0001"));
        Assert.Equal("Chapter-0001", WorkExports.Clean("...", "Chapter-0001"));
        Assert.Equal(WorkExports.NameCeiling, WorkExports.Clean(new string('字', 200), "x").Length);
    }

    [Fact]
    public async Task TheExportCarriesTheProseAndTheDesignButNeverTheConversations()
    {
        using WorksFixture fixture = new();

        (string workId, string chapterId, string placeId) = await SeedAsync(fixture);

        await fixture.Sessions.CreateAsync(workId, "甲", string.Empty, string.Empty, Token);

        WorkExport done = Assert.IsType<WorkExport>(await fixture.Exports.RunAsync(workId, "我的作品-1", Token));

        Assert.Equal(1, done.Chapters);
        Assert.Equal(1, done.Entries);
        Assert.True(Directory.Exists(done.Directory));

        string[] files = [.. Directory.GetFiles(done.Directory, "*.txt", SearchOption.AllDirectories)];

        Assert.Equal(2, files.Length);
        Assert.Contains(files, path => Path.GetFileName(path) == "第一章.txt");
        Assert.Contains(files, path => Path.GetFileName(path) == "青石巷.txt");
        Assert.DoesNotContain(files, path => path.Contains(WorkLayout.ConversationFolderName, StringComparison.Ordinal));

        string prose = await File.ReadAllTextAsync(
            files.Single(path => Path.GetFileName(path) == "第一章.txt"),
            Token);

        Assert.Equal("剑光过后，山门只剩雪。", prose);

        string design = await File.ReadAllTextAsync(
            files.Single(path => Path.GetFileName(path) == "青石巷.txt"),
            Token);

        Assert.Contains("青石巷", design, StringComparison.Ordinal);
        Assert.Contains("雨后的巷子", design, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChaptersWithoutProseAndEntriesWithoutFieldsStayOutOfTheExport()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, null, Token);
        await fixture.Structure.CreateAsync(work.Id, WorkDomains.PlaceKey, null, null, Token);

        WorkExport done = Assert.IsType<WorkExport>(await fixture.Exports.RunAsync(work.Id, work.Title, Token));

        Assert.Equal(0, done.Chapters);
        Assert.Equal(0, done.Entries);
        Assert.Empty(Directory.GetFiles(done.Directory, "*.txt", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ExportingFromTheMenuSaysWhatItWroteAndOpensTheFolder()
    {
        using WorksFixture fixture = new();

        (string workId, _, _) = await SeedAsync(fixture);

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.False(viewModel.ExportCommand.CanExecute(null));

        viewModel.SelectedNode = viewModel.Roots.OfType<WorkNode>().Single(node => node.Id == workId);

        Assert.True(viewModel.ExportCommand.CanExecute(null));

        await viewModel.ExportCommand.ExecuteAsync(null);

        Assert.Equal(WorksText.StatusExported(1, 1), viewModel.Status);
        Assert.Single(fixture.Shell.Opened);
    }

    private static async Task<(string WorkId, string ChapterId, string PlaceId)> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        await fixture.Structure.RenameAsync(work.Id, WorkDomains.ChapterKey, chapter.Id, "第一章", Token);
        await fixture.Manuscript.TryWriteAsync(work.Id, chapter.Id, "剑光过后，山门只剩雪。", Token);

        WorkIndexEntry place = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.PlaceKey,
            null,
            null,
            Token))!;

        await fixture.Structure.RenameAsync(work.Id, WorkDomains.PlaceKey, place.Id, "青石巷", Token);

        System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement> fields =
            new(StringComparer.Ordinal)
            {
                ["Description"] = WorkPlaceholders.Word("雨后的巷子")
            };

        await fixture.Entries.WriteAsync(work.Id, WorkDomains.PlaceKey, place.Id, fields, null, null, Token);

        return (work.Id, chapter.Id, place.Id);
    }

    [Fact]
    public async Task TheExportCarriesTheLedgerBesideTheProseAndTheDesign()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkEntityRow prop = fixture.Entities.Append(
            work.Id,
            WorkLedger.PropKind,
            "玄铁剑",
            "Chapter-0001",
            WorkEntityOrigin.Declared);

        WorkLedgerEntry entry = new() { Chapter = "Chapter-0001" };

        entry.Fields["Prop"] = WorkPlaceholders.Word(prop.Id);
        entry.Fields["Status"] = WorkPlaceholders.Word("在鞘中");

        fixture.Ledger.Commit(
            work.Id,
            volume.Id,
            new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<WorkLedgerEntry>>(
                StringComparer.Ordinal)
            {
                [WorkLedger.PropsKey] = [entry]
            });

        WorkExport exported = (await fixture.Exports.RunAsync(work.Id, work.Title, Token))!;

        string ledger = System.IO.Path.Combine(exported.Directory, WorksText.ExportLedger);

        Assert.True(System.IO.Directory.Exists(ledger), ledger);

        string body = System.IO.File.ReadAllText(System.Linq.Enumerable.Single(
            System.IO.Directory.GetFiles(ledger, "*.txt", System.IO.SearchOption.AllDirectories)));

        Assert.Contains("玄铁剑", body, StringComparison.Ordinal);
        Assert.Contains("在鞘中", body, StringComparison.Ordinal);
        Assert.Contains("Chapter-0001", body, StringComparison.Ordinal);
    }
}
