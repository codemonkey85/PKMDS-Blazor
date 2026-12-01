namespace Pkmds.Rcl.Components.Dialogs;

public partial class BoxListDialog : RefreshAwareComponent, IAsyncDisposable
{
    private HashSet<int> visibleBoxes = [];
    private (SaveFile Save, int Box, int Slot)? selection;
    private ElementReference boxList;
    private DotNetObjectReference<BoxListDialog>? callback;
    private IJSObjectReference? module;
    private IJSObjectReference? observer;
    private Task? observation;
    private int observedBoxCount;
    private bool disposed;

    [CascadingParameter]
    private IMudDialogInstance? MudDialog { get; set; }

    [Inject]
    private ILogger<BoxListDialog> Logger { get; set; } = null!;

    protected override RefreshEvents SubscribeTo => RefreshEvents.AppState | RefreshEvents.BoxState;

    protected override void OnInitialized()
    {
        // A move or swap may put a different Pokémon in the selected slot.
        RefreshService.OnBoxStateChanged += ClearSelection;
        base.OnInitialized();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            RefreshService.OnBoxStateChanged -= ClearSelection;
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        var boxCount = AppState.SaveFile?.BoxCount ?? 0;
        if (disposed || observedBoxCount == boxCount || observation is { IsCompleted: false })
        {
            return;
        }

        observedBoxCount = boxCount;
        await (observation = ObserveBoxesAsync(boxCount));
    }

    private async Task ObserveBoxesAsync(int boxCount)
    {
        try
        {
            await StopObservingAsync();
            if (disposed || boxCount == 0)
            {
                return;
            }

            module ??= await JSRuntime.InvokeAsync<IJSObjectReference>("import", "./_content/Pkmds.Rcl/js/boxOverview.js");
            if (disposed || module is null)
            {
                return;
            }

            callback ??= DotNetObjectReference.Create(this);
            observer = await module.InvokeAsync<IJSObjectReference>("observe", boxList, callback);
        }
        catch (JSException exception) when (!disposed)
        {
            // Keep storage accessible if the browser couldn't start the observer.
            Logger.LogWarning(exception, "Could not virtualize All Boxes");
            await SetVisibleBoxes(Enumerable.Range(0, boxCount).ToArray());
        }
    }

    [JSInvokable]
    public Task SetVisibleBoxes(int[] indexes) => InvokeAsync(() =>
    {
        var boxCount = AppState.SaveFile?.BoxCount ?? 0;
        if (disposed || visibleBoxes.SetEquals(indexes))
        {
            return;
        }

        visibleBoxes = indexes.Where(index => (uint)index < (uint)boxCount).ToHashSet();
        StateHasChanged();
    });

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        Dispose();
        try
        {
            if (observation is not null)
            {
                await observation;
            }

            await StopObservingAsync();
            if (module is not null)
            {
                await module.DisposeAsync();
            }
        }
        catch (JSDisconnectedException)
        {
            // Browser has already disposed the observer.
        }
        finally
        {
            callback?.Dispose();
        }
    }

    private async ValueTask StopObservingAsync()
    {
        if (observer is not null)
        {
            await observer.InvokeVoidAsync("dispose");
            await observer.DisposeAsync();
            observer = null;
        }
    }

    private void SwapWithNext(int boxIndex, int boxCount)
    {
        var nextBox = (boxIndex + 1) % boxCount;
        if (!AppService.SwapBoxes(boxIndex, nextBox))
        {
            Snackbar.Add("Locked or team slots prevent swapping these boxes.", Severity.Warning);
        }
    }

    private void SelectSlot((int Box, int Slot) slot) => selection = AppState.SaveFile is { } save
        ? (save, slot.Box, slot.Slot)
        : null;

    private void ClearSelection() => selection = null;

    private PKM? GetSelectedPokemon((SaveFile Save, int Box, int Slot)? selected) =>
        selected is { } slot && ReferenceEquals(slot.Save, AppState.SaveFile)
                             && (uint)slot.Box < (uint)slot.Save.BoxCount
                             && (uint)slot.Slot < (uint)slot.Save.BoxSlotCount
            ? slot.Save.GetBoxSlotAtIndex(slot.Box, slot.Slot)
            : null;

    private async Task OpenInEditorAsync()
    {
        if (selection is not { } selected || GetSelectedPokemon(selected) is not { Species: > 0 } ||
            !await UnsavedChangesGuard.ConfirmAsync(AppService, DialogService,
                "This Pokémon has unsaved changes. Save them to the slot before switching to another?",
                snackbar: Snackbar))
        {
            return;
        }

        // Saving can compact a Gen I/II box and move another Pokémon into the old slot.
        if (selection != selected ||
            GetSelectedPokemon(selected) is not { Species: > 0 } pokemon)
        {
            Snackbar.Add("The box contents changed. Select a Pokémon again to open it in the editor.", Severity.Info);
            return;
        }

        Close();
        RefreshService.RequestJumpToPartyBox();
        AppService.SetSelectedBoxPokemon(pokemon, selected.Box, selected.Slot);
    }

    private void Close() => MudDialog?.Close();
}
