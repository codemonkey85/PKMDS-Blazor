using Pkmds.Core.LegalityAssistant;

namespace Pkmds.Tests;

public class LegalityAssistantTests
{
    [Fact]
    public void ProtectedMetLocation_BlocksCandidateWithoutChangingOriginal()
    {
        var original = new PK9 { Species = (ushort)Species.Pikachu, Version = GameVersion.SL, MetLocation = 8 };
        var candidate = (PK9)original.Clone();
        candidate.MetLocation = 12;

        var blocked = LegalityAssistantPreview.Compare(original, candidate, keepShiny: true, keepLocation: true);
        blocked.Conflicts.Should().ContainSingle().Which.Should().Be("met location or origin game");
        blocked.Changes.IsEmpty.Should().BeFalse();
        blocked.CanApply.Should().BeFalse();
        original.MetLocation.Should().Be(8);

        var allowed = LegalityAssistantPreview.Compare(original, candidate, keepShiny: true, keepLocation: false);
        allowed.CanApply.Should().BeTrue();
    }

    [Fact]
    public void DifferentSpecies_IsNeverAnApplicableRepair()
    {
        var original = new PK9 { Species = (ushort)Species.Pikachu };
        var candidate = new PK9 { Species = (ushort)Species.Raichu };

        var preview = LegalityAssistantPreview.Compare(original, candidate, keepShiny: false, keepLocation: false);

        preview.CanApply.Should().BeFalse();
        preview.Conflicts.Should().Contain("species or form");
    }

    [Fact]
    public void DraftGuard_RejectsDifferentSelectionOrEditsInPlace()
    {
        var save = BlankSaveFile.Get(GameVersion.SL, "TEST");
        var pokemon = new PK9 { Species = (ushort)Species.Pikachu };
        var slot = (SelectedPokemonType.Box, -1, 0, 1);
        var draft = new LegalityAssistantDraft(pokemon, save, slot);

        draft.IsCurrent(pokemon, save, slot).Should().BeTrue();
        draft.IsCurrent(pokemon, save, (SelectedPokemonType.Box, -1, 0, 2)).Should().BeFalse();
        draft.IsCurrent(pokemon.Clone(), save, slot).Should().BeFalse();

        pokemon.MetLocation = 99;
        draft.IsCurrent(pokemon, save, slot).Should().BeFalse();
    }

    [Fact]
    public void WireRequest_OnlyContainsTheReviewedFields()
    {
        var pokemon = new PK9
        {
            Species = (ushort)Species.Pikachu,
            Version = GameVersion.SL,
            OriginalTrainerName = "DO NOT SEND",
            TID16 = 47123
        };
        var analysis = new LegalityAnalysis(pokemon);

        var request = LegalityAssistantPreview.BuildRequest("Explain the checks", GameVersion.SL, pokemon, analysis);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(request,
            LegalityAssistantJsonContext.Default.LegalityAssistantRequest));

        json.RootElement.EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo(
            "prompt", "game", "species", "form", "isShiny", "status", "findings");
        json.RootElement.GetRawText().Should().NotContain("DO NOT SEND").And.NotContain("47123");
    }

    [Fact]
    public async Task CloudPlanner_RejectsUnknownActions()
    {
        using var http = new HttpClient(new ReplyHandler(HttpStatusCode.OK, """{"action":"save","explanation":"Save now"}"""));
        var assistant = new AzureLegalityAssistantService(http, new Uri("http://localhost/api/LegalityAssistant/plan"));

        var plan = await assistant.PlanAsync(ExampleRequest, CancellationToken.None);

        plan.Should().BeNull();
    }

    [Fact]
    public async Task CloudPlanner_UnavailableDoesNotReturnAnAction()
    {
        using var http = new HttpClient(new ReplyHandler(HttpStatusCode.BadGateway, ""));
        var assistant = new AzureLegalityAssistantService(http, new Uri("http://localhost/api/LegalityAssistant/plan"));

        var plan = await assistant.PlanAsync(ExampleRequest, CancellationToken.None);

        plan.Should().BeNull();
    }

    [Fact]
    public async Task DemoPanel_IsOptIn()
    {
        var state = new TestAppState { SaveFile = BlankSaveFile.Get(GameVersion.SL, "TEST") };
        var refresh = new TestRefreshService();
        var app = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        ctx.Services.AddSingleton<ILegalityAssistantService, DemoLegalityAssistantService>();

        var cut = ctx.Render<LegalityAssistantPanel>(parameters =>
            parameters.Add(p => p.Pokemon, new PK9 { Species = (ushort)Species.Pikachu }));

        cut.FindAll("textarea").Should().BeEmpty();
        cut.FindAll("button").Single(b => b.TextContent == "Try the assistant").Click();
        cut.FindAll("textarea").Should().ContainSingle();
        cut.Markup.Should().Contain("Keep shiny status").And.Contain("Keep met location and origin game");
    }

    private static LegalityAssistantRequest ExampleRequest => new("Explain the checks", "Scarlet",
        (ushort)Species.Pikachu, 0, false, "invalid", ["Encounter_UnableToMatchEncounter"]);

    private sealed class ReplyHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }
}
