using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Works.Packaging;

public class PackagingPageTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public Task EveryRowKeepsTheSharedEdgesInsideItsCard()
    {
        return UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);

            fixture.Scope.Activate(work.Id, work.Title);

            await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token);

            PackagingViewModel viewModel = new(
                fixture.Scope,
                fixture.Packager,
                fixture.Packages,
                fixture.Storage,
                fixture.Confirm);

            await PageSpacing.CheckAsync(new PackagingPage(viewModel), viewModel.LoadCommand);
        });
    }
}
