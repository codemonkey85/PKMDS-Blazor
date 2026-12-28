namespace Pkmds.Rcl.Components;

public partial class BoxGrid : RefreshAwareComponent
{
    protected override RefreshEvents SubscribeTo => RefreshEvents.AppState | RefreshEvents.BoxState;

    [Parameter]
    [EditorRequired]
    public int BoxNumber { get; set; }

    [Parameter]
    public bool IsBoxOverview { get; set; }

    [Parameter]
    public int? OverviewSelectedSlot { get; set; }

    [Parameter]
    public EventCallback<(int Box, int Slot)> OnOverviewSlotSelected { get; set; }

    internal static string GetLayoutClass(int slotCount) =>
        slotCount == 20
            ? "w-80 h-[400px] grid grid-cols-4 grid-rows-5 gap-1"
            : "grid grid-cols-6 gap-1 w-full aspect-[6/5] mx-auto";

    private Task HandleSlotClick(PKM? pokemon, int slotNumber) => IsBoxOverview
        ? OnOverviewSlotSelected.InvokeAsync((BoxNumber, slotNumber))
        : SetSelectedPokemon(pokemon, BoxNumber, slotNumber);

    private async Task SetSelectedPokemon(PKM? pokemon, int boxNumber, int slotNumber)
    {
        if (!await UnsavedChangesGuard.ConfirmAsync(
                AppService,
                DialogService,
                "This Pokémon has unsaved changes. Save them to the slot before switching to another?",
                snackbar: Snackbar))
        {
            return;
        }

        AppService.SetSelectedBoxPokemon(pokemon, boxNumber, slotNumber);
    }

    private string GetClass(int slotNumber) =>
        (IsBoxOverview
            ? OverviewSelectedSlot == slotNumber
            : AppState.SelectedBoxNumber == BoxNumber && AppState.SelectedBoxSlotNumber == slotNumber)
            ? Constants.SelectedSlotClass
            : string.Empty;
}
