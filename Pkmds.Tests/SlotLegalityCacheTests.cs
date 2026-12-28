namespace Pkmds.Tests;

[Collection("Sequential")]
public class SlotLegalityCacheTests
{
    [Theory]
    [InlineData("POKEMON BLUE-0.sav")]
    [InlineData("blue_vconsole.dat")]
    [InlineData("Pokemon - Silver Version (UE) [C][!].sav")]
    [InlineData("silver_vconsole.dat")]
    [InlineData("Black - Full Completion.sav")]
    [InlineData("moon.sav")]
    [InlineData("Test-Save-Scarlet.sav")]
    public void DisplayMatchesFreshAnalysisWithoutChangingSource(string name)
    {
        var vc = name.EndsWith("_vconsole.dat", StringComparison.Ordinal);
        var (save, state, _, app) = BunitTestHelpers.LoadSave(name, vc ? "sav.dat" : null);
        if (save is SAV1 or SAV2)
        {
            (save is SAV1 { IsVirtualConsole: true } or SAV2 { IsVirtualConsole: true }).Should().Be(vc);
            ParseSettings.AllowGBEraEvents.Should().Be(!vc);
        }
        var pokemon = save.PartyCount > 0 ? save.GetPartySlotAtIndex(0) : save.BlankPKM;
        if (pokemon.Species == 0)
        {
            pokemon.Species = 25;
        }
        var cache = state.SlotLegality!;
        var before = pokemon.Data.ToArray();
        var expected = LegalityUi.GetStatus(app.GetLegalityAnalysis(pokemon, true));
        app.GetSlotLegality(pokemon, null, 0, true).Should().Be(expected);
        app.GetSlotLegality(pokemon.Clone(), null, 0, true).Should().Be(expected);
        cache.Analyses.Should().Be(1);
        pokemon.Data.ToArray().Should().Equal(before);

        app.GetSlotLegality(pokemon, 0, 0).Should().Be(LegalityUi.GetStatus(app.GetLegalityAnalysis(pokemon)));
        cache.Analyses.Should().Be(2);
        cache.Count.Should().Be(2);

        if (pokemon is PK1 or PK2)
        {
            pokemon.NicknameTrash[0] ^= 1;
        }
        else
        {
            pokemon.Data[^1] ^= 1;
        }

        app.GetSlotLegality(pokemon, null, 0, true).Should().Be(LegalityUi.GetStatus(app.GetLegalityAnalysis(pokemon, true)));
        cache.Analyses.Should().Be(3);
        cache.Count.Should().Be(2);
    }

    [Fact]
    public void LetsGoFlatIndexMatchesSecondBoxSlot()
    {
        var (save, state, _, app) = BunitTestHelpers.LoadSave("Lets-Go-Pikachu-All-Pokemon.bin");
        var pokemon = save.GetPartySlotAtIndex(0);
        var expected = LegalityUi.GetStatus(app.GetLegalityAnalysis(pokemon));
        app.GetSlotLegality(pokemon, null, 25).Should().Be(expected);
        app.GetSlotLegality(pokemon.Clone(), null, 25).Should().Be(expected);
        app.GetSlotLegality(pokemon.Clone(), 1, 0).Should().Be(expected);
        state.SlotLegality!.Analyses.Should().Be(1);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 11, 59, 59, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task SelectionRechecksOccupiedSlotsOnlyWhenTheLegalityDatesChange()
    {
        var (save, state, _, _) = BunitTestHelpers.LoadSave("Black - Full Completion.sav");
        var clock = new Clock();
        var cache = state.SlotLegality = new SlotLegalityCache(save, clock);
        var refresh = new Pkmds.Web.Services.RefreshService(state);
        var app = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        var pokemon = save.GetPartySlotAtIndex(0);
        var cut = ctx.Render<PokemonSlotComponent>(p => p
            .Add(c => c.IsPartySlot, true)
            .Add(c => c.SlotNumber, 0)
            .Add(c => c.Pokemon, pokemon)
            .Add(c => c.OnSlotClick, EventCallback.Empty)
            .Add(c => c.GetClassFunction, () => string.Empty));

        await cut.InvokeAsync(refresh.RefreshSelection);
        cache.Analyses.Should().Be(1);
        clock.Now = clock.Now.AddSeconds(1);
        await cut.InvokeAsync(() =>
        {
            refresh.RefreshSelection();
            refresh.RefreshSelection();
            cache.Analyses.Should().Be(1, "offscreen indicators must not block selection");
        });
        await cache.IndicatorRefresh;
        cache.Analyses.Should().Be(2);
        await cut.InvokeAsync(refresh.RefreshSelection);
        cache.Analyses.Should().Be(2);

        clock.Now = clock.Now.AddDays(1);
        app.GetSlotLegality(pokemon, 0, 1);
        await cut.InvokeAsync(refresh.RefreshSelection);
        await cache.IndicatorRefresh;
        cache.Analyses.Should().Be(4, "each slot tracks the dates of its own indicator");
    }

    [Fact]
    public async Task DateRefreshYieldsBetweenGroupsAndSkipsDisposedSlots()
    {
        var (save, state, _, _) = BunitTestHelpers.LoadSave("moon.sav");
        var clock = new Clock();
        var cache = state.SlotLegality = new SlotLegalityCache(save, clock);
        var refresh = new Pkmds.Web.Services.RefreshService(state);
        var app = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        var cut = ctx.Render<PokemonSlotComponent>(p => p
            .Add(c => c.IsPartySlot, true)
            .Add(c => c.SlotNumber, 0)
            .Add(c => c.Pokemon, save.GetPartySlotAtIndex(0))
            .Add(c => c.OnSlotClick, EventCallback.Empty)
            .Add(c => c.GetClassFunction, () => string.Empty));
        var completed = 0;
        await cut.InvokeAsync(() =>
        {
            clock.Now = clock.Now.AddDays(1);
            refresh.RefreshSelection();
            cut.Instance.Dispose();
            for (var i = 0; i < 16; i++)
            {
                cache.QueueIndicator(() => completed++);
            }
            completed.Should().Be(0);
        });
        await cache.IndicatorRefresh;
        completed.Should().Be(16);
        cache.Analyses.Should().Be(1);
    }

    [Fact]
    public void GoEncounterDayAdvancesAtUtcNoon()
    {
        var (save, _, _, app) = BunitTestHelpers.LoadSave("moon.sav");
        var pokemon = save.GetPartySlotAtIndex(0);
        var clock = new Clock();
        var cache = new SlotLegalityCache(save, clock);
        cache.Get(app, pokemon, 0, 0, false);
        clock.Now = clock.Now.AddSeconds(1);
        cache.Get(app, pokemon, 0, 0, false);
        cache.Analyses.Should().Be(2);
    }

    [Fact]
    public void SameSlotDetectsEditsAndContextChangesAndClosingDropsCache()
    {
        var (save, state, _, app) = BunitTestHelpers.LoadSave("moon.sav");
        var pokemon = save.GetPartySlotAtIndex(0);
        var cache = state.SlotLegality!;
        void Check() => app.GetSlotLegality(pokemon, 0, 0).Should().Be(LegalityUi.GetStatus(app.GetLegalityAnalysis(pokemon)));
        Check();
        state.SelectedBoxNumber = 0;
        state.PinnedBoxNumber = 0;
        Check();
        cache.Analyses.Should().Be(1);
        pokemon.Species = pokemon.Species == 25 ? (ushort)26 : (ushort)25;
        Check();
        save.OT = "CHANGE";
        Check();
        cache.Analyses.Should().Be(3);
        var handler = ParseSettings.Settings.Handler;
        var original = handler.CheckActiveHandler;
        try
        {
            handler.CheckActiveHandler = !original;
            Check();
            cache.Analyses.Should().Be(4);
        }
        finally
        {
            handler.CheckActiveHandler = original;
        }

        state.SaveFile = null;
        state.SlotLegality.Should().BeNull();
        state.SaveFile = save;
        state.SlotLegality.Should().NotBeSameAs(cache);
        Check();
        state.SlotLegality!.Analyses.Should().Be(1);
    }

    [Fact]
    public async Task HiddenAndHaXSlotIndicatorsSkipAnalysis()
    {
        var (save, state, refresh, app) = BunitTestHelpers.LoadSave("Black - Full Completion.sav");
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        state.ShowLegalIndicator = state.ShowIllegalIndicator = state.ShowFishyIndicator = false;
        var cut = ctx.Render<PokemonSlotComponent>(p => p
            .Add(c => c.SlotNumber, 0)
            .Add(c => c.Pokemon, save.GetPartySlotAtIndex(0))
            .Add(c => c.IsPartySlot, true)
            .Add(c => c.OnSlotClick, EventCallback.Empty)
            .Add(c => c.GetClassFunction, () => string.Empty));
        state.SlotLegality!.Analyses.Should().Be(0);
        state.IsHaXEnabled = true;
        state.ShowLegalIndicator = true;
        cut.Render(p => p.Add(c => c.Pokemon, save.GetPartySlotAtIndex(0)));
        state.SlotLegality.Analyses.Should().Be(0);
        state.IsHaXEnabled = false;
        cut.Render(p => p.Add(c => c.Pokemon, save.GetPartySlotAtIndex(0)));
        cut.Render(p => p.Add(c => c.Pokemon, save.GetPartySlotAtIndex(0)));
        state.SlotLegality.Analyses.Should().Be(1);
    }
}
