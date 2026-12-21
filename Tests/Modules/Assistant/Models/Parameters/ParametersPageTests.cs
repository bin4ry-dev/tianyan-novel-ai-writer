using System.Threading.Tasks;
using System.Windows;
using global::TY.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ParametersPageTests
{
    [Fact]
    public void ThePageInflatesWithEveryResourceAndStaticTextResolved()
    {
        UIThread.Run(() =>
        {
            using ModelsFixture fixture = new();

            ParametersPage page = Page(fixture);

            page.Measure(new Size(900, 1600));
            page.Arrange(new Rect(0, 0, 900, 1600));
            page.UpdateLayout();

            Assert.NotNull(page.Content);
        });
    }

    [Fact]
    public async Task TheEndpointScopeShowsTheConnectionKnobsOfTheCurrentEndpoint()
    {
        await UIThread.RunAsync(async () =>
        {
            using ModelsFixture fixture = new();

            await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

            ParametersPage page = Page(fixture);
            ParametersViewModel viewModel = (ParametersViewModel)page.DataContext;

            await viewModel.LoadCommand.ExecuteAsync(null);

            page.Measure(new Size(900, 1600));
            page.Arrange(new Rect(0, 0, 900, 1600));
            page.UpdateLayout();

            ProviderItem endpoint = Assert.Single(viewModel.Session.Configured);

            endpoint.ChatPath = "/openai/chat";
            endpoint.HeaderText = "X-Gateway: alpha";

            await viewModel.SaveCommand.ExecuteAsync(null);

            ProviderRow row = Assert.Single(fixture.Options.Current.Providers);

            Assert.Equal("/openai/chat", row.ChatPath);
            Assert.Equal("X-Gateway", Assert.Single(row.Headers).Name);
        });
    }

    private static ParametersPage Page(ModelsFixture fixture)
    {
        return new ParametersPage(new ParametersViewModel(
            fixture.Session(),
            new RecordingLogger<ParametersViewModel>()));
    }
}
