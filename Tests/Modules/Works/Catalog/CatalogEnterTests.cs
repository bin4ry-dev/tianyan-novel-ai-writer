using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class CatalogEnterTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReturningToTheCatalogStillInvalidatesThePreviouslyReadLedger()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        Assert.True(fixture.Planning.Ask(((WorkNode)viewModel.Roots[0]).Id, genreKey: "Dushi", totalChapters: 500).Confirmed);

        string workId = ((WorkNode)viewModel.Roots[0]).Id;

        await fixture.Structure.CreateAsync(workId, WorkDomains.VolumeKey, null, null, Token);

        fixture.Ledger.Trail(workId);

        await viewModel.LoadCommand.ExecuteAsync(null);

        fixture.Store.Reads.Clear();
        fixture.Ledger.Trail(workId);

        Assert.NotEmpty(fixture.Store.Reads);
    }

    [Fact]
    public async Task AWorkRenamedOutsideTheAppShowsTheNewNameWhenComingBack()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        Assert.True(fixture.Planning.Ask(((WorkNode)viewModel.Roots[0]).Id, genreKey: "Dushi", totalChapters: 500).Confirmed);

        string workId = ((WorkNode)viewModel.Roots[0]).Id;
        string path = fixture.Layout.WorkFile(workId);
        JsonNode record = JsonNode.Parse(System.IO.File.ReadAllText(path))!;

        record["Title"] = "在外面改过的名字";

        System.IO.File.WriteAllText(path, record.ToJsonString());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal("在外面改过的名字", ((WorkNode)viewModel.Roots[0]).Title);
    }

    [Fact]
    public async Task AVolumeAddedWhileThePageWasAwayIsThereWhenComingBack()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        Assert.True(fixture.Planning.Ask(((WorkNode)viewModel.Roots[0]).Id, genreKey: "Dushi", totalChapters: 500).Confirmed);

        WorkNode work = (WorkNode)viewModel.Roots[0];

        work.IsExpanded = true;

        await viewModel.ActivateCommand.ExecuteAsync(null);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkNode shown = (WorkNode)viewModel.Roots[0];

        Assert.True(shown.IsExpanded);
        Assert.Contains(shown.Children.OfType<WorkEntryNode>(), node => node.Id == volume.Id);
    }

    [Fact]
    public async Task ABackupOnlyChangeIsVisibleWhenTheCatalogIsEnteredAgain()
    {
        using WorksFixture fixture = new();
        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        Assert.True(fixture.Planning.Ask(((WorkNode)viewModel.Roots[0]).Id, genreKey: "Dushi", totalChapters: 500).Confirmed);

        string workId = ((WorkNode)viewModel.Roots[0]).Id;
        string path = fixture.Layout.WorkFile(workId);
        string content = System.IO.File.ReadAllText(path);

        System.IO.File.WriteAllText(path + ".bak", content);
        System.IO.File.WriteAllText(path, "损坏的主文件");

        await viewModel.LoadCommand.ExecuteAsync(null);

        JsonNode backup = JsonNode.Parse(content)!;
        backup["Title"] = "备份里的新标题";
        System.IO.File.WriteAllText(path + ".bak", backup.ToJsonString());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal("备份里的新标题", ((WorkNode)viewModel.Roots[0]).Title);
    }

    [Fact]
    public async Task AReplacementWithTheSameLengthAndTimestampIsVisibleWhenComingBack()
    {
        using WorksFixture fixture = new();
        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        Assert.True(fixture.Planning.Ask(((WorkNode)viewModel.Roots[0]).Id, genreKey: "Dushi", totalChapters: 500).Confirmed);

        string workId = ((WorkNode)viewModel.Roots[0]).Id;
        string path = fixture.Layout.WorkFile(workId);
        string title = ((WorkNode)viewModel.Roots[0]).Title;
        System.DateTime written = System.IO.File.GetLastWriteTimeUtc(path);
        byte[] content = System.IO.File.ReadAllBytes(path);
        string changed = System.Text.Encoding.UTF8.GetString(content).Replace(title, title.Replace('1', '9'));

        System.IO.File.WriteAllText(path, changed, new System.Text.UTF8Encoding(false));
        System.IO.File.SetLastWriteTimeUtc(path, written);

        Assert.Equal(content.Length, new System.IO.FileInfo(path).Length);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(title.Replace('1', '9'), ((WorkNode)viewModel.Roots[0]).Title);
    }

    [Fact]
    public async Task TheFirstTimeThePageOpensEverythingIsReadFresh()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        Assert.True(fixture.Planning.Ask(((WorkNode)viewModel.Roots[0]).Id, genreKey: "Dushi", totalChapters: 500).Confirmed);

        Assert.Single(viewModel.Roots);
        Assert.False(viewModel.IsEmpty);
    }
}
