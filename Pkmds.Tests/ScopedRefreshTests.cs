using Pkmds.Web.Services;

namespace Pkmds.Tests;

[Collection("Sequential")]
public class ScopedRefreshTests
{
    [Fact]
    public void ProductionRefreshKeepsStorageAndSelectionScoped()
    {
        var state = new TestAppState();
        var refresh = new RefreshService(state);
        var events = Observe(refresh);
        refresh.RefreshBoxState();
        refresh.RefreshPartyState();
        refresh.RefreshBoxAndPartyState();
        refresh.RefreshSelection();
        refresh.RefreshSprites();
        refresh.Refresh();
        events.Should().Equal("box", "party", "box", "party", "selection", "sprites", "app");

        state.SaveFile = new SAV7b();
        events.Clear();
        refresh.RefreshPartyState();
        refresh.RefreshBoxState();
        events.Should().Equal("box", "party", "box", "party");
    }

    [Fact]
    public void PartialBatchFlushesCommittedScopesOnceOnExit()
    {
        var refresh = new RefreshService(new TestAppState());
        var events = Observe(refresh);
        Action apply = () =>
        {
            using var batch = refresh.BatchStorageChanges();
            refresh.RefreshBoxState();
            using (refresh.BatchStorageChanges())
            {
                refresh.RefreshBoxAndPartyState();
                refresh.RefreshPartyState();
            }
            events.Should().BeEmpty();
            throw new OperationCanceledException();
        };
        apply.Should().Throw<OperationCanceledException>();
        events.Should().Equal("box", "party");
        refresh.RefreshBoxState();
        events.Should().Equal("box", "party", "box");
    }

    [Fact]
    public async Task SelectionRendersOnlyPreviousAndNextSlotsAndDisposesListeners()
    {
        var (save, state, _, _) = BunitTestHelpers.LoadSave("moon.sav");
        var refresh = new RefreshService(state);
        var app = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        var grid = ctx.Render<BoxGrid>(p => p.Add(g => g.BoxNumber, 0));
        var slots = grid.FindComponents<BoxSlotComponent>();
        // bUnit's RenderCount can include descendant updates from MudPaper.
        // Use the same Razor-body counter as the published browser harness.
        var renders = 0;
        PokemonSlotComponent.RenderObserved = () => renders++;
        try
        {
            await grid.InvokeAsync(() => app.SetSelectedBoxPokemon(save.GetBoxSlotAtIndex(0, 0), 0, 0));
            renders.Should().Be(1);
            await grid.InvokeAsync(() => app.SetSelectedBoxPokemon(save.GetBoxSlotAtIndex(0, 1), 0, 1));
            renders.Should().Be(3);
        }
        finally
        {
            PokemonSlotComponent.RenderObserved = null;
        }
        slots[0].Find(".square-slot").ClassList.Should().NotContain(Constants.SelectedSlotClass);
        slots[1].Find(".square-slot").ClassList.Should().Contain(Constants.SelectedSlotClass);
        var before = slots[2].RenderCount;
        var replacement = save.GetPartySlotAtIndex(0);
        replacement.Species = 25;
        replacement.HeldItem = 1;
        save.SetBoxSlotAtIndex(replacement, 0, 2);
        await grid.InvokeAsync(refresh.RefreshBoxState);
        slots[2].RenderCount.Should().BeGreaterThan(before);
        slots[2].Find(".square-slot").GetAttribute("title").Should().Be(app.GetPokemonSpeciesName(25));
        slots[2].Find(".held-item-icon").Should().NotBeNull();
        await ctx.DisposeComponentsAsync();
        app.ClearSelection();
        refresh.RefreshSprites();
        refresh.RefreshBoxState();
    }

    [Fact]
    public async Task LetsGoPartyChangesRefreshLinkedBoxBadges()
    {
        var (save, state, _, _) = BunitTestHelpers.LoadSave("Lets-Go-Pikachu-All-Pokemon.bin");
        var storage = ((SAV7b)save).Storage;
        var refresh = new RefreshService(state);
        var app = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        var grid = ctx.Render<LetsGoBoxGrid>();
        var count = grid.FindAll("[title^='Party Slot ']").Count;
        count.Should().BeGreaterThan(1);

        storage.ClearPartySlot(0).Should().BeTrue();
        await grid.InvokeAsync(refresh.RefreshPartyState);
        grid.FindAll("[title^='Party Slot ']").Count.Should().Be(count - 1);
    }

    private static List<string> Observe(IRefreshService service)
    {
        var events = new List<string>();
        service.OnAppStateChanged += () => events.Add("app");
        service.OnBoxStateChanged += () => events.Add("box");
        service.OnPartyStateChanged += () => events.Add("party");
        service.OnSelectionChanged += () => events.Add("selection");
        service.OnSpritesChanged += () => events.Add("sprites");
        return events;
    }
}
