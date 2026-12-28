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
        var (save, state, _, app) = BunitTestHelpers.LoadSave(name);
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
