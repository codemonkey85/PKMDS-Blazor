namespace Pkmds.Rcl.Components;

public partial class PokemonSlotComponent : IDisposable
{
    // Mirrors PKHeX's internal SaveFile.MaxPartyCount (private there, so we can't reuse it).
    private const int MaxPartyCount = 6;

    // Actual URLs distinguish games, forms, genders and styles, including shared Trade slots.
    private static readonly HashSet<string> HighResLoadedUrls = new(StringComparer.Ordinal);

    // Set only by the isolated, single-editor browser fixture.
    internal static Action? RenderObserved { get; set; }

    private bool highResLoaded;
    private bool isDragOverWithExternalFile;
    private string? highResUrl;
    private string? failedOverviewSpritePath;
    private string? failedOverviewItemPath;

    private bool disposed;
    private bool indicatorQueued;
    private LegalityStatus? legalityStatus;
    private (DateOnly Local, DateOnly Go) legalityDates;
    private (DateOnly Local, DateOnly Go) CurrentDates =>
        (AppState as ISlotLegalityHost)?.SlotLegality?.CurrentDates ?? SlotLegalityCache.CaptureDates(TimeProvider.System);

    [Parameter]
    [EditorRequired]
    public int SlotNumber { get; set; }

    [Parameter]
    [EditorRequired]
    public PKM? Pokemon { get; set; }

    [Parameter]
    [EditorRequired]
    public EventCallback OnSlotClick { get; set; }

    [Parameter]
    [EditorRequired]
    public Func<string>? GetClassFunction { get; set; }

    [Parameter]
    public bool IsPartySlot { get; set; }

    /// <summary>Uses lightweight still sprites and skips slot legality checks in the All Boxes overview.</summary>
    [Parameter]
    public bool IsBoxOverview { get; set; }

    [Inject]
    private IDragDropService DragDropService { get; set; } = null!;

    protected virtual int? BoxNumber => null;

    private string BundledSpriteVisibility => highResLoaded ? "display:none" : string.Empty;

    public void Dispose()
    {
        disposed = true;
        RefreshService.OnAppStateChanged -= RefreshSlot;
        RefreshService.OnSelectionChanged -= RefreshSelection;
        RefreshService.OnSpritesChanged -= RefreshSprite;
    }

    /// <summary>Clears the in-memory loaded state; browser image caches are unchanged.</summary>
    public static void ClearSpriteCache() => HighResLoadedUrls.Clear();

    /// <summary>Returns whether this exact image URL loaded successfully this session.</summary>
    public static bool IsHighResLoaded(string url) => HighResLoadedUrls.Contains(url);

    /// <summary>Records a successful load for this exact image URL.</summary>
    public static void MarkHighResLoaded(string url) => HighResLoadedUrls.Add(url);

    /// <summary>Removes stale success state when an image is unavailable.</summary>
    public static void MarkHighResFailed(string url) => HighResLoadedUrls.Remove(url);

    private async Task HandleClick() =>
        await OnSlotClick.InvokeAsync();

    private string GetClass() =>
        GetClassFunction?.Invoke() ?? string.Empty;

    protected override void OnInitialized()
    {
        RefreshService.OnAppStateChanged += RefreshSlot;
        RefreshService.OnSelectionChanged += RefreshSelection;
        RefreshService.OnSpritesChanged += RefreshSprite;
    }

    protected override void OnParametersSet()
    {
        ComputeLegalityValid();
        UpdateSpriteState();
    }

    // Updates sprite tracking state from current Pokemon + AppState.SpriteStyle.
    // Called from both OnParametersSet (parent-driven re-render) and RefreshSlot
    // (event-driven re-render) so the two paths stay in sync — particularly important
    // when the sprite style changes mid-session via the settings dialog.
    private void UpdateSpriteState()
    {
        var style = AppState.SpriteStyle;
        var url = IsBoxOverview && style == SpriteStyle.Game
            ? null
            : ImageHelper.GetPokemonHighResSpriteUrl(Pokemon, style,
                AppState.SaveFile?.Version ?? GameVersion.Any, HostService.IsEmbedded);
        if (url == highResUrl)
        {
            return;
        }

        highResUrl = url;
        highResLoaded = url is not null && IsHighResLoaded(url);
    }

    private string GetHiResSizeClass() => ImageHelper.GetPokemonHighResSpriteSizeClass(
        AppState.SpriteStyle, AppState.SaveFile?.Version ?? GameVersion.Any);

    private void OnHighResSpriteLoaded(string url)
    {
        if (url != highResUrl)
        {
            return;
        }

        highResLoaded = true;
        MarkHighResLoaded(url);
    }

    private void OnHighResSpriteError(string url)
    {
        if (url != highResUrl)
        {
            return;
        }

        highResLoaded = false;
        MarkHighResFailed(url);
    }

    // Grids materialize new PKM instances and callbacks on every parameter pass.
    // Compare visible values so a fresh instance or an invisible edit doesn't
    // rebuild MudPaper. Event handlers still read the latest parameters.
    private readonly record struct SlotView(
        string Selection, string Drag, bool Draggable, bool Overview, string Css,
        string? Sprite, string? HighRes, string? Size, bool Loaded,
        string? FailedSprite, string? FailedItem, string? Title, string? ItemTitle,
        string? Item, string? Status, LegalityStatus? Legality,
        (int Team, bool Locked)? Team, int? Party, bool Alpha, bool Egg, Shiny? Shine);

    private SlotView rendered;
    private bool hasRendered;

    private SlotView CaptureView()
    {
        var occupied = Pokemon is { Species: > 0 };
        var item = Pokemon is { Species: > 0, IsEgg: false, HeldItem: > 0 };
        return new(GetClass(), GetDragClass(), IsDraggable(), IsBoxOverview, ImageHelper.GetSpriteCssClass(Pokemon),
            occupied ? ImageHelper.GetPokemonSpriteFilename(Pokemon) : null, highResUrl,
            highResUrl is null ? null : GetHiResSizeClass(), highResLoaded, failedOverviewSpritePath, failedOverviewItemPath,
            occupied ? GetPokemonTitle() : null, item ? GetItemTitle() : null,
            item ? ImageHelper.GetItemSpriteFilename(Pokemon!.HeldItem, Pokemon.Context) : null,
            occupied ? GetStatusOverlaySpriteFileName() : null, GetLegalityStatus(),
            GetBattleTeamInfo(), GetLetsGoPartySlotNumber(), IsAlphaPokemon(), Pokemon?.IsEgg == true,
            Pokemon is { Species: > 0 } pkm && pkm.GetIsShinySafe() ? ShinyExtensions.GetType(pkm) : null);
    }

    protected override bool ShouldRender() => !hasRendered || rendered != CaptureView();

    private void RefreshSelection()
    {
        // Another slot may already have refreshed the shared cache after midnight.
        // Compare against the dates used for this indicator, even if its CSS is unchanged.
        var selectionChanged = rendered.Selection != GetClass();
        if (legalityStatus.HasValue && legalityDates != CurrentDates)
        {
            if (selectionChanged || AppState is not ISlotLegalityHost { SlotLegality: { } cache })
            {
                ComputeLegalityValid();
                StateHasChanged();
                return;
            }

            if (!indicatorQueued)
            {
                indicatorQueued = true;
                cache.QueueIndicator(() => RefreshIndicator(cache));
            }
        }

        if (selectionChanged)
        {
            StateHasChanged();
        }
    }

    private void RefreshIndicator(SlotLegalityCache cache)
    {
        indicatorQueued = false;
        if (disposed || (AppState as ISlotLegalityHost)?.SlotLegality != cache ||
            !legalityStatus.HasValue || legalityDates == CurrentDates)
        {
            return;
        }

        try
        {
            ComputeLegalityValid();
            StateHasChanged();
        }
        catch (Exception ex)
        {
            _ = DispatchExceptionAsync(ex);
        }
    }

    private void RefreshSprite()
    {
        UpdateSpriteState();
        StateHasChanged();
    }

    private void RefreshSlot()
    {
        ComputeLegalityValid();
        UpdateSpriteState();
        StateHasChanged();
    }

    private void ComputeLegalityValid()
    {
        if (IsBoxOverview || Pokemon is not { Species: > 0 } pokemon || AppState.IsHaXEnabled ||
            !(AppState.ShowLegalIndicator || AppState.ShowFishyIndicator || AppState.ShowIllegalIndicator))
        {
            legalityStatus = null;
            return;
        }

        legalityDates = CurrentDates;
        legalityStatus = AppService.GetSlotLegality(pokemon, BoxNumber, SlotNumber, IsPartySlot);
    }

    private string GetPokemonTitle() => Pokemon is { Species: > 0 }
        ? AppService.GetPokemonSpeciesName(Pokemon.Species) ?? "Unknown"
        : "Unknown";

    private string GetItemTitle() => Pokemon is { HeldItem: > 0 }
        ? AppService.GetItemComboItem(Pokemon.HeldItem).Text
        : "Unknown";

    private bool IsAlphaPokemon() => Pokemon switch
    {
        IAlpha alpha => alpha.IsAlpha,
        IAlphaReadOnly alphaReadOnly => alphaReadOnly.IsAlpha,
        _ => false
    };

    /// <returns>
    /// The tri-state legality status, or <see langword="null" /> when no Pokémon is in
    /// the slot, HaX mode is on, or the user has disabled the indicator for this status
    /// via settings.
    /// </returns>
    private LegalityStatus? GetLegalityStatus() =>
        legalityStatus switch
        {
            LegalityStatus.Legal when AppState.ShowLegalIndicator => LegalityStatus.Legal,
            LegalityStatus.Fishy when AppState.ShowFishyIndicator => LegalityStatus.Fishy,
            LegalityStatus.Illegal when AppState.ShowIllegalIndicator => LegalityStatus.Illegal,
            _ => null
        };

    private string? GetStatusOverlaySpriteFileName() =>
        ImageHelper.GetStatusOverlaySpriteFileName(Pokemon);

    private (int TeamNumber, bool IsLocked)? GetBattleTeamInfo()
    {
        // Battle team indicators only apply to box slots, not party slots
        if (IsPartySlot || BoxNumber is not { } box || Pokemon is not { Species: > 0 })
        {
            return null;
        }

        if (AppState.SaveFile is not { } sav)
        {
            return null;
        }

        var flags = sav.GetBoxSlotFlags(box, SlotNumber);
        var team = flags.IsBattleTeam();
        if (team < 0)
        {
            return null;
        }

        var isLocked = flags.HasFlag(StorageSlotSource.Locked);
        return (team + 1, isLocked); // Convert to 1-based for display
    }

    private int? GetLetsGoPartySlotNumber()
    {
        // Only show party slot indicators for Let's Go games in the BOX view
        // Don't show indicators in the party view itself
        if (AppState.SaveFile is not SAV7b saveFile || Pokemon is null || Pokemon.Species == 0 || IsPartySlot)
        {
            return null;
        }

        // Use PKHeX's GetBoxSlotFlags to determine if this box slot is a party member
        // In Let's Go, party members are stored in the box and GetBoxSlotFlags returns
        // the party slot index via the IsParty() method
        var flags = saveFile.GetBoxSlotFlags(0, SlotNumber); // Let's Go uses box 0
        var partySlot = flags.IsParty();

        if (partySlot >= 0)
        {
            return partySlot + 1; // Convert 0-based to 1-based for display
        }

        return null;
    }

    private bool IsDraggable()
    {
        // Don't allow dragging if no Pokémon
        if (Pokemon is not { Species: > 0 })
        {
            return false;
        }

        // Drag and drop is not supported for Let's Go games
        if (AppState.SaveFile is SAV7b)
        {
            return false;
        }

        // Don't allow dragging the last battle-ready Pokémon in the party
        // ReSharper disable once ConvertIfStatementToReturnStatement
        if (IsPartySlot && IsLastBattleReadyPokemon())
        {
            return false;
        }

        return true;
    }

    private void HandleDragStart(DragEventArgs e)
    {
        if (Pokemon is not { Species: > 0 })
        {
            return;
        }

        DragDropService.StartDrag(Pokemon, BoxNumber, SlotNumber, IsPartySlot);
        e.DataTransfer.EffectAllowed = "copyMove";
        Haptics.Tap();

        // Set drag-out data so the PKM file can be dragged to the OS desktop (Chrome/Edge only).
        // Uses IJSInProcessRuntime for a synchronous call — required because dataTransfer can only
        // be modified during the synchronous dragstart event handler.
        Pokemon.RefreshChecksum();
        var filename = AppService.GetCleanFileName(Pokemon);
        var partyData = new byte[Pokemon.SIZE_PARTY];
        Pokemon.WriteDecryptedDataParty(partyData);
        var base64 = Convert.ToBase64String(partyData);
        if (JSRuntime is IJSInProcessRuntime inProcessRuntime)
        {
            inProcessRuntime.InvokeVoid("setDragDownloadData", filename, base64);
        }
    }

    private void HandleDragEnd(DragEventArgs e) => DragDropService.ClearDrag();

    private bool IsLastBattleReadyPokemon()
    {
        if (!IsPartySlot || AppState.SaveFile is not { } saveFile)
        {
            return false;
        }

        var battleReadyCount = GetBattleReadyCount(saveFile);

        // This is the last battle-ready Pokémon if there's only 1 and this is it
        return battleReadyCount == 1 && Pokemon is { Species: > 0, IsEgg: false };
    }

    private static int GetBattleReadyCount(SaveFile saveFile)
    {
        // Clamp PartyCount to the canonical 6-slot maximum. SAV3.PartyCount reads a single
        // raw byte from the save block, and a corrupt or unusual GBA save can report > 6,
        // which would slice past the party buffer in GetPartySlotAtIndex and throw
        // ArgumentOutOfRangeException during render. Mirrors PKHeX's own SaveFile.PartyData
        // getter (issue #844).
        var partyCount = Math.Min(saveFile.PartyCount, MaxPartyCount);
        var count = 0;
        for (var i = 0; i < partyCount; i++)
        {
            // TryGetPartySlot tolerates LGPE (SAV7b) phantom slots that throw on read (issues #942–#948).
            var partyMon = saveFile.TryGetPartySlot(i);
            if (partyMon is { Species: > 0, IsEgg: false })
            {
                count++;
            }
        }

        return count;
    }

    private void HandleDragEnter(DragEventArgs e)
    {
        // Show visual feedback when an external file is dragged over the slot.
        // Internal drags never include "Files" in DataTransfer.Types, so this check
        // is authoritative — don't gate on DragDropService.IsDragging, because that
        // state can be stale after a drag-out-to-OS where `dragend` didn't fire.
        if (!e.DataTransfer.Types.Any(t => t.Equals("Files", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        isDragOverWithExternalFile = true;
        StateHasChanged();
    }

    private void HandleDragLeave(DragEventArgs e)
    {
        if (!isDragOverWithExternalFile)
        {
            return;
        }

        isDragOverWithExternalFile = false;
        StateHasChanged();
    }

    private async Task HandleDrop(DragEventArgs e)
    {
        isDragOverWithExternalFile = false;

        // Prefer external file drops over the internal-drag state. After a successful
        // drag-out-to-OS, Chrome's DownloadURL transfer doesn't always fire `dragend`
        // on the source slot (the drop is consumed by the OS), so DragDropService can
        // still report IsDragging when the user drags the resulting file back in. If
        // we see real files on this drop, treat it as an import and clear any stale
        // internal drag state so the next interaction starts clean.
        if (e.DataTransfer.Files.Length > 0)
        {
            DragDropService.ClearDrag();
            // Render now so the slot's external-drop highlight (driven by
            // isDragOverWithExternalFile above) clears before the potentially
            // long-running import; otherwise the next render only happens after
            // HandleFileDropAsync completes, leaving the highlight on during it.
            StateHasChanged();
            await HandleFileDropAsync(e.DataTransfer.Files);
            return;
        }

        if (!DragDropService.IsDragging)
        {
            return;
        }

        // Don't drop onto the same slot
        if (DragDropService.IsDragSourceParty == IsPartySlot &&
            DragDropService.DragSourceBoxNumber == BoxNumber &&
            DragDropService.DragSourceSlotNumber == SlotNumber)
        {
            DragDropService.ClearDrag();
            StateHasChanged();
            return;
        }

        // Drag and drop is not supported for Let's Go games
        if (AppState.SaveFile is SAV7b)
        {
            DragDropService.ClearDrag();
            StateHasChanged();
            return;
        }

        // Move the Pokémon
        AppService.MovePokemon(
            DragDropService.DragSourceBoxNumber,
            DragDropService.DragSourceSlotNumber,
            DragDropService.IsDragSourceParty,
            BoxNumber,
            SlotNumber,
            IsPartySlot
        );

        // Clear the selection so the editor panel closes after the move
        AppService.ClearSelection();

        DragDropService.ClearDrag();
        Haptics.Confirm();
        StateHasChanged();
    }

    private async Task HandleFileDropAsync(string[] fileNames)
    {
        if (AppState.SaveFile is not { } saveFile)
        {
            Snackbar.Add("No save file loaded. Please load a save file first.", Severity.Warning);
            return;
        }

        if (fileNames.Length == 0)
        {
            return;
        }

        // Multi-file drop: route through BulkImportDialog with the files preloaded.
        // The first file still lands in the dropped slot via the single-file path below
        // only when exactly one file is dropped.
        if (fileNames.Length > 1)
        {
            await HandleBulkFileDropAsync(fileNames);
            return;
        }

        var fileName = fileNames[0];

        try
        {
            AppState.ShowProgressIndicator = true;

            // Use JavaScript interop to read the file
            var fileDataBase64 = await JSRuntime.InvokeAsync<string>("readDroppedFile", 0);
            if (string.IsNullOrEmpty(fileDataBase64))
            {
                Snackbar.Add("Failed to read the dropped file.", Severity.Error);
                return;
            }

            var data = Convert.FromBase64String(fileDataBase64);

            // Try to parse as Pokemon file
            if (!FileUtil.TryGetPKM(data, out var pkm, Path.GetExtension(fileName), saveFile))
            {
                Snackbar.Add($"The file '{fileName}' is not a supported Pokémon file.", Severity.Error);
                return;
            }

            var pokemon = pkm.Clone();

            // Convert if needed
            if (pkm.GetType() != saveFile.PKMType)
            {
                pokemon = EntityConverter.ConvertToType(pkm, saveFile.PKMType, out var c);

                // In HaX mode, retry with AllowIncompatibleAll when the normal route fails.
                // This mirrors PKHeX WinForms HaX behaviour and handles cases such as a
                // species that exists only in a DLC region of the target game (e.g. Bibarel
                // dropping into a Violet save before the Teal Mask DLC is detected).
                if ((!c.IsSuccess || pokemon is null) && AppState.IsHaXEnabled)
                {
                    var previous = EntityConverter.AllowIncompatibleConversion;
                    EntityConverter.AllowIncompatibleConversion = EntityCompatibilitySetting.AllowIncompatibleAll;
                    try
                    {
                        pokemon = EntityConverter.ConvertToType(pkm, saveFile.PKMType, out c);
                    }
                    finally
                    {
                        EntityConverter.AllowIncompatibleConversion = previous;
                    }

                    if (c.IsSuccess && pokemon is not null)
                    {
                        Snackbar.Add(
                            $"Warning: {c.GetDisplayString(pkm, saveFile.PKMType)}",
                            Severity.Warning);
                    }
                }

                if (!c.IsSuccess || pokemon is null)
                {
                    Snackbar.Add($"Failed to convert Pokémon: {c.GetDisplayString(pkm, saveFile.PKMType)}",
                        Severity.Error);
                    return;
                }
            }

            saveFile.AdaptToSaveFile(pokemon);

            // Place the Pokemon in the dropped slot. Party is always a packed list in every
            // generation, and Gen 1/2 boxes are packed lists too — compact after the write so
            // dropping past the last filled slot collapses into the next free slot instead of
            // leaving a gap.
            if (IsPartySlot)
            {
                // TrySetPartySlot returns false for an LGPE (SAV7b) party slot whose pointer is the
                // SLOT_EMPTY sentinel — writing there throws in PKHeX and corrupts the in-memory
                // party count (issues #942–#948). Let's Go has no standalone party buffer, so an
                // empty party slot can't be written through the index API.
                if (saveFile.TrySetPartySlot(pokemon, SlotNumber))
                {
                    saveFile.CompactParty();
                    RefreshService.RefreshPartyState();
                }
                else
                {
                    Snackbar.Add(
                        "That party slot can't be edited for Let's Go saves. Use the box instead.",
                        Severity.Warning);
                }
            }
            else if (BoxNumber.HasValue)
            {
                saveFile.SetBoxSlotAtIndex(pokemon, BoxNumber.Value, SlotNumber);
                saveFile.CompactBoxIfGen12(BoxNumber.Value);
                RefreshService.RefreshBoxState();
            }
            else // LetsGo storage
            {
                saveFile.SetBoxSlotAtIndex(pokemon, SlotNumber);
                RefreshService.RefreshBoxState();
            }

            Snackbar.Add(
                $"Successfully imported {AppService.GetPokemonSpeciesName(pokemon.Species) ?? "Pokémon"} from {fileName}",
                Severity.Success);
            Haptics.Success();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"Error importing Pokémon: {ex.Message}", Severity.Error);
            // TODO: Add proper logging with ILogger when available
            await Console.Error.WriteLineAsync($"Error in HandleFileDropAsync: {ex}");
        }
        finally
        {
            AppState.ShowProgressIndicator = false;
        }
    }

    private async Task HandleBulkFileDropAsync(string[] fileNames)
    {
        try
        {
            AppState.ShowProgressIndicator = true;

            var preloaded = new List<(string FileName, byte[] Data)>(fileNames.Length);
            for (var i = 0; i < fileNames.Length; i++)
            {
                var base64 = await JSRuntime.InvokeAsync<string>("readDroppedFile", i);
                if (string.IsNullOrEmpty(base64))
                {
                    continue;
                }

                preloaded.Add((fileNames[i], Convert.FromBase64String(base64)));
            }

            if (preloaded.Count == 0)
            {
                Snackbar.Add("Failed to read the dropped files.", Severity.Error);
                return;
            }

            var parameters = new DialogParameters<BulkImportDialog>
            {
                { x => x.PreloadedFiles, preloaded },
                // Box slot drop → fill boxes first; party slot drop → fill party first.
                { x => x.FillBoxesFirst, !IsPartySlot }
            };
            var options = await DialogOptionsHelper.BuildAsync(MaxWidth.Small);

            var dialog = await DialogService.ShowAsync<BulkImportDialog>(
                "Bulk Import .pk* Files", parameters, options);
            await dialog.Result;
            RefreshService.RefreshBoxAndPartyState();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"Error importing Pokémon: {ex.Message}", Severity.Error);
            await Console.Error.WriteLineAsync($"Error in HandleBulkFileDropAsync: {ex}");
        }
        finally
        {
            AppState.ShowProgressIndicator = false;
        }
    }

    private string GetDragClass()
    {
        if (isDragOverWithExternalFile)
        {
            return "slot-file-drop";
        }

        if (!DragDropService.IsDragging)
        {
            return string.Empty;
        }

        // Check if this is the source slot
        if (DragDropService.IsDragSourceParty == IsPartySlot &&
            DragDropService.DragSourceBoxNumber == BoxNumber &&
            DragDropService.DragSourceSlotNumber == SlotNumber)
        {
            return "slot-dragging";
        }

        return string.Empty;
    }
}
