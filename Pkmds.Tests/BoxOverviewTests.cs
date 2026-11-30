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
    public async Task OverviewSkipsLegalityAnalysisButSingleBoxStillChecks()
    {
        var save = new SAV7USUM { Version = GameVersion.US };
        save.SetBoxSlotAtIndex(new PK7 { Species = (ushort)Species.Pikachu }, 0, 0, EntityImportSettings.None);
        var state = new TestAppState { SaveFile = save };
        var refresh = new TestRefreshService();
        var service = new CountingAppService(state, refresh);
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        var provider = ctx.Render<MudDialogProvider>();
        var dialogs = ctx.Services.GetRequiredService<IDialogService>();
        await provider.InvokeAsync(() => dialogs.ShowAsync<BoxListDialog>("All Boxes"));
        var overview = provider.FindComponent<BoxListDialog>();
        await overview.InvokeAsync(() => overview.Instance.SetVisibleBoxes([0]));

        overview.FindAll("object.pkm-sprite").Should().ContainSingle();
        overview.FindAll(".legality-indicator-icon").Should().BeEmpty();
        service.LegalityAnalysisCalls.Should().Be(0);

        var singleBox = ctx.Render<BoxGrid>(p => p.Add(grid => grid.BoxNumber, 0));
        singleBox.FindAll(".legality-indicator-icon").Should().ContainSingle();
        service.LegalityAnalysisCalls.Should().Be(1);
    }

    private sealed class CountingAppService(IAppState state, IRefreshService refresh)
        : AppService(state, refresh, new LegalizationService(state)), IAppService
    {
        public int LegalityAnalysisCalls { get; private set; }

        LegalityAnalysis IAppService.GetLegalityAnalysis(PKM pkm, bool isParty)
        {
            LegalityAnalysisCalls++;
            return GetLegalityAnalysis(pkm, isParty);
        }
    }
}
