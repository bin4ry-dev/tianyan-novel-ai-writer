using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Collections;
using global::TY.Framework.UI.Dialogs;
using global::TY.Framework.UI.Text;
using global::TY.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class EndpointsViewModelTests
{
    [Fact]
    public void TheConstructorTouchesNoDiskAndNoEmbeddedResource()
    {
        using ModelsFixture fixture = new();

        CountingJsonStore counting = new();
        ModelsOptionsStore store = new(fixture.Paths, counting);

        int reads = counting.Reads.Count;

        EndpointsViewModel viewModel = Create(fixture, store);

        Assert.Equal(reads, counting.Reads.Count);
        Assert.Empty(viewModel.Session.Providers);
        Assert.Empty(viewModel.Session.Officials);
        Assert.Empty(viewModel.Session.Configured);
        Assert.Empty(viewModel.Session.Assignments);
        Assert.Empty(viewModel.Listing.Catalog.All);
    }

    [Fact]
    public async Task LoadingFillsTheEndpointListAndTheCatalogSummary()
    {
        using ModelsFixture fixture = new();

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(ModelProviders.All.Count, viewModel.Session.Providers.Count);
        Assert.Equal(ModelProviders.All.Count, viewModel.Session.Officials.Count);
        Assert.Empty(viewModel.Session.Customs);
        Assert.NotNull(viewModel.SelectedProvider);
        Assert.Contains(
            fixture.Catalog.Artifact.Generated,
            viewModel.Session.CatalogSummary,
            StringComparison.Ordinal);
        Assert.Equal(
            [
                ModelPurpose.Chat,
                ModelPurpose.Structured,
                ModelPurpose.Polish,
                ModelPurpose.Embedding,
                ModelPurpose.Rerank,
                ModelPurpose.Image
            ],
            viewModel.Session.Assignments.Select(item => item.Purpose));
    }

    [Fact]
    public async Task ASuccessfulConnectionTestOffersToFetchAndSave()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"data\":[{\"id\":\"deepseek-v4-pro\"}]}";
        fixture.Confirm.Answer = false;

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedOfficial = viewModel.Session.Officials.Single(item => item.Key == "deepseek");
        viewModel.Password = ModelsFixture.KnownKey;

        await viewModel.TestCommand.ExecuteAsync(null);

        ConfirmRequest prompt = Assert.Single(fixture.Confirm.Asked);

        Assert.Equal(ModelsText.ButtonTest, prompt.Title);
        Assert.Equal(ModelsText.StatusReachable(1), prompt.Message);
        Assert.Equal(ModelsText.ButtonFetch, prompt.ConfirmText);
        Assert.Equal(FormText.Confirm, prompt.CancelText);
        Assert.True(prompt.ShowsCancelButton);
        Assert.Single(fixture.Http.Requests);
        Assert.Empty(fixture.Options.Current.Providers);
    }

    [Fact]
    public async Task AcceptingTheConnectionTestOfferFetchesModelsAndSavesTheEndpoint()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"data\":[{\"id\":\"deepseek-v4-pro\"}]}";

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedOfficial = viewModel.Session.Officials.Single(item => item.Key == "deepseek");
        viewModel.Password = ModelsFixture.KnownKey;

        await viewModel.TestCommand.ExecuteAsync(null);

        Assert.Single(fixture.Confirm.Asked);
        Assert.Equal(2, fixture.Http.Requests.Count);
        Assert.Equal("deepseek", Assert.Single(fixture.Options.Current.Providers).Key);
        Assert.Equal("deepseek-v4-pro", Assert.Single(fixture.Options.Current.Models).Id);
        Assert.Equal(EndpointsViewModel.KeyMask, viewModel.Password);
        Assert.Equal(ModelsText.StatusFetched(1, 0), viewModel.Status);
    }

    [Fact]
    public async Task TestingANonChatModelIsRefusedBeforeAnyRequestGoesOut()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(
            "siliconflow",
            "bge-reranker-v2-m3",
            ModelProtocols.OpenAI,
            string.Empty,
            ModelKind.Rerank);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        ModelItem model = viewModel.Listing.Catalog.Page[0];

        Assert.Equal(ModelKind.Rerank, model.Kind);

        await viewModel.TestModelCommand.ExecuteAsync(model);

        Assert.Empty(fixture.Http.Requests);
        Assert.Equal(ModelsText.StatusKindNotTestable(ModelsText.KindRerank), viewModel.Status);

        ConfirmRequest prompt = Assert.Single(fixture.Confirm.Asked);

        Assert.Equal(ModelsText.ButtonTestModel, prompt.Title);
        Assert.Equal(viewModel.Status, prompt.Message);
        Assert.Equal(FormText.Confirm, prompt.ConfirmText);
        Assert.False(prompt.ShowsCancelButton);
    }

    [Fact]
    public async Task ThePageOpensOnAnOfficialEndpointWithItsBuiltInAddress()
    {
        using ModelsFixture fixture = new();

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsOfficial);
        Assert.False(viewModel.IsManual);
        Assert.Same(viewModel.SelectedOfficial, viewModel.SelectedProvider);
        Assert.Equal(ModelProtocols.OpenAI, viewModel.SelectedProvider?.Protocol.Key);

        viewModel.SelectedOfficial = viewModel.Session.Officials.Single(item => item.Key == "deepseek");

        Assert.Same(viewModel.SelectedOfficial, viewModel.SelectedProvider);
        Assert.Equal(string.Empty, viewModel.SelectedProvider?.BaseUrl);
        Assert.Equal("https://api.deepseek.com/v1", viewModel.SelectedProvider?.EffectiveUrl);
    }

    [Fact]
    public async Task ACustomKindStartsEmptyAndOnlyListsTheEndpointsOfThatKind()
    {
        using ModelsFixture fixture = new();

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);

        Assert.True(viewModel.IsManual);
        Assert.NotNull(viewModel.SelectedProvider);
        Assert.True(viewModel.SelectedProvider.IsCustom);
        Assert.Equal(string.Empty, viewModel.SelectedProvider.BaseUrl);
        Assert.Equal(EndpointKind.Relay, viewModel.SelectedProvider.Kind);
        Assert.Empty(viewModel.Session.Customs);

        ProviderItem draft = viewModel.SelectedProvider;

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Reverse);

        Assert.NotSame(draft, viewModel.SelectedProvider);
        Assert.Equal(EndpointKind.Reverse, viewModel.SelectedProvider?.Kind);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);

        Assert.Same(draft, viewModel.SelectedProvider);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Official);

        Assert.True(viewModel.IsOfficial);
        Assert.Same(viewModel.SelectedOfficial, viewModel.SelectedProvider);
    }

    [Fact]
    public async Task EndpointNameShowsFetchTimeAndOfficialPlaceholderInTheField()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;
        options.Providers[0].Name = "不应显示的旧名称";
        options.Providers[0].FetchedAt = "2026-09-08 07:52";
        await fixture.Options.SaveAsync(options);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(
            ModelsText.SummaryEndpointNameHeader("2026-09-08 07:52"),
            viewModel.SelectedProvider?.SummaryEndpointNameHeader);
        Assert.Equal(ModelsText.NoticeOfficialEndpointName, viewModel.EndpointNamePlaceholder);
        Assert.Equal(string.Empty, viewModel.SelectedProvider?.Name);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);

        Assert.Equal(ModelsText.FieldEndpointName, viewModel.SelectedProvider?.SummaryEndpointNameHeader);
        Assert.Equal(string.Empty, viewModel.EndpointNamePlaceholder);
    }

    [Fact]
    public async Task TypingAnAddressIsTheWholeStepThereIsNothingToCreateFirst()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"data\":[{\"id\":\"claude-opus-4-5\"}]}";

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);
        viewModel.SelectedProvider!.BaseUrl = "https://relay.example.com";
        viewModel.Password = ModelsFixture.KnownKey;

        await viewModel.FetchCommand.ExecuteAsync(null);

        ProviderRow row = Assert.Single(fixture.Options.Current.Providers);

        Assert.True(ModelProviders.IsCustom(row.Key));
        Assert.Equal(EndpointKind.Relay, row.Kind);
        Assert.Equal(string.Empty, row.Name);
        Assert.Equal("https://relay.example.com", row.BaseUrl);
        Assert.NotEqual(string.Empty, row.KeyCipher);
        Assert.Equal(row.Key, viewModel.Session.CurrentEndpoint?.Key);
        Assert.Single(viewModel.Listing.Catalog.Page);
    }

    [Fact]
    public async Task ADifferentNameIsASecondEndpointAndTheSameNameEditsTheFirst()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"data\":[{\"id\":\"claude-opus-4-5\"}]}";

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);

        viewModel.SelectedProvider!.Name = "网关甲";
        viewModel.SelectedProvider.BaseUrl = "https://first.example.com";
        await viewModel.FetchCommand.ExecuteAsync(null);

        // Use NewEndpoint to start a fresh entry rather than mutating the saved one.
        viewModel.NewEndpointCommand.Execute(null);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);
        viewModel.SelectedProvider!.Name = "网关乙";
        viewModel.SelectedProvider.BaseUrl = "https://second.example.com";
        await viewModel.FetchCommand.ExecuteAsync(null);

        Assert.Equal(
            ["网关甲", "网关乙"],
            fixture.Options.Current.Providers.Select(row => row.Name).ToArray());

        // Fetch with the same name as an existing endpoint updates it.
        viewModel.NewEndpointCommand.Execute(null);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);
        viewModel.SelectedProvider!.Name = "网关甲";
        viewModel.SelectedProvider.BaseUrl = "https://moved.example.com";
        await viewModel.FetchCommand.ExecuteAsync(null);

        Assert.Equal(2, fixture.Options.Current.Providers.Count);
        Assert.Equal(
            "https://moved.example.com",
            fixture.Options.Current.Providers.Single(row => row.Name == "网关甲").BaseUrl);
    }

    [Fact]
    public async Task RelayAndReverseCanEachHoldMoreThanOneEndpointSideBySide()
    {
        using ModelsFixture fixture = new();

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        await Add(viewModel, EndpointKind.Relay, "网关甲", "https://first.example.com");
        await Add(viewModel, EndpointKind.Relay, "网关乙", "https://second.example.com");
        await Add(viewModel, EndpointKind.Reverse, "自家反代", "https://proxy.example.com");

        Assert.Equal(3, viewModel.Session.Customs.Count);
        Assert.Equal(3, fixture.Options.Current.Providers.Count);
        Assert.Equal(
            3,
            fixture.Options.Current.Providers.Select(row => row.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            [EndpointKind.Relay, EndpointKind.Relay, EndpointKind.Reverse],
            fixture.Options.Current.Providers.Select(row => row.Kind).ToArray());
    }

    [Fact]
    public async Task DeletingTheCurrentEndpointTakesItsModelsAndItsAssignmentsWithIt()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        AssignmentItem chat = viewModel.Session.Assignments.Single(item => item.Purpose == ModelPurpose.Chat);
        chat.Primary = chat.Choices.Single(choice => choice.ModelId == "deepseek-v4-pro");

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.True(fixture.Options.Current.Assignments
            .Single(row => row.Purpose == ModelPurpose.Chat).Primary.IsSet);
        Assert.Equal("deepseek", viewModel.Session.CurrentEndpoint?.Key);

        await viewModel.RemoveEndpointCommand.ExecuteAsync(null);

        Assert.Single(fixture.Confirm.Asked);
        Assert.Empty(fixture.Options.Current.Providers);
        Assert.Empty(fixture.Options.Current.Models);
        Assert.False(fixture.Options.Current.Assignments
            .Single(row => row.Purpose == ModelPurpose.Chat).Primary.IsSet);
        Assert.Empty(viewModel.Session.Configured);
        Assert.False(viewModel.RemoveEndpointCommand.CanExecute(null));
    }

    [Fact]
    public async Task RefusingTheDeleteConfirmationLeavesTheEndpointAlone()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        fixture.Confirm.Answer = false;

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.RemoveEndpointCommand.ExecuteAsync(null);

        Assert.Single(fixture.Options.Current.Providers);
        Assert.Single(fixture.Options.Current.Models);
    }

    [Fact]
    public async Task TheModelListCanShowEveryEndpointAtOnceWithItsOwnerOnEachRow()
    {
        using ModelsFixture fixture = new();

        await Pair(fixture);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.True(viewModel.Listing.IsHere);
        Assert.False(viewModel.Listing.ShowsOwner);
        Assert.Equal(ModelsText.ButtonScopeEvery, viewModel.Listing.ScopeAction);
        Assert.Equal("deepseek-v4-pro", Assert.Single(viewModel.Listing.Catalog.Page).Id);

        viewModel.ToggleScopeCommand.Execute(null);

        Assert.True(viewModel.Listing.IsEvery);
        Assert.True(viewModel.Listing.ShowsOwner);
        Assert.Equal(ModelsText.ButtonScopeHere, viewModel.Listing.ScopeAction);
        Assert.Equal(
            ["deepseek-v4-pro", "kimi-k2"],
            viewModel.Listing.Catalog.Page.Select(item => item.Id).Order().ToArray());
        Assert.Equal(
            2,
            viewModel.Listing.Catalog.Page.Select(item => item.Owner).Distinct(StringComparer.Ordinal).Count());

        viewModel.ToggleScopeCommand.Execute(null);

        Assert.Equal("deepseek-v4-pro", Assert.Single(viewModel.Listing.Catalog.Page).Id);
    }

    [Fact]
    public async Task SwitchingScopeTellsTheViewThatTheEndpointPickerChangedToo()
    {
        using ModelsFixture fixture = new();

        await Pair(fixture);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        List<string> changed = [];

        viewModel.Listing.PropertyChanged += (_, args) => changed.Add(args.PropertyName ?? string.Empty);

        viewModel.ToggleScopeCommand.Execute(null);

        Assert.False(viewModel.Listing.IsHere);
        Assert.Contains(nameof(ModelListing.IsHere), changed);
        Assert.Contains(nameof(ModelListing.ShowsOwner), changed);

        changed.Clear();

        viewModel.ToggleScopeCommand.Execute(null);

        Assert.True(viewModel.Listing.IsHere);
        Assert.Contains(nameof(ModelListing.IsHere), changed);
    }

    [Fact]
    public async Task TheEmptyHintNamesTheScopeItIsTalkingAbout()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", string.Empty);

        ModelsOptions options = fixture.Options.Current;
        options.Providers.Add(new ProviderRow { Key = "moonshot", IsEnabled = true });
        await fixture.Options.SaveAsync(options);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.ModelsNone, viewModel.Listing.Hint);

        viewModel.ToggleScopeCommand.Execute(null);

        Assert.Equal(ModelsText.ModelsNoneEvery, viewModel.Listing.Hint);

        fixture.Input.Answer = "kimi-k2";

        viewModel.ToggleScopeCommand.Execute(null);

        await viewModel.AddModelCommand.ExecuteAsync(null);

        ModelItem added = Assert.Single(viewModel.Listing.Catalog.Page);

        added.IsEnabled = false;

        await viewModel.ToggleModelCommand.ExecuteAsync(added);

        Assert.Equal(ModelsText.ModelsNoneEnabled, viewModel.Listing.Hint);

        viewModel.ToggleScopeCommand.Execute(null);

        Assert.Equal(ModelsText.ModelsNoneEnabledEvery, viewModel.Listing.Hint);
    }

    [Fact]
    public async Task TheEveryEndpointScopeNarrowsToEnabledModelsOnRequest()
    {
        using ModelsFixture fixture = new();

        await Pair(fixture);

        ModelsOptions options = fixture.Options.Current;
        options.Models.Single(row => row.Id == "kimi-k2").IsEnabled = false;
        await fixture.Options.SaveAsync(options);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.ToggleScopeCommand.Execute(null);

        Assert.Equal(ModelsText.ButtonEnabledEvery, viewModel.Listing.EnabledAction);
        Assert.True(viewModel.Listing.ShowsEnableAll);
        Assert.Equal(2, viewModel.Listing.Catalog.Total);

        viewModel.ToggleEnabledOnlyCommand.Execute(null);

        Assert.Equal(ModelsText.ButtonShowAll, viewModel.Listing.EnabledAction);
        Assert.False(viewModel.Listing.ShowsEnableAll);
        Assert.Equal("deepseek-v4-pro", Assert.Single(viewModel.Listing.Catalog.Page).Id);

        viewModel.ToggleEnabledOnlyCommand.Execute(null);

        Assert.Equal(2, viewModel.Listing.Catalog.Total);
    }

    [Fact]
    public async Task DisablingEveryModelAsksFirstAndThenReachesPastTheCurrentEndpoint()
    {
        using ModelsFixture fixture = new();

        await Pair(fixture);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.ToggleScopeCommand.Execute(null);

        Assert.Equal(ModelsText.ButtonDisableEvery, viewModel.Listing.DisableAllAction);
        Assert.Equal(ModelsText.ButtonEnableEvery, viewModel.Listing.EnableAllAction);

        fixture.Confirm.Answer = false;

        await viewModel.DisableAllCommand.ExecuteAsync(null);

        ConfirmRequest prompt = Assert.Single(fixture.Confirm.Asked);

        Assert.Equal(ModelsText.ButtonDisableEvery, prompt.Title);
        Assert.Equal(ModelsText.ConfirmDisableEvery(2), prompt.Message);
        Assert.Equal(2, fixture.Options.Current.Models.Count(row => row.IsEnabled));

        fixture.Confirm.Answer = true;

        await viewModel.DisableAllCommand.ExecuteAsync(null);

        Assert.Equal(2, fixture.Confirm.Asked.Count);
        Assert.DoesNotContain(fixture.Options.Current.Models, row => row.IsEnabled);
        Assert.Equal(ModelsText.StatusBulk(2), viewModel.Status);
    }

    [Fact]
    public async Task EnablingEveryModelNeedsNoConfirmationAndReachesPastTheCurrentEndpoint()
    {
        using ModelsFixture fixture = new();

        await Pair(fixture);

        ModelsOptions options = fixture.Options.Current;

        foreach (ModelRow row in options.Models)
        {
            row.IsEnabled = false;
        }

        await fixture.Options.SaveAsync(options);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.ToggleScopeCommand.Execute(null);

        await viewModel.EnableAllCommand.ExecuteAsync(null);

        Assert.Empty(fixture.Confirm.Asked);
        Assert.Equal(2, fixture.Options.Current.Models.Count(row => row.IsEnabled));
    }

    [Fact]
    public async Task TestingAModelInTheEveryEndpointScopeCallsItsOwnOwner()
    {
        using ModelsFixture fixture = new();

        await Pair(fixture);

        fixture.Http.Body = "{\"choices\":[{\"message\":{\"content\":\"pong\"}}]}";

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.ToggleScopeCommand.Execute(null);

        Assert.Equal("deepseek", viewModel.Session.CurrentEndpoint?.Key);

        ModelItem foreign = viewModel.Listing.Catalog.Page.Single(item => item.Id == "kimi-k2");

        await viewModel.TestModelCommand.ExecuteAsync(foreign);

        HttpRequestMessage request = Assert.Single(fixture.Http.Requests);

        Assert.Equal("https://api.moonshot.cn/v1/chat/completions", request.RequestUri?.ToString());
        Assert.Equal(ModelsText.StatusModelReachable("kimi-k2"), viewModel.Status);
    }

    [Fact]
    public async Task DeletingEveryEndpointAsksWithTheCountAndEmptiesTheWholeFile()
    {
        using ModelsFixture fixture = new();

        await Pair(fixture);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        AssignmentItem chat = viewModel.Session.Assignments.Single(item => item.Purpose == ModelPurpose.Chat);
        chat.Primary = chat.Choices.Single(choice => choice.ModelId == "kimi-k2");

        await viewModel.ApplyAssignmentCommand.ExecuteAsync(chat);

        Assert.True(fixture.Options.Current.Assignments
            .Single(row => row.Purpose == ModelPurpose.Chat).Primary.IsSet);

        viewModel.ToggleScopeCommand.Execute(null);

        Assert.Equal(ModelsText.ButtonRemoveEvery, viewModel.Listing.RemoveAction);

        fixture.Confirm.Answer = false;

        await viewModel.RemoveEndpointCommand.ExecuteAsync(null);

        ConfirmRequest prompt = Assert.Single(fixture.Confirm.Asked);

        Assert.Equal(ModelsText.ButtonRemoveEvery, prompt.Title);
        Assert.Equal(ModelsText.ConfirmRemoveEvery(2), prompt.Message);
        Assert.Equal(2, fixture.Options.Current.Providers.Count);

        fixture.Confirm.Answer = true;

        await viewModel.RemoveEndpointCommand.ExecuteAsync(null);

        Assert.Empty(fixture.Options.Current.Providers);
        Assert.Empty(fixture.Options.Current.Models);
        Assert.False(fixture.Options.Current.Assignments
            .Single(row => row.Purpose == ModelPurpose.Chat).Primary.IsSet);
        Assert.Empty(viewModel.Session.Configured);
        Assert.Empty(viewModel.Listing.Catalog.All);
        Assert.Equal(ModelsText.StatusEveryRemoved(2), viewModel.Status);
        Assert.Equal(ModelsText.StatusNoEndpoint, viewModel.Listing.Hint);
    }

    [Fact]
    public async Task TheCurrentEndpointScopeStillDeletesOnlyThatOneEndpoint()
    {
        using ModelsFixture fixture = new();

        await Pair(fixture);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.ButtonRemoveEndpoint, viewModel.Listing.RemoveAction);

        await viewModel.RemoveEndpointCommand.ExecuteAsync(null);

        ConfirmRequest prompt = Assert.Single(fixture.Confirm.Asked);

        Assert.Equal(ModelsText.ButtonRemoveEndpoint, prompt.Title);
        Assert.Equal("moonshot", Assert.Single(fixture.Options.Current.Providers).Key);
        Assert.Equal("kimi-k2", Assert.Single(fixture.Options.Current.Models).Id);
    }

    [Fact]
    public async Task TestingMalformedRequestHeadersShowsAReasonAndDoesNotSendOrSave()
    {
        using ModelsFixture fixture = new();

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);
        viewModel.SelectedProvider!.BaseUrl = "https://relay.example.com";
        viewModel.SelectedProvider.HeaderText = "Bad Header: value";

        await viewModel.TestCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.StatusInvalidRequest, viewModel.Status);
        Assert.Equal(ModelsText.StatusInvalidRequest, Assert.Single(fixture.Confirm.Asked).Message);
        Assert.Empty(fixture.Http.Requests);
        Assert.Empty(fixture.Options.Current.Providers);
    }

    [Theory]
    [InlineData("opencode.ai/inference")]
    [InlineData("ftp://relay.example.com")]
    [InlineData("https://")]
    public async Task TestingAnInvalidAddressShowsAReasonAndDoesNotSendOrSave(string address)
    {
        using ModelsFixture fixture = new();

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);
        viewModel.SelectedProvider!.BaseUrl = address;

        await viewModel.TestCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.StatusInvalidAddress, viewModel.Status);

        ConfirmRequest prompt = Assert.Single(fixture.Confirm.Asked);

        Assert.Equal(ModelsText.StatusInvalidAddress, prompt.Message);
        Assert.False(prompt.ShowsCancelButton);
        Assert.Empty(fixture.Http.Requests);

        await viewModel.FetchCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.StatusInvalidAddress, viewModel.Status);
        Assert.Empty(fixture.Http.Requests);
        Assert.Empty(fixture.Options.Current.Providers);
    }

    [Theory]
    [InlineData("opencode.ai/inference")]
    [InlineData("ftp://relay.example.com")]
    [InlineData("https://")]
    public async Task TestingAModelOnAnInvalidSavedAddressShowsTheAddressError(string address)
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro", baseUrl: address);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.TestModelCommand.ExecuteAsync(viewModel.Listing.Catalog.Page.Single());

        Assert.Equal(ModelsText.StatusInvalidAddress, viewModel.Status);

        ConfirmRequest prompt = Assert.Single(fixture.Confirm.Asked);

        Assert.Equal(ModelsText.StatusInvalidAddress, prompt.Message);
        Assert.False(prompt.ShowsCancelButton);
        Assert.Empty(fixture.Http.Requests);
    }

    [Fact]
    public async Task AManualEndpointWithNoAddressIsRefusedBeforeAnythingLeavesTheMachine()
    {
        using ModelsFixture fixture = new();

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Reverse);
        viewModel.SelectedProvider!.Name = "还没填地址的反代";

        await viewModel.TestCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.StatusNoAddress, viewModel.Status);

        await viewModel.FetchCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.StatusNoAddress, viewModel.Status);
        Assert.Empty(fixture.Http.Requests);
        Assert.Empty(fixture.Options.Current.Providers);
    }

    [Fact]
    public async Task SavingEncryptsTheKeyAndNeverWritesItInPlainText()
    {
        using ModelsFixture fixture = new();

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedOfficial = viewModel.Session.Officials.Single(item => item.Key == "deepseek");
        viewModel.SelectedProvider!.IsEnabled = true;
        viewModel.Password = ModelsFixture.KnownKey;

        await viewModel.SaveCommand.ExecuteAsync(null);

        string stored = await File.ReadAllTextAsync(fixture.Options.FilePath, TestContext.Current.CancellationToken);

        Assert.DoesNotContain(ModelsFixture.KnownKey, stored, StringComparison.Ordinal);
        Assert.Equal(EndpointsViewModel.KeyMask, viewModel.Password);
        Assert.NotEqual(string.Empty, fixture.Options.Current.Providers.Single().KeyCipher);
    }

    [Fact]
    public async Task OneButtonStoresTheAddressTheProtocolTheKeyAndTheModelList()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"data\":[{\"id\":\"claude-opus-4-5\"}]}";

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);

        viewModel.SelectedProvider!.Name = "公司网关";
        viewModel.SelectedProvider.BaseUrl = "https://relay.example.com";
        viewModel.SelectedProvider.Protocol = Assert.IsType<ModelProtocol>(
            ModelProtocols.Find(ModelProtocols.Anthropic));
        viewModel.Password = ModelsFixture.KnownKey;

        await viewModel.FetchCommand.ExecuteAsync(null);

        ProviderRow row = Assert.Single(fixture.Options.Current.Providers);

        Assert.True(row.IsEnabled);
        Assert.True(ModelProviders.IsCustom(row.Key));
        Assert.Equal(EndpointKind.Relay, row.Kind);
        Assert.Equal("公司网关", row.Name);
        Assert.Equal(ModelProtocols.Anthropic, row.ProtocolKey);
        Assert.Equal("https://relay.example.com", row.BaseUrl);
        Assert.NotEqual(string.Empty, row.KeyCipher);
        Assert.Single(fixture.Options.Current.Models);
        Assert.Single(viewModel.Listing.Catalog.Page);
    }

    [Fact]
    public async Task OnlyEndpointsThatWereReallySavedShowUpAsCurrentEndpoints()
    {
        using ModelsFixture fixture = new();

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(viewModel.Session.Configured);
        Assert.Equal(ModelsText.EndpointsNone, viewModel.Session.EndpointsHint);

        viewModel.SelectedOfficial = viewModel.Session.Officials.Single(item => item.Key == "deepseek");
        viewModel.SelectedProvider!.IsEnabled = true;
        viewModel.Password = ModelsFixture.KnownKey;

        await viewModel.SaveCommand.ExecuteAsync(null);

        ProviderItem only = Assert.Single(viewModel.Session.Configured);

        Assert.Equal("deepseek", only.Key);
        Assert.Equal(ModelsOptions.NoConcurrency, only.Concurrency.Value);
        Assert.Equal(string.Empty, viewModel.Session.EndpointsHint);
    }

    [Fact]
    public async Task ModelRowsKeepTheirCapabilitiesForTheParametersPage()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        ModelItem row = Assert.Single(viewModel.Listing.Catalog.Page);

        Assert.Equal(ModelKind.Chat, row.Kind);
        Assert.True(row.Profile.Tools);
        Assert.True(row.Profile.Context > 0);
    }

    [Fact]
    public async Task AnEndpointWithoutModelsExplainsWhatToDoNext()
    {
        using ModelsFixture fixture = new();

        EndpointsViewModel empty = Create(fixture);

        await empty.LoadCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.StatusNoEndpoint, empty.Listing.Hint);

        await fixture.EnableProviderAsync("deepseek", string.Empty);

        EndpointsViewModel loaded = Create(fixture);

        await loaded.LoadCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.ModelsNone, loaded.Listing.Hint);
    }

    [Fact]
    public async Task AnEndpointWithOnlyDisabledModelsExplainsWhatToDoNext()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", string.Empty);

        ModelsOptions options = fixture.Options.Current;
        options.Models.Add(new ModelRow
        {
            ProviderKey = "deepseek",
            Id = "deepseek-v4-pro",
            IsEnabled = false
        });
        await fixture.Options.SaveAsync(options);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.ModelsNoneEnabled, viewModel.Listing.Hint);

        ModelItem model = Assert.Single(viewModel.Listing.Catalog.Page);
        model.IsEnabled = true;
        await viewModel.ToggleModelCommand.ExecuteAsync(model);

        Assert.Equal(string.Empty, viewModel.Listing.Hint);
    }

    [Fact]
    public async Task TheModelListFollowsItsOwnEndpointDropdownNotTheEditorAbove()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;
        options.Providers.Add(new ProviderRow { Key = "moonshot", IsEnabled = true });
        options.Models.Add(new ModelRow { ProviderKey = "moonshot", Id = "kimi-k2" });

        await fixture.Options.SaveAsync(options);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.Session.Configured.Count);

        viewModel.Session.CurrentEndpoint = viewModel.Session.Configured.Single(item => item.Key == "moonshot");

        Assert.Equal("kimi-k2", Assert.Single(viewModel.Listing.Catalog.Page).Id);

        viewModel.SelectedOfficial = viewModel.Session.Officials.Single(item => item.Key == "zhipu");

        Assert.Equal("kimi-k2", Assert.Single(viewModel.Listing.Catalog.Page).Id);
    }

    [Fact]
    public async Task TheModelListPagesAndSearchesInsteadOfShowingEverything()
    {
        using ModelsFixture fixture = new();

        await Seed(fixture, 25);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(25, viewModel.Listing.Catalog.Total);
        Assert.Equal(10, viewModel.Listing.Catalog.Page.Count);
        Assert.Equal(3, viewModel.Listing.Catalog.PageCount);

        viewModel.Listing.Catalog.Filter = "v4-13";

        Assert.Equal("deepseek-v4-13", Assert.Single(viewModel.Listing.Catalog.Page).Id);

        viewModel.Listing.Catalog.Filter = "根本没有这个";

        Assert.Equal(CollectionsText.NoMatch, viewModel.Listing.Hint);
    }

    [Fact]
    public async Task TicksOnAPageThatScrolledAwayAreStillSaved()
    {
        using ModelsFixture fixture = new();

        await Seed(fixture, 25);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Listing.Catalog.Page[0].IsEnabled = true;

        string first = viewModel.Listing.Catalog.Page[0].Id;

        viewModel.Listing.Catalog.NextCommand.Execute(null);

        viewModel.Listing.Catalog.Page[0].IsEnabled = true;

        string second = viewModel.Listing.Catalog.Page[0].Id;

        await viewModel.SaveCommand.ExecuteAsync(null);

        string[] enabled = [.. fixture.Options.Current.Models.Where(row => row.IsEnabled).Select(row => row.Id)];

        Assert.Equal(2, enabled.Length);
        Assert.Contains(first, enabled);
        Assert.Contains(second, enabled);
    }

    [Fact]
    public async Task EnablingAModelOnALaterPageLeavesTheListWhereItWas()
    {
        using ModelsFixture fixture = new();

        await Seed(fixture, 25);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Listing.Catalog.NextCommand.Execute(null);
        viewModel.Listing.Catalog.NextCommand.Execute(null);

        Assert.Equal(3, viewModel.Listing.Catalog.PageNumber);

        ModelItem model = viewModel.Listing.Catalog.Page[0];

        model.IsEnabled = true;

        await viewModel.ToggleModelCommand.ExecuteAsync(model);

        Assert.Equal(3, viewModel.Listing.Catalog.PageNumber);
        Assert.Equal(model.Id, viewModel.Listing.Catalog.Page[0].Id);
        Assert.True(fixture.Options.Current.Models.Single(row => row.Id == model.Id).IsEnabled);
    }

    [Fact]
    public async Task ABulkEnableKeepsTheSearchAndThePageItWasRunFrom()
    {
        using ModelsFixture fixture = new();

        await Seed(fixture, 25);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Listing.Catalog.NextCommand.Execute(null);

        Assert.Equal(2, viewModel.Listing.Catalog.PageNumber);

        await viewModel.EnableAllCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.Listing.Catalog.PageNumber);
        Assert.Equal(25, fixture.Options.Current.Models.Count(row => row.IsEnabled));
    }

    [Fact]
    public async Task AModelTickThatCannotBeSavedGoesBackToWhatIsOnDisk()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptionsStore refusing = new(fixture.Paths, new CountingJsonStore { FailWrites = true });

        EndpointsViewModel viewModel = Create(fixture, refusing);

        await viewModel.LoadCommand.ExecuteAsync(null);

        ModelItem model = Assert.Single(viewModel.Listing.Catalog.Page);

        Assert.True(model.IsEnabled);

        model.IsEnabled = false;

        await viewModel.ToggleModelCommand.ExecuteAsync(model);

        Assert.True(model.IsEnabled);
        Assert.Equal(ModelsText.StatusSaveFailed, viewModel.Status);
        Assert.True(Assert.Single(fixture.Options.Current.Models).IsEnabled);
    }

    [Fact]
    public async Task APurposeChoiceThatCannotBeSavedGoesBackToWhatIsOnDisk()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptionsStore refusing = new(fixture.Paths, new CountingJsonStore { FailWrites = true });

        EndpointsViewModel viewModel = Create(fixture, refusing);

        await viewModel.LoadCommand.ExecuteAsync(null);

        AssignmentItem chat = viewModel.Session.Assignments.Single(item => item.Purpose == ModelPurpose.Chat);

        chat.Primary = chat.Choices.Single(choice => choice.ModelId == "deepseek-v4-pro");

        await viewModel.ApplyAssignmentCommand.ExecuteAsync(chat);

        Assert.False(chat.Primary.IsSet);
        Assert.Equal(ModelsText.StatusSaveFailed, viewModel.Status);
        Assert.False(refusing.Current.Assignments
            .Single(row => row.Purpose == ModelPurpose.Chat).Primary.IsSet);
    }

    [Fact]
    public async Task EnablingAModelImmediatelyPersistsAndRefreshesPurposeChoices()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", string.Empty);

        ModelsOptions options = fixture.Options.Current;
        options.Models.Add(new ModelRow
        {
            ProviderKey = "deepseek",
            Id = "deepseek-v4-pro",
            Kind = ModelKind.Chat
        });
        await fixture.Options.SaveAsync(options);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        ModelItem model = Assert.Single(viewModel.Listing.Catalog.Page);

        Assert.False(model.IsEnabled);
        Assert.Single(viewModel.Session.Assignments
            .Single(item => item.Purpose == ModelPurpose.Chat).Choices);

        model.IsEnabled = true;

        await viewModel.ToggleModelCommand.ExecuteAsync(model);

        Assert.True(Assert.Single(fixture.Options.Current.Models).IsEnabled);
        Assert.Equal(
            2,
            viewModel.Session.Assignments.Single(item => item.Purpose == ModelPurpose.Chat).Choices.Count);
    }

    [Fact]
    public async Task ChoosingAPurposeImmediatelyPersistsWithoutTheSaveCommand()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        AssignmentItem chat = viewModel.Session.Assignments.Single(item => item.Purpose == ModelPurpose.Chat);

        chat.Primary = chat.Choices.Single(choice => choice.ModelId == "deepseek-v4-pro");

        await viewModel.ApplyAssignmentCommand.ExecuteAsync(chat);

        ModelReference stored = fixture.Options.Current.Assignments
            .Single(item => item.Purpose == ModelPurpose.Chat).Primary;

        Assert.Equal("deepseek", stored.ProviderKey);
        Assert.Equal("deepseek-v4-pro", stored.ModelId);
    }

    [Fact]
    public async Task AssignmentHeaderShowsTheCurrentPrimaryAndFallback()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        AssignmentItem chat = viewModel.Session.Assignments.Single(item => item.Purpose == ModelPurpose.Chat);

        Assert.Equal(
            ModelsText.SummaryAssignment(
                ModelsText.PurposeChat,
                chat.Choices.Count - 1,
                ModelsText.LabelUnset,
                ModelsText.LabelUnset),
            chat.Header);

        chat.Primary = chat.Choices.Single(choice => choice.ModelId == "deepseek-v4-pro");

        Assert.Equal(
            ModelsText.SummaryAssignment(
                ModelsText.PurposeChat,
                chat.Choices.Count - 1,
                chat.Primary.Title,
                ModelsText.LabelUnset),
            chat.Header);
    }

    [Fact]
    public async Task ImmediateModelAndAssignmentChangesDoNotUseTheBottomSavedStatus()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        ModelItem model = Assert.Single(viewModel.Listing.Catalog.Page);
        model.IsEnabled = false;

        await viewModel.ToggleModelCommand.ExecuteAsync(model);

        Assert.NotEqual(ModelsText.StatusSaved, viewModel.Status);

        model.IsEnabled = true;
        await viewModel.ToggleModelCommand.ExecuteAsync(model);

        AssignmentItem chat = viewModel.Session.Assignments.Single(item => item.Purpose == ModelPurpose.Chat);
        chat.Primary = chat.Choices.Single(choice => choice.ModelId == "deepseek-v4-pro");

        await viewModel.ApplyAssignmentCommand.ExecuteAsync(chat);

        Assert.NotEqual(ModelsText.StatusSaved, viewModel.Status);
    }

    [Fact]
    public async Task EnablingAChatModelLeavesChatAndStructuredAssignmentsUnchanged()
    {
        using ModelsFixture fixture = new();

        await fixture.Options.SaveAsync(new ModelsOptions
        {
            Providers = [new ProviderRow { Key = "deepseek", IsEnabled = true }],
            Models =
            [
                new ModelRow
                {
                    ProviderKey = "deepseek",
                    Id = "deepseek-v4-pro",
                    Kind = ModelKind.Chat,
                    IsEnabled = true
                },
                new ModelRow
                {
                    ProviderKey = "deepseek",
                    Id = "deepseek-v4-flash",
                    Kind = ModelKind.Chat,
                    IsEnabled = false
                }
            ],
            Assignments =
            [
                new ModelAssignment
                {
                    Purpose = ModelPurpose.Chat,
                    Primary = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" }
                },
                new ModelAssignment
                {
                    Purpose = ModelPurpose.Structured,
                    Primary = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" }
                }
            ]
        });

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        ModelItem latest = viewModel.Session.Rows.Single(item => item.Id == "deepseek-v4-flash");
        latest.IsEnabled = true;

        await viewModel.ToggleModelCommand.ExecuteAsync(latest);

        Assert.Equal(
            "deepseek-v4-pro",
            fixture.Options.Current.Assignments.Single(item => item.Purpose == ModelPurpose.Chat).Primary.ModelId);
        Assert.Equal(
            "deepseek-v4-pro",
            fixture.Options.Current.Assignments.Single(item => item.Purpose == ModelPurpose.Structured).Primary.ModelId);

        ModelChoices choices = new(fixture.Options, fixture.Resolver);
        Assert.Equal(
            ["deepseek-v4-pro", "deepseek-v4-flash"],
            choices.ForChat().Select(item => item.ModelId).ToArray());
    }

    [Fact]
    public async Task OnlyEnabledModelsCanBeAssignedToAPurpose()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        AssignmentItem chat = viewModel.Session.Assignments.Single(item => item.Purpose == ModelPurpose.Chat);
        AssignmentItem embedding = viewModel.Session.Assignments
            .Single(item => item.Purpose == ModelPurpose.Embedding);

        Assert.Equal(2, chat.Choices.Count);
        Assert.False(chat.Choices[0].IsSet);

        Assert.Equal(
            [ModelChoice.Unset, ModelChoice.BuiltinEmbedding],
            embedding.Choices);

        Assert.Equal(ModelChoice.BuiltinEmbedding, embedding.Primary);
    }

    [Fact]
    public async Task AModelIdTypedByHandJoinsTheListAlreadyEnabled()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", string.Empty);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        fixture.Input.Answer = "  deepseek-v4-pro  ";

        await viewModel.AddModelCommand.ExecuteAsync(null);

        ModelRow row = Assert.Single(fixture.Options.Current.Models);

        Assert.Equal("deepseek-v4-pro", row.Id);
        Assert.True(row.IsEnabled);
        Assert.Equal(ModelKind.Chat, row.Kind);
        Assert.Single(viewModel.Listing.Catalog.Page);

        await viewModel.AddModelCommand.ExecuteAsync(null);

        Assert.Single(fixture.Options.Current.Models);
        Assert.Equal(ModelsText.StatusModelExists, viewModel.Status);
    }

    [Fact]
    public async Task AnEmbeddingIdTypedByHandLandsInTheEmbeddingBucket()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("openai", string.Empty);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        fixture.Input.Answer = "text-embedding-3-large";

        await viewModel.AddModelCommand.ExecuteAsync(null);

        Assert.Equal(ModelKind.Embedding, Assert.Single(fixture.Options.Current.Models).Kind);

        AssignmentItem embedding = viewModel.Session.Assignments
            .Single(item => item.Purpose == ModelPurpose.Embedding);

        Assert.Equal(3, embedding.Choices.Count);
        Assert.Contains(ModelChoice.BuiltinEmbedding, embedding.Choices);
        Assert.Contains(embedding.Choices, choice => choice.ModelId == "text-embedding-3-large");
    }

    [Fact]
    public async Task ASelectedModelCanBeDeletedFromTheList()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        ModelItem model = Assert.Single(viewModel.Listing.Catalog.Page);

        await viewModel.RemoveModelCommand.ExecuteAsync(model);

        Assert.Single(fixture.Confirm.Asked);
        Assert.Empty(fixture.Options.Current.Models);
        Assert.Empty(viewModel.Listing.Catalog.Page);
    }

    [Fact]
    public async Task EnableAllAndDisableAllActOnWhatTheSearchLeftOnScreen()
    {
        using ModelsFixture fixture = new();

        await Seed(fixture, 25);

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.EnableAllCommand.ExecuteAsync(null);

        Assert.Equal(25, fixture.Options.Current.Models.Count(row => row.IsEnabled));

        viewModel.Listing.Catalog.Filter = "v4-1";

        int matched = viewModel.Listing.Catalog.Total;

        Assert.True(matched is > 0 and < 25);

        await viewModel.DisableAllCommand.ExecuteAsync(null);

        Assert.Equal(25 - matched, fixture.Options.Current.Models.Count(row => row.IsEnabled));
    }

    [Fact]
    public async Task TestingOneModelSendsARealRequestAndReportsWhatCameBack()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        fixture.Http.Body = "{\"choices\":[{\"message\":{\"content\":\"pong\"}}]}";

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        ModelItem model = viewModel.Listing.Catalog.Page[0];

        Assert.False(viewModel.TestModelCommand.CanExecute(null));
        Assert.True(viewModel.TestModelCommand.CanExecute(model));

        await viewModel.TestModelCommand.ExecuteAsync(model);

        HttpRequestMessage request = Assert.Single(fixture.Http.Requests);

        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api.deepseek.com/v1/chat/completions", request.RequestUri?.ToString());
        Assert.Equal(ModelsText.StatusModelReachable("deepseek-v4-pro"), viewModel.Status);

        ConfirmRequest prompt = Assert.Single(fixture.Confirm.Asked);

        Assert.Equal(ModelsText.ButtonTestModel, prompt.Title);
        Assert.Equal(viewModel.Status, prompt.Message);
        Assert.Equal(FormText.Confirm, prompt.ConfirmText);
        Assert.False(prompt.ShowsCancelButton);
    }

    [Fact]
    public async Task ARefusedModelTestPutsTheEndpointsOwnWordsOnScreenWithoutTheKey()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        fixture.Http.Status = HttpStatusCode.Unauthorized;
        fixture.Http.Body = "{\"error\":\"bad key " + ModelsFixture.KnownKey + "\"}";

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.TestModelCommand.ExecuteAsync(viewModel.Listing.Catalog.Page[0]);

        Assert.Contains(ModelsText.StatusUnauthorized, viewModel.Status, StringComparison.Ordinal);
        Assert.Contains("bad key", viewModel.Status, StringComparison.Ordinal);
        Assert.DoesNotContain(ModelsFixture.KnownKey, viewModel.Status, StringComparison.Ordinal);

        ConfirmRequest prompt = Assert.Single(fixture.Confirm.Asked);

        Assert.Equal(viewModel.Status, prompt.Message);
        Assert.False(prompt.ShowsCancelButton);
        Assert.DoesNotContain(ModelsFixture.KnownKey, prompt.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFirstEndpointSavedBecomesTheOneTheModelListIsPointedAt()
    {
        using ModelsFixture fixture = new();

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Null(viewModel.Session.CurrentEndpoint);
        Assert.False(viewModel.AddModelCommand.CanExecute(null));

        viewModel.SelectedOfficial = viewModel.Session.Officials.Single(item => item.Key == "deepseek");
        viewModel.SelectedProvider!.IsEnabled = true;
        viewModel.Password = ModelsFixture.KnownKey;

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal("deepseek", viewModel.Session.CurrentEndpoint?.Key);
        Assert.True(viewModel.AddModelCommand.CanExecute(null));
    }

    [Fact]
    public async Task TheNameBoxStaysOnScreenButGoesDeadForOfficialEndpoints()
    {
        using ModelsFixture fixture = new();

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsOfficial);
        Assert.False(viewModel.IsManual);
        Assert.True(viewModel.SelectedProvider?.IsOfficial);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);

        Assert.True(viewModel.IsManual);
        Assert.True(viewModel.SelectedProvider?.IsCustom);

        viewModel.SelectedProvider!.Name = "公司网关";

        Assert.Equal("公司网关", viewModel.SelectedProvider.Title);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Official);

        Assert.False(viewModel.IsManual);
        Assert.True(viewModel.SelectedProvider?.IsOfficial);
    }

    [Fact]
    public async Task AFinishedFetchStaysOnTheSavedEndpointSoItCanBeEditedDirectly()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"data\":[{\"id\":\"claude-opus-4-5\"}]}";

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);
        viewModel.SelectedProvider!.Name = "网关甲";
        viewModel.SelectedProvider.BaseUrl = "https://first.example.com";
        viewModel.Password = ModelsFixture.KnownKey;

        await viewModel.FetchCommand.ExecuteAsync(null);

        // Form stays on the just-saved endpoint rather than blanking.
        Assert.Equal("网关甲", viewModel.SelectedProvider?.Name);
        Assert.Equal("https://first.example.com", viewModel.SelectedProvider?.BaseUrl);
        Assert.Equal(EndpointsViewModel.KeyMask, viewModel.Password);
        Assert.Equal("网关甲", Assert.Single(fixture.Options.Current.Providers).Name);

        // NewEndpoint blanks the form so the next entry starts fresh.
        viewModel.NewEndpointCommand.Execute(null);

        viewModel.SelectedProvider!.Name = "网关乙";
        viewModel.SelectedProvider.BaseUrl = "https://second.example.com";

        await viewModel.FetchCommand.ExecuteAsync(null);

        Assert.Equal(
            ["网关甲", "网关乙"],
            fixture.Options.Current.Providers.Select(row => row.Name).ToArray());
    }

    [Fact]
    public async Task AFailedFetchKeepsWhatWasTypedSoTheAddressCanBeFixed()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Status = HttpStatusCode.Unauthorized;

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);
        viewModel.SelectedProvider!.Name = "填错了的网关";
        viewModel.SelectedProvider.BaseUrl = "https://wrong.example.com";

        await viewModel.FetchCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.StatusFetchFailed, viewModel.Status);
        Assert.Equal("填错了的网关", viewModel.SelectedProvider?.Name);
        Assert.Equal("https://wrong.example.com", viewModel.SelectedProvider?.BaseUrl);
    }

    [Fact]
    public async Task ARelayWhoseKeyListsNoModelsSaysSoOnTestAndOnFetchInsteadOfBlamingTheProtocol()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"success\":true,\"data\":[],\"object\":\"list\"}";

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);
        viewModel.SelectedProvider!.BaseUrl = "https://relay.example.com/";
        viewModel.Password = ModelsFixture.KnownKey;

        await viewModel.TestCommand.ExecuteAsync(null);

        ConfirmRequest prompt = Assert.Single(fixture.Confirm.Asked);

        Assert.Equal(ModelsText.StatusCatalogEmpty, prompt.Message);
        Assert.False(prompt.ShowsCancelButton);

        await viewModel.FetchCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.StatusCatalogEmpty, viewModel.Status);
        Assert.Equal(2, fixture.Http.Requests.Count);
        Assert.All(
            fixture.Http.Requests,
            request => Assert.Equal("https://relay.example.com/v1/models", request.RequestUri?.ToString()));
    }

    [Fact]
    public async Task NewEndpointAsksFirstAndLeavesStoredEndpointsAlone()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        // The form is currently showing deepseek (the saved endpoint).
        // Switch to Reverse and partially fill it — but do NOT save.
        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Reverse);
        viewModel.SelectedProvider!.Name = "写了一半";
        viewModel.SelectedProvider.BaseUrl = "https://half.example.com";
        viewModel.Password = ModelsFixture.KnownKey;

        fixture.Confirm.Answer = false;

        viewModel.NewEndpointCommand.Execute(null);

        Assert.Single(fixture.Confirm.Asked);
        Assert.Equal("写了一半", viewModel.SelectedProvider?.Name);

        fixture.Confirm.Answer = true;

        viewModel.NewEndpointCommand.Execute(null);

        Assert.Equal(string.Empty, viewModel.SelectedProvider?.Name);
        Assert.Equal(string.Empty, viewModel.SelectedProvider?.BaseUrl);
        Assert.Equal(string.Empty, viewModel.Password);
        Assert.Equal(ModelsText.StatusNewEndpoint, viewModel.Status);
        Assert.Single(fixture.Options.Current.Providers);
        Assert.Single(fixture.Options.Current.Models);
    }

    [Fact]
    public async Task NewEndpointForAnOfficialKindOnlyEmptiesTheKeyBox()
    {
        using ModelsFixture fixture = new();

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedOfficial = viewModel.Session.Officials.Single(item => item.Key == "deepseek");
        viewModel.Password = ModelsFixture.KnownKey;

        viewModel.NewEndpointCommand.Execute(null);

        Assert.Equal(string.Empty, viewModel.Password);
        Assert.Equal("deepseek", viewModel.SelectedProvider?.Key);
        Assert.Equal("https://api.deepseek.com/v1", viewModel.SelectedProvider?.EffectiveUrl);
    }

    private static async Task Add(
        EndpointsViewModel viewModel,
        EndpointKind kind,
        string name,
        string address)
    {
        viewModel.NewEndpointCommand.Execute(null);

        viewModel.SelectedKind = EndpointKinds.Find(kind);
        viewModel.SelectedProvider!.Name = name;
        viewModel.SelectedProvider.BaseUrl = address;

        await viewModel.SaveCommand.ExecuteAsync(null);
    }

    private static async Task Pair(ModelsFixture fixture)
    {
        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;

        fixture.Protector.TryProtect(ModelsFixture.KnownKey, out string cipher);

        options.Providers.Add(new ProviderRow
        {
            Key = "moonshot",
            ProtocolKey = ModelProtocols.OpenAI,
            KeyCipher = cipher,
            IsEnabled = true
        });

        options.Models.Add(new ModelRow
        {
            ProviderKey = "moonshot",
            Id = "kimi-k2",
            Kind = ModelKind.Chat,
            IsEnabled = true
        });

        await fixture.Options.SaveAsync(options);
    }

    [Fact]
    public async Task TheFetchButtonSwitchesToRefetchOnceTheEndpointHasBeenPulled()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"data\":[{\"id\":\"claude-opus-4-5\"}]}";

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedKind = EndpointKinds.Find(EndpointKind.Relay);
        viewModel.SelectedProvider!.BaseUrl = "https://relay.example.com";
        viewModel.Password = ModelsFixture.KnownKey;

        Assert.Equal(ModelsText.ButtonFetch, viewModel.FetchAction);

        await viewModel.FetchCommand.ExecuteAsync(null);

        Assert.Equal(ModelsText.ButtonRefetch, viewModel.FetchAction);
    }

    [Fact]
    public async Task ARenamedAwayModelLeavesTheListButStaysInStorage()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal("deepseek-v4-pro", Assert.Single(viewModel.Listing.Catalog.Page).Id);

        fixture.Http.Body = "{\"data\":[{\"id\":\"deepseek-v4-flash\"}]}";

        await viewModel.FetchCommand.ExecuteAsync(null);

        Assert.Equal("deepseek-v4-flash", Assert.Single(viewModel.Listing.Catalog.Page).Id);
        Assert.Contains(
            fixture.Options.Current.Models,
            row => row.Id == "deepseek-v4-pro" && row.IsRetired);
    }

    private static async Task Seed(ModelsFixture fixture, int count)
    {
        await fixture.EnableProviderAsync("deepseek", string.Empty);

        ModelsOptions options = fixture.Options.Current;

        for (int index = 1; index <= count; index++)
        {
            options.Models.Add(new ModelRow { ProviderKey = "deepseek", Id = $"deepseek-v4-{index}" });
        }

        await fixture.Options.SaveAsync(options);
    }

    [Fact]
    public async Task TheCancelButtonOnlyExistsWhileARequestIsInFlightAndItStopsWhicheverIsRunning()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Gate = new TaskCompletionSource();

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedOfficial = viewModel.Session.Officials.Single(item => item.Key == "deepseek");
        viewModel.Password = ModelsFixture.KnownKey;

        Assert.False(viewModel.IsCancellable);
        Assert.False(viewModel.StopCommand.CanExecute(null));

        Task testing = viewModel.TestCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsCancellable);
        Assert.True(viewModel.StopCommand.CanExecute(null));

        viewModel.StopCommand.Execute(null);

        await testing;

        Assert.Equal(ModelsText.StatusCanceled, viewModel.Status);
        Assert.False(viewModel.IsCancellable);
        Assert.False(viewModel.StopCommand.CanExecute(null));
    }

    [Fact]
    public async Task AHangingModelFetchIsStoppableByTheSameButton()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        fixture.Http.Gate = new TaskCompletionSource();

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Task fetching = viewModel.FetchCommand.ExecuteAsync(null);

        Assert.True(viewModel.StopCommand.CanExecute(null));

        viewModel.StopCommand.Execute(null);

        await fetching;

        Assert.Equal(ModelsText.StatusCanceled, viewModel.Status);
        Assert.False(viewModel.IsCancellable);
    }

    [Fact]
    public async Task APrimaryChangedElsewhereShowsUpOnTheOpenAssignmentPage()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        AssignmentItem chat = viewModel.Session.Assignments.Single(item => item.Purpose == ModelPurpose.Chat);

        Assert.Equal(ModelChoice.Unset, chat.Primary);

        ModelChoices choices = new(fixture.Options, fixture.Resolver);

        await choices.AssignAsync(
            ModelRole.Chat,
            new ModelOption("deepseek", "deepseek-v4-pro", "DeepSeek V4 Pro"),
            null,
            TestContext.Current.CancellationToken);

        Assert.Same(chat, viewModel.Session.Assignments.Single(item => item.Purpose == ModelPurpose.Chat));
        Assert.Equal("deepseek-v4-pro", chat.Primary.ModelId);
        Assert.Equal(ModelChoice.Unset, chat.Fallback);
    }

    [Fact]
    public async Task APolishPrimaryChangedElsewhereAlsoShowsUpWithoutReopeningThePage()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        AssignmentItem polish = viewModel.Session.Assignments.Single(item => item.Purpose == ModelPurpose.Polish);

        ModelChoices choices = new(fixture.Options, fixture.Resolver);

        await choices.AssignAsync(
            ModelRole.Polish,
            new ModelOption("deepseek", "deepseek-v4-pro", "DeepSeek V4 Pro"),
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal("deepseek-v4-pro", polish.Primary.ModelId);
    }

    [Fact]
    public async Task FollowingAnOutsideWriteKeepsTheSixRowsAndTheirCandidateLists()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        EndpointsViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        AssignmentItem[] before = [.. viewModel.Session.Assignments];

        ModelChoices choices = new(fixture.Options, fixture.Resolver);

        await choices.AssignAsync(
            ModelRole.Chat,
            new ModelOption("deepseek", "deepseek-v4-pro", "DeepSeek V4 Pro"),
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal(before, viewModel.Session.Assignments);
        Assert.Equal(ModelPurposes.All.Count, viewModel.Session.Assignments.Count);
    }

    private static EndpointsViewModel Create(ModelsFixture fixture, ModelsOptionsStore? store = null)
    {
        return new EndpointsViewModel(
            fixture.Session(store),
            fixture.Input,
            fixture.Confirm,
            new RecordingLogger<EndpointsViewModel>());
    }
}
