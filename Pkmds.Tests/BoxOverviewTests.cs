namespace Pkmds.Tests;

public class BoxOverviewTests
{
    [Fact]
    public async Task OverviewUnmountsGridsOutsideTheRenderedWindow()
    {
        var save = new SAV7USUM { Version = GameVersion.US };
        var state = new TestAppState { IsHaXEnabled = true, SaveFile = save };
        var refresh = new TestRefreshService();
        var service = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        var provider = ctx.Render<MudDialogProvider>();
        var dialogs = ctx.Services.GetRequiredService<IDialogService>();
        await provider.InvokeAsync(() => dialogs.ShowAsync<BoxListDialog>("All Boxes"));
        var overview = provider.FindComponent<BoxListDialog>();

        overview.FindAll("[data-box-index]").Should().HaveCount(save.BoxCount);
        overview.FindComponents<BoxGrid>().Should().BeEmpty();

        await overview.InvokeAsync(() => overview.Instance.SetVisibleBoxes([0, 1]));
        overview.FindComponents<BoxGrid>().Select(grid => grid.Instance.BoxNumber).Should().Equal(0, 1);

        await overview.InvokeAsync(() => overview.Instance.SetVisibleBoxes([1, 2, save.BoxCount]));
        overview.FindComponents<BoxGrid>().Select(grid => grid.Instance.BoxNumber).Should().Equal(1, 2);
        overview.FindAll("[data-box-index]").Should().HaveCount(save.BoxCount);
    }

    [Fact]
    public void BadgeCacheReusesEquivalentPokemonAndInvalidatesAfterAnEditOrTrainerChange()
    {
        var cache = new BoxLegalityBadgeCache();
        var save = new SAV7USUM { Version = GameVersion.US, OT = "First" };
        var pokemon = new PK7 { Species = (ushort)Species.Pikachu };
        var analyses = 0;

        LegalityStatus Analyze(PKM _) => ++analyses % 2 == 1 ? LegalityStatus.Legal : LegalityStatus.Illegal;

        cache.GetStatus(save, 0, 0, pokemon, Analyze).Should().Be(LegalityStatus.Legal);
        cache.GetStatus(save, 0, 0, pokemon.Clone(), Analyze).Should().Be(LegalityStatus.Legal);
        analyses.Should().Be(1);

        pokemon.HeldItem = 1;
        cache.GetStatus(save, 0, 0, pokemon, Analyze).Should().Be(LegalityStatus.Illegal);
        save.OT = "Second";
        cache.GetStatus(save, 0, 0, pokemon, Analyze).Should().Be(LegalityStatus.Legal);
        analyses.Should().Be(3);
    }
}
