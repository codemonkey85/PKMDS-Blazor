namespace Pkmds.Tests;

public class BoxOverviewTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OverviewOnlyChangesEditorSelectionWhenOpenedExplicitly(bool openInEditor)
    {
        var save = new SAV7USUM { Version = GameVersion.US };
        save.SetBoxSlotAtIndex(new PK7 { Species = (ushort)Species.Pikachu }, 0, 0, EntityImportSettings.None);
        save.SetBoxSlotAtIndex(new PK7 { Species = (ushort)Species.Decidueye }, 1, 0, EntityImportSettings.None);
        var state = new TestAppState { IsHaXEnabled = true, SaveFile = save };
        var refresh = new TestRefreshService();
        var service = new AppService(state, refresh, new LegalizationService(state));
        service.SetSelectedBoxPokemon(save.GetBoxSlotAtIndex(0, 0), 0, 0);
        var initialRefreshes = refresh.RefreshCount;
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        var provider = ctx.Render<MudDialogProvider>();
        var dialogs = ctx.Services.GetRequiredService<IDialogService>();
        await provider.InvokeAsync(() => dialogs.ShowAsync<BoxListDialog>("All Boxes"));
        var overview = provider.FindComponent<BoxListDialog>();
        await overview.InvokeAsync(() => overview.Instance.SetVisibleBoxes([0, 1]));

        var action = overview.FindComponents<MudButton>().Single(button => button.Markup.Contains("Open in Editor"));
        action.Find("button").HasAttribute("disabled").Should().BeTrue();
        overview.FindAll("[data-box-index='1'] .square-slot")[0].Click();
        overview.Find("[data-box-index='1'] .slot-selected").GetAttribute("title").Should().Be("Decidueye");
        action.Find("button").HasAttribute("disabled").Should().BeFalse();
        overview.FindAll("[data-box-index='1'] .square-slot")[1].Click();
        action.Find("button").HasAttribute("disabled").Should().BeTrue();
        overview.FindAll("[data-box-index='1'] .square-slot")[0].Click();

        await overview.InvokeAsync(() => overview.Instance.SetVisibleBoxes([0]));
        await overview.InvokeAsync(() => overview.Instance.SetVisibleBoxes([1]));
        overview.FindAll("[data-box-index='1'] .slot-selected").Should().ContainSingle();
        service.EditFormPokemon!.Species.Should().Be((ushort)Species.Pikachu);
        state.SelectedBoxNumber.Should().Be(0);
        refresh.RefreshCount.Should().Be(initialRefreshes);

        if (openInEditor)
        {
            action.Find("button").Click();
            service.EditFormPokemon!.Species.Should().Be((ushort)Species.Decidueye);
            state.SelectedBoxNumber.Should().Be(1);
            state.SelectedBoxSlotNumber.Should().Be(0);
            refresh.RefreshCount.Should().Be(initialRefreshes + 1);
        }
        else
        {
            overview.FindComponents<MudButton>().Single(button => button.Markup.Contains("Close")).Find("button").Click();
            service.EditFormPokemon!.Species.Should().Be((ushort)Species.Pikachu);
            refresh.RefreshCount.Should().Be(initialRefreshes);
        }

        provider.FindComponents<BoxListDialog>().Should().BeEmpty();
    }

    [Fact]
    public async Task SavingEditsAndCompactingABoxRequiresReselectingTheTarget()
    {
        var save = new SAV2(version: GameVersion.SI);
        save.SetBoxSlotAtIndex(new PK2 { Species = (ushort)Species.Pikachu }, 0, 0, EntityImportSettings.None);
        save.SetBoxSlotAtIndex(new PK2 { Species = (ushort)Species.Chikorita }, 0, 2, EntityImportSettings.None);
        save.SetBoxSlotAtIndex(new PK2 { Species = (ushort)Species.Totodile }, 0, 3, EntityImportSettings.None);
        var state = new TestAppState { IsHaXEnabled = true, SaveFile = save };
        var refresh = new TestRefreshService { NotifyBoxStateChanges = true };
        var service = new AppService(state, refresh, new LegalizationService(state));
        service.SetSelectedBoxPokemon(save.GetBoxSlotAtIndex(0, 0), 0, 0);
        service.EditFormPokemon!.HeldItem = 1;
        service.EditFormHasUnsavedChanges().Should().BeTrue();

        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        var provider = ctx.Render<MudDialogProvider>();
        var dialogs = ctx.Services.GetRequiredService<IDialogService>();
        await provider.InvokeAsync(() => dialogs.ShowAsync<BoxListDialog>("All Boxes"));
        var overview = provider.FindComponent<BoxListDialog>();
        await overview.InvokeAsync(() => overview.Instance.SetVisibleBoxes([0]));
        overview.FindAll("[data-box-index='0'] .square-slot")[2].Click();
        var action = overview.FindComponents<MudButton>().Single(button => button.Markup.Contains("Open in Editor"));

        var opening = action.Find("button").ClickAsync(new MouseEventArgs());
        provider.WaitForElement(".mud-message-box__yes-button").Click();
        await opening;

        save.GetBoxSlotAtIndex(0, 0).HeldItem.Should().Be(1);
        save.GetBoxSlotAtIndex(0, 1).Species.Should().Be((ushort)Species.Chikorita);
        save.GetBoxSlotAtIndex(0, 2).Species.Should().Be((ushort)Species.Totodile);
        service.EditFormPokemon!.Species.Should().Be((ushort)Species.Pikachu);
        state.SelectedBoxSlotNumber.Should().Be(0);
        provider.FindComponents<BoxListDialog>().Should().ContainSingle();
        action.Find("button").HasAttribute("disabled").Should().BeTrue();

        overview.FindAll("[data-box-index='0'] .square-slot")[1].Click();
        action.Find("button").Click();
        service.EditFormPokemon!.Species.Should().Be((ushort)Species.Chikorita);
        state.SelectedBoxSlotNumber.Should().Be(1);
        provider.FindComponents<BoxListDialog>().Should().BeEmpty();
    }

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

        overview.FindAll("img.pkm-sprite").Should().ContainSingle();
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
