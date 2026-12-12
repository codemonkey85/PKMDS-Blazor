using Pkmds.Rcl.Help;

namespace Pkmds.Rcl.Components.Layout;

public partial class MainLayout : IDisposable
{
    [StringSyntax(StringSyntaxAttribute.Uri)]
    private const string GitHubRepoLink = "https://github.com/codemonkey85/PKMDS-Blazor";

    private const string GitHubTooltip = "Source code on GitHub";

    private IBrowserFile? browserLoadSaveFile;
    private bool isDarkMode;
    private bool systemIsDarkMode;
    private bool settingsLoaded;
    private ThemeMode themeMode = ThemeMode.System;

    [Inject]
    private IBackupService BackupService { get; set; } = null!;

    [Inject]
    private ISettingsService SettingsService { get; set; } = null!;

    private bool IsUpdateAvailable { get; set; }
    private bool IsCheckingForUpdates { get; set; }

    public void Dispose()
    {
        RefreshService.OnAppStateChanged -= StateHasChanged;
        RefreshService.OnUpdateAvailable -= ShowUpdateMessage;
        RefreshService.OnSystemThemeChanged -= OnSystemPreferenceChanged;
        RefreshService.OnLoadSaveFileFromDrop -= HandleLoadSaveFileFromDrop;
    }

    protected override void OnInitialized()
    {
        RefreshService.OnAppStateChanged += StateHasChanged;
        RefreshService.OnUpdateAvailable += ShowUpdateMessage;
        RefreshService.OnSystemThemeChanged += OnSystemPreferenceChanged;
        RefreshService.OnLoadSaveFileFromDrop += HandleLoadSaveFileFromDrop;
    }

    private async void HandleLoadSaveFileFromDrop(IBrowserFile file)
    {
        // Bridge for files dropped onto the welcome empty state — bypass the picker
        // dialog and feed the IBrowserFile straight into the existing load pipeline.
        try
        {
            browserLoadSaveFile = file;
            await LoadSaveFile(file);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error handling dropped save file");
        }
    }

    private void ShowUpdateMessage()
    {
        // Both registration.update() and the SW lifecycle's own controllerchange/
        // statechange wiring can dispatch the 'updateAvailable' window event for
        // the same actual update, which would otherwise stack two identical
        // snackbars on top of each other. Guard so the "update available" toast
        // is only added once per session, and rely on the persistent snackbar
        // (or the menu item swap) to keep the affordance available.
        if (IsUpdateAvailable)
        {
            return;
        }

        IsUpdateAvailable = true;
        Snackbar.Add(
            "An update is available.",
            Severity.Info,
            options =>
            {
                options.RequireInteraction = true;
                options.Action = "Reload";
                options.ActionColor = Color.Inherit;
                options.OnClick = async _ => await ReloadApp();
            });
        StateHasChanged();
    }

    private async Task CheckForUpdates()
    {
        if (IsCheckingForUpdates)
        {
            return;
        }

        // The menu closes on click, so the four-way inline status used to be invisible
        // anyway. Show a persistent "checking" snackbar that's dismissed when the result
        // arrives, then a result snackbar — and let ShowUpdateMessage handle the
        // "update found" path via the service worker's 'updateAvailable' event.
        IsCheckingForUpdates = true;
        StateHasChanged();

        var checkingSnackbar = Snackbar.Add(
            "Checking for updates…",
            Severity.Info,
            options => options.RequireInteraction = true);

        try
        {
            var result = await JSRuntime.InvokeAsync<string>("checkForUpdates");

            switch (result)
            {
                case "none":
                    // Belt-and-braces against the JS-side race (see checkForUpdates in app.js):
                    // if the service worker's 'updateAvailable' event landed anyway — flipping
                    // IsUpdateAvailable via ShowUpdateMessage — don't contradict it by also
                    // claiming the app is up to date.
                    if (!IsUpdateAvailable)
                    {
                        Snackbar.Add("You're up to date.", Severity.Success);
                    }

                    break;
                case "error":
                case "no-sw":
                    Snackbar.Add("Update check failed — try reloading.", Severity.Error);
                    break;
                    // "found": JS already dispatched 'updateAvailable' → ShowUpdateMessage()
                    // shows the click-to-reload snackbar and flips IsUpdateAvailable.
            }
        }
        catch (Exception ex)
        {
            // If the JS bridge throws (missing/overridden checkForUpdates, transient WASM
            // interop failure), the "Checking…" snackbar would otherwise stay stuck because
            // its removal lives in finally. Surface a failure toast so the menu action has
            // a visible terminal state in every path.
            Logger.LogWarning(ex, "Update check failed");
            Snackbar.Add("Update check failed — try reloading.", Severity.Error);
        }
        finally
        {
            if (checkingSnackbar is not null)
            {
                Snackbar.Remove(checkingSnackbar);
            }

            IsCheckingForUpdates = false;
            StateHasChanged();
        }
    }

    private async Task ReloadApp() =>
        await JSRuntime.InvokeVoidAsync("applyUpdate");

    private bool ComputeIsDarkMode() => themeMode switch
    {
        ThemeMode.Dark => true,
        ThemeMode.Light => false,
        _ => systemIsDarkMode
    };

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        // Warn users who are running inside a known in-app browser (e.g. Google Search App,
        // Facebook) whose WebView typically blocks file downloads.
        // The JS call is wrapped defensively because in-app browsers / extensions sometimes
        // inject a non-function global with the same name, which would otherwise crash the
        // entire layout init (see issue #732).
        // In embedded host mode the warning is irrelevant — a host that has explicitly
        // embedded PKMDS is a known container, not the hostile in-app webviews this
        // detector targets.
        try
        {
            var isInAppBrowser = !HostService.IsEmbedded
                && await JSRuntime.InvokeAsync<bool>("pkmdsIsInAppBrowser");
            if (isInAppBrowser)
            {
                Snackbar.Add(
                    new MarkupString(
                        "You appear to be using an in-app browser, which may not support file exports. " +
                        "For the best experience, please open this app in <strong>Safari</strong> (iOS) or " +
                        "<strong>Chrome</strong> (Android)."),
                    Severity.Warning,
                    options => options.RequireInteraction = true);
            }
        }
        catch (JSException ex)
        {
            Logger.LogWarning(ex, "In-app browser detection failed");
        }

        // Load all persisted settings (theme, PKHaX, verbose logging, trainer defaults)
        await SettingsService.LoadAsync();

        themeMode = SettingsService.Settings.ThemeMode switch
        {
            "dark" => ThemeMode.Dark,
            "light" => ThemeMode.Light,
            _ => ThemeMode.System
        };
        settingsLoaded = true;
        isDarkMode = ComputeIsDarkMode();
        RefreshService.RefreshTheme(isDarkMode);
        RefreshService.Refresh();

        StateHasChanged();

        // Signal embedded-host readiness AFTER settings load and theme apply
        // so the host can call window.PKMDS.host.loadSave() without racing the
        // Blazor boot sequence. Without this, hosts would have to poll for
        // window.PKMDS.host existence before calling in. See #787.
        if (HostService.IsEmbedded)
        {
            try
            {
                // Pass null rather than `new { }` so Blazor's IJS marshaler doesn't
                // reflect over an anonymous type — keeps this site trim-safe under
                // TrimMode=full alongside the other PKMDS.host._sendMessage call sites.
                await JSRuntime.InvokeVoidAsync("PKMDS.host._sendMessage", "ready", null);
            }
            catch (JSException ex)
            {
                Logger.LogWarning(ex, "Failed to fire host ready signal");
            }
        }
    }

    private async void OnSystemPreferenceChanged(bool newValue)
    {
        try
        {
            systemIsDarkMode = newValue;

            // Until persisted settings have loaded, `themeMode` is still the default `System`,
            // so a transient OS-dark signal would incorrectly flip `isDarkMode` to true even when
            // the user's persisted preference is explicitly Light (or Dark). That intermediate
            // flip leaves MudMainContent stranded in dark mode on first load — see issue #755.
            // Gating here preserves the cached `systemIsDarkMode` for later use once settings
            // load and the user's real preference is known.
            if (!settingsLoaded)
            {
                return;
            }

            if (themeMode != ThemeMode.System)
            {
                return;
            }

            isDarkMode = newValue;
            RefreshService.RefreshTheme(isDarkMode);
            var themeStr = newValue
                ? "dark"
                : "light";

            // `OnSystemPreferenceChanged` is `async void` (required by MudThemeProvider's
            // WatchSystemDarkModeAsync callback), so any JSException thrown from the
            // setAppTheme call would otherwise be unobserved and could tear down rendering.
            try
            {
                await JSRuntime.InvokeVoidAsync("setAppTheme", themeStr, AppTheme.PwaThemeColor);
            }
            catch (JSException ex)
            {
                Logger.LogWarning(ex, "Failed to apply system theme change to DOM");
            }

            StateHasChanged();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error handling system theme change");
        }
    }

    private async Task OnThemeModeChanged(ThemeMode newMode)
    {
        themeMode = newMode;
        isDarkMode = ComputeIsDarkMode();
        RefreshService.RefreshTheme(isDarkMode);

        var themeStr = themeMode switch
        {
            ThemeMode.Light => "light",
            ThemeMode.Dark => "dark",
            _ => isDarkMode
                ? "dark"
                : "light"
        };
        await JSRuntime.InvokeVoidAsync("setAppTheme", themeStr, AppTheme.PwaThemeColor);

        // Persist the new theme through the settings service (keeps pkmds_theme in sync too)
        await SettingsService.SaveAsync(SettingsService.Settings with
        {
            ThemeMode = themeMode switch
            {
                ThemeMode.Light => "light",
                ThemeMode.Dark => "dark",
                _ => "system"
            }
        });

        StateHasChanged();
    }

#if DEBUG
    private static bool IsDebugBuild => true;

    private static void TriggerCrash() =>
        throw new InvalidOperationException("Manually triggered crash (DEBUG build only) to test the ErrorBoundary + crash-report dialog.");
#else
    private static bool IsDebugBuild => false;

    private static void TriggerCrash() { }
#endif

    private async Task ShowBugReportDialog()
    {
        var parameters = new DialogParameters { { nameof(BugReportDialog.HasSaveFile), AppState.SaveFile is not null }, { nameof(BugReportDialog.AppVersion), AppState.AppVersion ?? string.Empty } };
        var options = await DialogOptionsHelper.BuildAsync(MaxWidth.Small);
        var dialog = await DialogService.ShowAsync<BugReportDialog>("Send a Report", parameters, options);
        var result = await dialog.Result;
        if (result is { Data: BugReportResult submission })
        {
            Snackbar.Add(submission.ToSubmissionMarkup("Report submitted!"),
                submission.WarningMessage is null ? Severity.Success : Severity.Warning,
                opt => opt.RequireInteraction = true);
        }
    }

    private async Task ShowWorkflowHelpDialog()
    {
        var parameters = new DialogParameters<WorkflowHelpDialog>
        {
            { x => x.CanNavigate, (Func<HelpNavigationAction, bool>)CanOpenHelpDestination }
        };
        var options = await DialogOptionsHelper.BuildAsync(MaxWidth.Small);
        var dialog = await DialogService.ShowAsync<WorkflowHelpDialog>("PKMDS Help", parameters, options);
        if (await dialog.Result is not { Canceled: false, Data: HelpNavigationAction action })
        {
            return;
        }

        // The save/host may have changed since the guide was rendered.
        if (!CanOpenHelpDestination(action))
        {
            Snackbar.Add("This destination is no longer available.", Severity.Info);
            return;
        }

        await (action switch
        {
            HelpNavigationAction.OpenLoadSaveDialog => ShowLoadSaveFileDialog(),
            HelpNavigationAction.OpenBackupManager => ShowBackupManagerDialog(),
            HelpNavigationAction.OpenShowdownImport => ImportFromShowdown(),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        });
    }

    private bool CanOpenHelpDestination(HelpNavigationAction action) => action switch
    {
        HelpNavigationAction.OpenLoadSaveDialog or HelpNavigationAction.OpenBackupManager => !HostService.IsEmbedded,
        HelpNavigationAction.OpenShowdownImport => AppState.SaveFile is not null,
        _ => false
    };

    private async Task ShowAboutDialog()
    {
        var options = await DialogOptionsHelper.BuildAsync(MaxWidth.Small);
        await DialogService.ShowAsync<AboutDialog>("About PKMDS", options);
    }

    private async Task ShowSettingsDialog()
    {
        var parameters =
            new DialogParameters { { nameof(AppSettingsDialog.InitialSettings), SettingsService.Settings } };

        var options = await DialogOptionsHelper.BuildAsync(MaxWidth.Small);

        var dialog = await DialogService.ShowAsync<AppSettingsDialog>("Settings", parameters, options);
        var result = await dialog.Result;

        if (result is { Data: AppSettings updated })
        {
            await SettingsService.SaveAsync(updated);
            RefreshService.Refresh();

            // Re-apply theme from the updated settings
            themeMode = updated.ThemeMode switch
            {
                "light" => ThemeMode.Light,
                "dark" => ThemeMode.Dark,
                _ => ThemeMode.System
            };
            isDarkMode = ComputeIsDarkMode();
            RefreshService.RefreshTheme(isDarkMode);

            var themeStr = isDarkMode
                ? "dark"
                : "light";
            await JSRuntime.InvokeVoidAsync("setAppTheme", themeStr, AppTheme.PwaThemeColor);

            StateHasChanged();
        }
    }

    private async Task ShowSaveFileInfoDialog()
    {
        var parameters = new DialogParameters { { nameof(SaveFileInfoDialog.SaveFile), AppState.SaveFile } };
        var options = await DialogOptionsHelper.BuildAsync(MaxWidth.Small);
        await DialogService.ShowAsync<SaveFileInfoDialog>("Save File Info", parameters, options);
    }

    private async Task ShowSaveFileRepairDialog()
    {
        var parameters = new DialogParameters { { nameof(SaveFileRepairDialog.SaveFile), AppState.SaveFile } };
        var options = await DialogOptionsHelper.BuildAsync(MaxWidth.Small);
        await DialogService.ShowAsync<SaveFileRepairDialog>("Repair Save File", parameters, options);
    }

    private async Task ExportPartyAsShowdown()
    {
        var options = await DialogOptionsHelper.BuildAsync(MaxWidth.Small);
        await DialogService.ShowAsync<ShowdownExportDialog>("Showdown Export", options);
    }

    private async Task ExportToPokePaste()
    {
        var options = await DialogOptionsHelper.BuildAsync(MaxWidth.Medium);
        await DialogService.ShowAsync<PokePasteExportDialog>(
            "Export to PokePaste",
            new DialogParameters<PokePasteExportDialog>(),
            options);
    }

    private async Task ImportFromShowdown()
    {
        var options = await DialogOptionsHelper.BuildAsync(MaxWidth.Medium);
        await DialogService.ShowAsync<ShowdownImportDialog>(
            "Import from Showdown / PokePaste",
            new DialogParameters<ShowdownImportDialog>(),
            options);
    }

    private async Task ShowBackupManagerDialog()
    {
        var parameters = new DialogParameters
        {
            { nameof(BackupManagerDialog.SaveFile), AppState.SaveFile },
            { nameof(BackupManagerDialog.FileName), AppState.SaveFileName },
            { nameof(BackupManagerDialog.ArchiveContext), AppState.SaveArchiveContext }
        };
        var options = await DialogOptionsHelper.BuildAsync(MaxWidth.Medium);
        var dialog = await DialogService.ShowAsync<BackupManagerDialog>("Backup Manager", parameters, options);
        var result = await dialog.Result;

        if (result is { Data: BackupRestoreResult restore })
        {
            await RestoreFromBackup(restore);
        }
        else if (result is { Data: BackupExportResult export })
        {
            var fileName = string.IsNullOrWhiteSpace(export.Entry.FileName)
                ? "save.sav"
                : export.Entry.FileName;
            var ext = Path.GetExtension(fileName);
            if (string.IsNullOrEmpty(ext))
            {
                ext = ".sav";
            }

            await WriteFile(export.SaveBytes, fileName, ext, "Save File");
        }
    }

    private async Task RestoreFromBackup(BackupRestoreResult restore)
    {
        AppService.ClearSelection();
        ParseSettings.ClearActiveTrainer();
        AppState.SaveFile = null;
        AppState.ShowProgressIndicator = true;

        // See LoadSaveFile for the rationale: broadcast the state change so the skeleton's
        // host re-renders, then yield via Task.Delay(1) so the browser paints before parse work.
        RefreshService.Refresh();
        await Task.Delay(1);

        try
        {
            var data = restore.SaveBytes;
            var originalData = data.ToArray();
            var fileName = restore.Entry.FileName;

            if (SaveFileLoader.TryLoad(data, fileName, out var saveFile, out var archiveContext))
            {
                if (!await SaveVersionResolver.ResolveAmbiguousVersionAsync(saveFile, DialogService))
                {
                    AppState.ShowProgressIndicator = false;
                    return;
                }

                if (!saveFile.IsSupportedForEditing(out var unsupportedReason))
                {
                    Logger.LogWarning("Backup save file rejected (unsupported format/ROM hack): {FileName}", fileName);
                    await DialogService.ShowMessageBoxAsync("Unsupported save file", unsupportedReason);
                    AppState.ShowProgressIndicator = false;
                    return;
                }

                AppState.OriginalSaveFileBytes = originalData;
                AppState.SaveArchiveContext = archiveContext;
                FinishLoadingSaveFile(saveFile, fileName);
            }
            else
            {
                Logger.LogError("Failed to restore backup: invalid save data");
                await DialogService.ShowMessageBoxAsync("Error", "Failed to restore backup — the save data could not be parsed.");
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error restoring backup");
            await DialogService.ShowMessageBoxAsync("Error", $"Failed to restore backup: {ex.Message}");
        }

        AppState.ShowProgressIndicator = false;
        if (AppState.SaveFile is not null)
        {
            RefreshService.RefreshBoxAndPartyState();
            Snackbar.Add("Backup restored.", Severity.Success);
        }
    }

    private async Task ShowLoadSaveFileDialog()
    {
        const string message = "Choose a save file";
        const string manicEmuHint =
            "Tip: If you're using Manic EMU, upload the .3ds.sav or .3ds.save export directly " +
            "for seamless round-trip import support.";

        var dialogParameters = new DialogParameters { { nameof(FileUploadDialog.Message), message }, { nameof(FileUploadDialog.HintText), manicEmuHint } };
        var options = await DialogOptionsHelper.BuildAsync(MaxWidth.Small, backdropClick: false);

        var dialog = await DialogService.ShowAsync<FileUploadDialog>("Load Save File",
            dialogParameters,
            options);

        var result = await dialog.Result;
        if (result is { Data: IBrowserFile selectedFile })
        {
            browserLoadSaveFile = selectedFile;
            await LoadSaveFile(selectedFile);
        }
    }

    private async Task LoadSaveFile(IBrowserFile selectedFile)
    {
        if (browserLoadSaveFile is null)
        {
            Logger.LogWarning("Attempted to load save file but no file was selected");
            await DialogService.ShowMessageBoxAsync("No file selected", "Please select a file to load.");
            return;
        }

        if (selectedFile.Size == 0)
        {
            Logger.LogWarning("Attempted to load empty save file: {FileName}", selectedFile.Name);
            await DialogService.ShowMessageBoxAsync("Error", "The selected file is empty.");
            return;
        }

        var fileExtension = Path.GetExtension(selectedFile.Name);
        if (fileExtension.Equals(".state", StringComparison.OrdinalIgnoreCase) ||
            fileExtension.Equals(".savestate", StringComparison.OrdinalIgnoreCase))
        {
            Logger.LogWarning("User attempted to load a save state: {FileName}", selectedFile.Name);
            await DialogService.ShowMessageBoxAsync("Wrong file type",
                "This looks like an emulator save state, not a save file. " +
                "Save states are internal emulator snapshots and cannot be edited here. " +
                "Please export the actual save file from your emulator instead (usually a .sav or .dsv file).");
            return;
        }

        Logger.LogInformation("Loading save file: {FileName}", selectedFile.Name);

        // Read the file bytes BEFORE flipping ShowProgressIndicator/Refresh. The dropped
        // IBrowserFile is owned by the welcome state's <InputFile> via Blazor's JS-side
        // _blazorFilesById map; once Refresh() unmounts the welcome state (because
        // ShowProgressIndicator hides it in Home.razor), that map entry disappears and any
        // subsequent OpenReadStream throws "Cannot read properties of null (reading
        // '_blazorFilesById')". Capturing the bytes first lets us tear the welcome state
        // down safely and keep the skeleton-paint behaviour for the actual parse work.
        byte[] data;
        try
        {
            await using var fileStream = browserLoadSaveFile.OpenReadStream(Constants.MaxFileSize);
            using var memoryStream = new MemoryStream();
            await fileStream.CopyToAsync(memoryStream);
            data = memoryStream.ToArray();
            Logger.LogDebug("Read {ByteCount} bytes from save file", data.Length);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error reading save file: {FileName}", selectedFile.Name);
            await DialogService.ShowMessageBoxAsync("Error", $"{ex.Message}{Environme…6466 tokens truncated…xSlot():
                    Logger.LogWarning("No available box slots");
                    Snackbar.Add("No empty box slots available. Free up a slot and try again.", Severity.Warning);
                    return false;
            }
        }
        else if (!AppService.TrySelectFirstEmptyBoxSlot())
        {
            Logger.LogWarning("No available box slots");
            Snackbar.Add("No empty box slots available. Free up a slot and try again.", Severity.Warning);
            return false;
        }

        return true;
    }

    private async Task ExportSelectedPokemon()
    {
        if (AppService.EditFormPokemon is null)
        {
            Logger.LogWarning("Attempted to export Pokémon but no Pokémon is selected");
            return;
        }

        var pkm = AppService.EditFormPokemon;
        Logger.LogInformation("Exporting Pokémon: {Species}", pkm.Species);

        AppState.ShowProgressIndicator = true;

        pkm.RefreshChecksum();
        var cleanFileName = AppService.GetCleanFileName(pkm);
        var data = GetPokemonFileData(pkm);
        Logger.LogDebug("Exporting Pokémon as: {FileName}, Size: {Size} bytes", cleanFileName, data.Length);

        await WriteFile(data, cleanFileName, $".{pkm.Extension}", "Pokémon File");
        Logger.LogInformation("Pokémon exported successfully");

        AppState.ShowProgressIndicator = false;
    }

    private static byte[] GetPokemonFileData(PKM? pokemon)
    {
        if (pokemon is null)
        {
            return [];
        }

        var data = new byte[pokemon.SIZE_PARTY];
        pokemon.WriteDecryptedDataParty(data);
        return data;
    }

    private async Task WriteFile(byte[] data, string fileName, string fileTypeExtension, string fileTypeDescription,
        string mimeType = "application/x-pokemon-savedata")
    {
        Logger.LogDebug("Writing file: {FileName}, Size: {Size} bytes, MIME: {Mime}", fileName, data.Length, mimeType);

        try
        {
            if (!await JSRuntime.InvokeAsync<bool>("pkmdsSupportsSaveFilePicker"))
            {
                Logger.LogDebug("File System Access API not supported, using download fallback");
                await WriteFileOldWay(data, fileName, fileTypeExtension, mimeType);
                return;
            }

            await JSRuntime.InvokeVoidAsync(
                "showFilePickerAndWrite",
                fileName,
                data,
                fileTypeExtension,
                fileTypeDescription,
                mimeType);
            Logger.LogDebug("File export completed");
        }
        catch (JSException ex) when (ex.Message.Contains("AbortError", StringComparison.OrdinalIgnoreCase) ||
                                     ex.Message.Contains("aborted a request", StringComparison.OrdinalIgnoreCase))
        {
            // User dismissed the file picker — not an error.
            Logger.LogDebug("File save cancelled by user: {FileName}", fileName);
        }
        catch (JSException ex)
        {
            Logger.LogError(ex, "Error exporting file: {FileName}", fileName);
            Snackbar.Add($"Export failed. Browser detail: {GetExportErrorDetail(ex.Message)}", Severity.Error);
        }
    }

    internal static string GetExportErrorDetail(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "Unknown browser error.";
        }

        var compact = string.Join(' ', message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        const int maxLength = 180;
        return compact.Length <= maxLength
            ? compact
            : $"{compact[..maxLength]}…";
    }

    private async Task WriteFileOldWay(byte[] data, string fileName, string fileTypeExtension, string mimeType)
    {
        var finalName = EnsureExtension(fileName, fileTypeExtension);

        // Delegate to downloadBlob (single interop hop). It routes iOS through a user-tap
        // download (WebKit ignores script-triggered downloads outside a user gesture) and
        // uses a Blob URL on other platforms. This replaces the old eval + data-URI +
        // detached-anchor approach, which iOS Safari silently dropped and which relied on
        // unsafe-eval.
        await JSRuntime.InvokeVoidAsync("downloadBlob", finalName, data, mimeType);
    }

    private enum ThemeMode
    {
        Light,
        System,
        Dark
    }
}
