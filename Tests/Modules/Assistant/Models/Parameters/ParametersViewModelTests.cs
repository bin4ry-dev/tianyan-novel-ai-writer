using System;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ParametersViewModelTests
{
    [Fact]
    public async Task TheEndpointTemplateReachesEveryModelThatWasNeverTunedOnItsOwn()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;
        options.Models.Add(new ModelRow { ProviderKey = "deepseek", Id = "deepseek-v4-flash" });
        options.Models[1].Tuning = new ModelTuning { Temperature = 1.5 };

        await fixture.Options.SaveAsync(options);

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedScope = viewModel.Scopes.Single(scope => scope.Value == TuningScope.Endpoint);
        viewModel.Tuning.Temperature = "0.3";
        viewModel.Tuning.TopP = "0.8";

        await viewModel.SaveCommand.ExecuteAsync(null);

        ModelTuning follower = fixture.Options.Current.EffectiveTuning("deepseek", "deepseek-v4-pro");
        ModelTuning tuned = fixture.Options.Current.EffectiveTuning("deepseek", "deepseek-v4-flash");

        Assert.Equal(0.3, follower.Temperature);
        Assert.Equal(0.8, follower.TopP);
        Assert.Equal(1.5, tuned.Temperature);
        Assert.Equal(0.8, tuned.TopP);
    }

    [Fact]
    public async Task ASavedTemplateSaysHowManyModelsFollowIt()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedScope = viewModel.Scopes.Single(scope => scope.Value == TuningScope.Endpoint);
        viewModel.Tuning.Temperature = "0.3";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.StatusTemplateSaved(1), viewModel.Status);
    }

    [Fact]
    public async Task AKnobThatIsNotANumberIsTreatedAsEmptyAndNamedOnScreen()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedScope = viewModel.Scopes.Single(scope => scope.Value == TuningScope.Endpoint);
        viewModel.Tuning.Temperature = "热一点";
        viewModel.Tuning.TopP = "0.8";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Contains(ModelsText.FieldTemperature, viewModel.Status, StringComparison.Ordinal);
        Assert.Null(fixture.Options.Current.Providers.Single().Template.Temperature);
        Assert.Equal(0.8, fixture.Options.Current.Providers.Single().Template.TopP);
    }

    [Fact]
    public async Task OnlyEnabledModelsShowUpForModelLevelTuning()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;
        options.Models.Add(new ModelRow { ProviderKey = "deepseek", Id = "deepseek-v4-flash" });

        await fixture.Options.SaveAsync(options);

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal("deepseek-v4-pro", Assert.Single(viewModel.EnabledModels).Id);

        viewModel.SelectedScope = viewModel.Scopes.Single(scope => scope.Value == TuningScope.Model);

        Assert.Equal("deepseek-v4-pro", viewModel.SelectedTunedModel?.Id);
        Assert.NotNull(viewModel.Limits);
    }

    [Fact]
    public async Task AnEndpointWithNothingEnabledSaysSoInsteadOfShowingAnEmptyPanel()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", string.Empty);

        ModelsOptions options = fixture.Options.Current;
        options.Models.Add(new ModelRow { ProviderKey = "deepseek", Id = "deepseek-v4-flash" });

        await fixture.Options.SaveAsync(options);

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedScope = viewModel.Scopes.Single(scope => scope.Value == TuningScope.Model);

        Assert.Empty(viewModel.EnabledModels);
        Assert.Null(viewModel.SelectedTunedModel);
        Assert.Null(viewModel.Limits);
        Assert.Equal(
            ModelsText.NoticeModelHeader(ModelsText.ModelsNoneEnabled),
            viewModel.ModelHeader);
        Assert.Equal(string.Empty, viewModel.NoticeEndpoint);
    }

    [Fact]
    public async Task ModelLevelTuningTouchesOnlyThatOneModel()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions seeded = fixture.Options.Current;
        seeded.Models.Add(new ModelRow { ProviderKey = "deepseek", Id = "deepseek-v4-flash", IsEnabled = true });

        await fixture.Options.SaveAsync(seeded);

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedScope = viewModel.Scopes.Single(scope => scope.Value == TuningScope.Model);
        viewModel.SelectedTunedModel = viewModel.EnabledModels.Single(item => item.Id == "deepseek-v4-flash");
        viewModel.Tuning.Temperature = "1.2";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(
            1.2,
            fixture.Options.Current.Models.Single(row => row.Id == "deepseek-v4-flash").Knobs.Temperature);
        Assert.Null(fixture.Options.Current.Models.Single(row => row.Id == "deepseek-v4-pro").Knobs.Temperature);
    }

    [Fact]
    public async Task EditingALimitMarksTheRowAndTheAutoButtonPutsItBack()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedScope = viewModel.Scopes.Single(scope => scope.Value == TuningScope.Model);

        Assert.True(viewModel.Limits?.IsAutomatic);

        viewModel.Limits!.Context = "4096";

        await viewModel.SaveCommand.ExecuteAsync(null);

        ModelRow edited = fixture.Options.Current.Models.Single();

        Assert.True(edited.IsUserEdited);
        Assert.Equal(4096, edited.Context);
        Assert.Equal(ModelSource.UserEdited, viewModel.EnabledModels[0].Profile.Source);

        viewModel.AutomaticCommand.Execute(null);

        await viewModel.SaveCommand.ExecuteAsync(null);

        ModelRow restored = fixture.Options.Current.Models.Single();

        Assert.False(restored.IsUserEdited);
        Assert.True(restored.Context > 4096);
    }

    [Fact]
    public async Task TurningStreamingOffIsTheOnlyEditAndItStillSurvivesTheSave()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedScope = viewModel.Scopes.Single(scope => scope.Value == TuningScope.Model);

        Assert.True(viewModel.Limits?.Streaming);

        viewModel.Limits!.Streaming = false;

        await viewModel.SaveCommand.ExecuteAsync(null);

        ModelRow saved = fixture.Options.Current.Models.Single();

        Assert.True(saved.IsUserEdited);
        Assert.False(saved.Streaming);
        Assert.False(viewModel.EnabledModels[0].Profile.Streaming);
    }

    [Fact]
    public async Task SavingALimitThatMatchesTheCatalogNeverMarksTheRow()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedScope = viewModel.Scopes.Single(scope => scope.Value == TuningScope.Model);

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.False(fixture.Options.Current.Models.Single().IsUserEdited);
    }

    [Fact]
    public async Task BothBranchesSeeTheSameCurrentEndpointBecauseTheySharesOneSession()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;
        options.Providers.Add(new ProviderRow { Key = "moonshot", IsEnabled = true });
        options.Models.Add(new ModelRow { ProviderKey = "moonshot", Id = "kimi-k2", IsEnabled = true });

        await fixture.Options.SaveAsync(options);

        ModelsSession session = fixture.Session();
        EndpointsViewModel endpoints = new(
            session,
            fixture.Input,
            fixture.Confirm,
            new RecordingLogger<EndpointsViewModel>());
        ParametersViewModel parameters = new(session, new RecordingLogger<ParametersViewModel>());

        await endpoints.LoadCommand.ExecuteAsync(null);
        await parameters.LoadCommand.ExecuteAsync(null);

        session.CurrentEndpoint = session.Configured.Single(item => item.Key == "moonshot");

        Assert.Equal("kimi-k2", Assert.Single(endpoints.Listing.Catalog.Page).Id);
        Assert.Equal("kimi-k2", Assert.Single(parameters.EnabledModels).Id);
    }

    [Fact]
    public async Task AMisreadKindCanBeCorrectedOnTheModelAndItMovesToTheOtherBucket()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("openai", "text-embed-alias");

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedScope = viewModel.Scopes.Single(scope => scope.Value == TuningScope.Model);

        Assert.NotNull(viewModel.Limits);
        Assert.Equal(ModelKind.Chat, viewModel.Limits.Kind.Value);

        viewModel.Limits.Kind = viewModel.Limits.Kinds.Single(choice => choice.Value == ModelKind.Embedding);

        await viewModel.SaveCommand.ExecuteAsync(null);

        ModelRow row = Assert.Single(fixture.Options.Current.Models);

        Assert.Equal(ModelKind.Embedding, row.Kind);
        Assert.True(row.IsUserEdited);
        Assert.Equal(
            3,
            viewModel.Session.Assignments.Single(item => item.Purpose == ModelPurpose.Embedding).Choices.Count);
    }

    [Fact]
    public async Task TheBudgetBoxIsOnlyLiveForModelsThatDeclareABudgetKnob()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedScope = viewModel.Scopes.Single(scope => scope.Value == TuningScope.Endpoint);

        Assert.True(viewModel.Tuning.HasBudget);

        viewModel.SelectedScope = viewModel.Scopes.Single(scope => scope.Value == TuningScope.Model);

        Assert.Equal(viewModel.SelectedTunedModel?.Profile.HasBudget, viewModel.Tuning.HasBudget);
    }

    [Fact]
    public async Task ABudgetTypedAtTheEndpointLevelIsStoredAndReadBack()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedScope = viewModel.Scopes.Single(scope => scope.Value == TuningScope.Endpoint);
        viewModel.Tuning.Budget = "4096";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(4_096, fixture.Options.Current.Providers.Single().Template.ThinkingBudget);
        Assert.Equal("4096", viewModel.Tuning.Budget);
    }

    [Fact]
    public async Task TheEndpointButtonNamesTheNextStateAndTheStopSurvivesAReload()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.ButtonStopEndpoint, viewModel.EndpointAction);
        Assert.True(viewModel.ToggleEndpointCommand.CanExecute(null));

        await viewModel.ToggleEndpointCommand.ExecuteAsync(null);

        ProviderItem endpoint = Assert.Single(viewModel.Session.Configured);

        Assert.False(endpoint.IsEnabled);
        Assert.False(fixture.Options.Current.Providers.Single().IsEnabled);
        Assert.Equal(ModelsText.ButtonStartEndpoint, viewModel.EndpointAction);
        Assert.Equal(ModelsText.StatusEndpointStopped(endpoint.Title), viewModel.Status);

        await viewModel.ToggleEndpointCommand.ExecuteAsync(null);

        Assert.True(fixture.Options.Current.Providers.Single().IsEnabled);
        Assert.Equal(ModelsText.ButtonStopEndpoint, viewModel.EndpointAction);
        Assert.Equal(ModelsText.StatusEndpointStarted(endpoint.Title), viewModel.Status);
    }

    [Fact]
    public async Task AStoppedEndpointKeepsItsKeyAndModelsAndBuildsNoClient()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.ToggleEndpointCommand.ExecuteAsync(null);

        ProviderRow row = Assert.Single(fixture.Options.Current.Providers);

        Assert.False(row.IsEnabled);
        Assert.NotEqual(string.Empty, row.KeyCipher);
        Assert.True(Assert.Single(fixture.Options.Current.Models).IsEnabled);
    }

    [Fact]
    public async Task StoppingAnOfficialEndpointThatNeverGotAKeyStillKeepsItAndItsModels()
    {
        using ModelsFixture fixture = new();

        await fixture.Options.SaveAsync(new ModelsOptions
        {
            Providers = [new ProviderRow { Key = "deepseek", IsEnabled = true }],
            Models = [new ModelRow { ProviderKey = "deepseek", Id = "deepseek-v4-pro", IsEnabled = true }]
        });

        ParametersViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.ToggleEndpointCommand.ExecuteAsync(null);

        ProviderRow row = Assert.Single(fixture.Options.Current.Providers);

        Assert.Equal("deepseek", row.Key);
        Assert.False(row.IsEnabled);
        Assert.Equal("deepseek-v4-pro", Assert.Single(fixture.Options.Current.Models).Id);
        Assert.Single(viewModel.Session.Configured);
        Assert.Equal(ModelsText.ButtonStartEndpoint, viewModel.EndpointAction);
    }

    [Fact]
    public async Task AnEndpointToggleThatCannotBeSavedGoesBackToWhatIsOnDisk()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptionsStore refusing = new(fixture.Paths, new CountingJsonStore { FailWrites = true });

        ParametersViewModel viewModel = Create(fixture, refusing);

        await viewModel.LoadCommand.ExecuteAsync(null);

        ProviderItem endpoint = Assert.Single(viewModel.Session.Configured);

        Assert.True(endpoint.IsEnabled);

        await viewModel.ToggleEndpointCommand.ExecuteAsync(null);

        Assert.True(endpoint.IsEnabled);
        Assert.Equal(ModelsText.StatusSaveFailed, viewModel.Status);
        Assert.Equal(ModelsText.ButtonStopEndpoint, viewModel.EndpointAction);
        Assert.True(refusing.Current.Providers.Single().IsEnabled);
    }

    [Fact]
    public async Task ParametersThatCannotBeSavedSaySoAndKeepWhatWasTyped()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptionsStore refusing = new(fixture.Paths, new CountingJsonStore { FailWrites = true });

        ParametersViewModel viewModel = Create(fixture, refusing);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedScope = viewModel.Scopes.Single(scope => scope.Value == TuningScope.Endpoint);
        viewModel.Tuning.Temperature = "0.4";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.StatusSaveFailed, viewModel.Status);
        Assert.Equal("0.4", viewModel.Tuning.Temperature);
        Assert.True(refusing.Current.EffectiveTuning("deepseek", "deepseek-v4-pro").IsEmpty);
    }

    private static ParametersViewModel Create(ModelsFixture fixture, ModelsOptionsStore? store = null)
    {
        return new ParametersViewModel(fixture.Session(store), new RecordingLogger<ParametersViewModel>());
    }
}
