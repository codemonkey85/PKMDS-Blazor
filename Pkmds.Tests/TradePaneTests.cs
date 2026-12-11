namespace Pkmds.Tests;

public sealed class TradePaneTests
{
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(99, 0)]
    [InlineData(0, -1)]
    [InlineData(0, 30)]
    public async Task StaleBoxSelectionIsIgnored(int box, int slot)
    {
        var save = new SAV7SM { Version = GameVersion.MN };
        save.SetBoxSlotAtIndex(new PK7 { Species = (ushort)Species.Pikachu }, 1, 0, EntityImportSettings.None);
        var state = new TestAppState { SaveFile = save };
        var refresh = new TestRefreshService();
        var app = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        ctx.Render<MudPopoverProvider>();

        var pane = ctx.Render<TradePane>(parameters => parameters
            .Add(component => component.Title, "Pokémon Moon")
            .Add(component => component.SaveFile, save)
            .Add(component => component.SelectedBox, box)
            .Add(component => component.SelectedBoxSlot, slot));

        pane.FindAll(".trade-box-slots").Should().ContainSingle();
        pane.FindAll(".trade-summary").Should().BeEmpty();
    }
}
