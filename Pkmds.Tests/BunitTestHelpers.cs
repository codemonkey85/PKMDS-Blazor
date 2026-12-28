using KristofferStrube.Blazor.FileSystem;
using KristofferStrube.Blazor.FileSystemAccess;
using MudBlazor.Services;
using Serilog.Events;

namespace Pkmds.Tests;

/// <summary>
/// Shared helper infrastructure for bUnit component tests.
/// All helpers follow the same TestAppState / TestRefreshService inner-class pattern as AppServiceTests.
/// </summary>
internal static class BunitTestHelpers
{
    private const string TestFilesPath = "../../../TestFiles";

    /// <summary>
    /// Loads a save file and constructs the matching service instances.
    /// </summary>
    internal static (SaveFile SaveFile, TestAppState AppState, TestRefreshService RefreshService, AppService AppService)
        LoadSave(string saveFileName, string? logicalName = null)
    {
        var data = File.ReadAllBytes(Path.Combine(TestFilesPath, saveFileName));
        // PKHeX's memory overload can return a raw save without recording its
        // filename. Use the browser loader for cases that depend on metadata.
        var loaded = logicalName is null
            ? SaveUtil.TryGetSaveFile(data, out var saveFile, saveFileName)
            : SaveFileLoader.TryLoad(data, logicalName, out saveFile, out _);
        loaded.Should().BeTrue($"'{saveFileName}' must load successfully");
        ParseSettings.InitFromSaveFileData(saveFile!);
        var appState = new TestAppState { SaveFile = saveFile };
        var refreshService = new TestRefreshService();
        var appService = new AppService(appState, refreshService, new LegalizationService(appState));
        return (saveFile!, appState, refreshService, appService);
    }

    /// <summary>
    /// Creates a <see cref="BunitContext" /> with all services required by components in Pkmds.Rcl.
    /// </summary>
    internal static BunitContext CreateBunitContext(
        IAppState appState,
        IRefreshService refreshService,
        IAppService appService)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.SetupModule("./_content/Pkmds.Rcl/js/browseAutocomplete.js")
            .SetupModule("watch", _ => true);
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton(appState);
        ctx.Services.AddSingleton(refreshService);
        ctx.Services.AddSingleton(appService);
        ctx.Services.AddSingleton<IHostService, HostService>();
        ctx.Services.AddSingleton<ILegalizationService>(new LegalizationService(appState));
        ctx.Services.AddSingleton<ILegalityFixService, LegalityFixService>();
        ctx.Services.AddSingleton<IHapticService, HapticService>();
        ctx.Services.AddSingleton<IDragDropService>(new NullDragDropService());
        ctx.Services.AddSingleton<IFileSystemAccessService>(new NullFileSystemAccessService());
        ctx.Services.AddSingleton<ILoggingService>(new NullLoggingService());
        ctx.Services.AddSingleton<IDescriptionService>(new NullDescriptionService());
        // DialogOptionsHelper is @inject'd in Pkmds.Rcl/_Imports.razor so every
        // component under test resolves it at render time.
        ctx.Services.AddSingleton<IDialogOptionsHelper, DialogOptionsHelper>();
        return ctx;
    }
}

// ── Stub implementations ──────────────────────────────────────────────────────

internal class TestAppState : IAppState, ISlotLegalityHost
{
    public string CurrentLanguage { get; set; } = "en";
    public int CurrentLanguageId => 2;
    public SlotLegalityCache? SlotLegality { get; private set; }
    public SaveFile? SaveFile
    {
        get;
        set
        {
            field = value;
            SlotLegality = value is null ? null : new(value);
        }
    }
    public BoxEdit? BoxEdit => null;
    public PKM? CopiedPokemon { get; set; }
    public int? SelectedBoxNumber { get; set; }
    public int? SelectedBoxSlotNumber { get; set; }
    public int? SelectedPartySlotNumber { get; set; }
    public bool ShowProgressIndicator { get; set; }
    public string AppVersion => "Test";
    public DateTime? AppBuildDate => null;
    public int? PinnedBoxNumber { get; set; }
    public string? SaveFileName { get; set; }
    public SaveArchiveContext? SaveArchiveContext { get; set; }
    public byte[]? OriginalSaveFileBytes { get; set; }
    public bool SelectedSlotsAreValid => true;
    public bool IsHaXEnabled { get; set; }
    public SpriteStyle SpriteStyle { get; set; }
    public bool ShowLegalIndicator { get; set; } = true;
    public bool ShowFishyIndicator { get; set; } = true;
    public bool ShowIllegalIndicator { get; set; } = true;
    public SaveFile? SaveFileB { get; set; }
    public string? SaveFileNameB { get; set; }
    public bool HasUnsavedChangesB { get; set; }
    public BoxEdit? BoxEditB => null;
    public int? SelectedBoxNumberB { get; set; }
    public int? SelectedBoxSlotNumberB { get; set; }
    public int? SelectedPartySlotNumberB { get; set; }
    public bool HapticsEnabled { get; set; }
}

internal class TestRefreshService : IRefreshService
{
    public int RefreshCount { get; private set; }
    public bool NotifyBoxStateChanges { get; init; }

    public void Refresh() => RefreshCount++;
    public void RefreshBoxState()
    {
        if (NotifyBoxStateChanges)
        {
            OnBoxStateChanged?.Invoke();
        }
    }

    public void RefreshPartyState() { }
    public void RefreshBoxAndPartyState() { }
    public void RefreshTheme(bool isDarkMode) { }
    public void RefreshSystemTheme(bool systemIsDarkMode) { }
    public void ShowUpdateMessage() { }
    public void RequestJumpToPartyBox() { }
    public void RequestLoadSaveFile() { }
    public void LoadSaveFileFromDrop(IBrowserFile file) { }

#pragma warning disable CS0067
    public event Action? OnAppStateChanged;
    public event Action? OnBoxStateChanged;
    public event Action? OnPartyStateChanged;
    public event Action? OnUpdateAvailable;
    public event Action<bool>? OnThemeChanged;
    public event Action<bool>? OnSystemThemeChanged;
    public event Action? OnRequestJumpToPartyBox;
    public event Action? OnRequestLoadSaveFile;
    public event Action<IBrowserFile>? OnLoadSaveFileFromDrop;
#pragma warning restore CS0067
}

internal class NullLoggingService : ILoggingService
{
    public bool IsVerboseLoggingEnabled { get; set; }
#pragma warning disable CS0067
    public event Action<LogEventLevel>? OnLoggingConfigurationChanged;
#pragma warning restore CS0067
}

internal class NullDescriptionService : IDescriptionService
{
    public Task<MoveSummary?> GetMoveInfoAsync(int moveId, GameVersion version) => Task.FromResult<MoveSummary?>(null);
    public Task<AbilitySummary?> GetAbilityInfoAsync(int abilityId, GameVersion version) => Task.FromResult<AbilitySummary?>(null);
    public Task<ItemSummary?> GetItemInfoAsync(string itemName, GameVersion version) => Task.FromResult<ItemSummary?>(null);
    public Task<string?> GetTmMoveNameAsync(string tmNumber, GameVersion version) => Task.FromResult<string?>(null);
    public Task<string?> GetHmMoveNameAsync(string hmKey, GameVersion version) => Task.FromResult<string?>(null);
}

internal class NullDragDropService : IDragDropService
{
    public PKM? DraggedPokemon { get; set; }
    public SaveFile? DragSourceSaveFile { get; set; }
    public int? DragSourceBoxNumber { get; set; }
    public int DragSourceSlotNumber { get; set; }
    public bool IsDragSourceParty { get; set; }
    public bool IsDragging => false;

    public void StartDrag(PKM? pokemon, int? boxNumber, int slotNumber, bool isParty) { }
    public void StartDrag(PKM? pokemon, SaveFile? sourceSaveFile, int? boxNumber, int slotNumber, bool isParty) { }
    public void EndDrag() { }
    public void ClearDrag() { }
}

/// <summary>
/// Stub for <see cref="IFileSystemAccessService" />.
/// All picker methods are not supported in the test environment.
/// </summary>
internal class NullFileSystemAccessService : IFileSystemAccessService
{
    public Task<bool> IsSupportedAsync() => Task.FromResult(false);

    public Task<FileSystemFileHandle[]> ShowOpenFilePickerAsync(OpenFilePickerOptions? options = null)
        => throw new NotSupportedException();

    public Task<FileSystemFileHandle> ShowSaveFilePickerAsync(SaveFilePickerOptions? options = null)
        => throw new NotSupportedException();

    public Task<FileSystemDirectoryHandle> ShowDirectoryPickerAsync(DirectoryPickerOptions? options = null)
        => throw new NotSupportedException();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
