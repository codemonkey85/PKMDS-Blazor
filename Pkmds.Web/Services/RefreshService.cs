namespace Pkmds.Web.Services;

/// <summary>
/// Blazor WebAssembly implementation of the refresh service.
/// Manages UI refresh events and provides JavaScript interop for service worker update notifications.
/// </summary>
public class RefreshService : IRefreshService
{
    /// <summary>
    /// Initializes a new instance and sets the singleton instance for JavaScript interop.
    /// </summary>
    // [JSInvokable] static methods are discovered by name from JS, so the
    // trimmer can't see references to them and strips them under TrimMode=full.
    // Root them via [DynamicDependency] on the ctor (which DI calls).
    [DynamicDependency(nameof(ShowUpdateMessage), typeof(RefreshService))]
    public RefreshService(IAppState state)
    {
        appState = state;
        Instance = this;
    }

    private readonly IAppState appState;
    private int batchDepth;
    private bool pendingBox;
    private bool pendingParty;

    public event Action? OnSelectionChanged;
    public event Action? OnSpritesChanged;
    public void RefreshSelection() => OnSelectionChanged?.Invoke();
    public void RefreshSprites() => OnSpritesChanged?.Invoke();

    /// <summary>
    /// Static singleton instance used by JavaScript to invoke update notifications.
    /// </summary>
    private static RefreshService? Instance { get; set; }

    /// <inheritdoc />
    public event Action? OnAppStateChanged;

    /// <inheritdoc />
    public event Action? OnBoxStateChanged;

    /// <inheritdoc />
    public event Action? OnPartyStateChanged;

    /// <inheritdoc />
    public event Action? OnUpdateAvailable;

    /// <inheritdoc />
    public event Action? OnRequestJumpToPartyBox;

    /// <inheritdoc />
    public event Action? OnRequestLoadSaveFile;

    /// <inheritdoc />
    public event Action<IBrowserFile>? OnLoadSaveFileFromDrop;

    /// <inheritdoc />
    public event Action<bool>? OnThemeChanged;

    /// <inheritdoc />
    public event Action<bool>? OnSystemThemeChanged;

    /// <inheritdoc />
    public void RefreshSystemTheme(bool systemIsDarkMode) => OnSystemThemeChanged?.Invoke(systemIsDarkMode);

    /// <inheritdoc />
    void IRefreshService.ShowUpdateMessage() => ShowUpdateMessage();

    /// <inheritdoc />
    public void Refresh() => OnAppStateChanged?.Invoke();

    /// <inheritdoc />
    public void RefreshBoxState() => StorageChanged(true, false);

    public void RefreshPartyState() => StorageChanged(false, true);

    public void RefreshBoxAndPartyState() => StorageChanged(true, true);

    public IDisposable BatchStorageChanges()
    {
        batchDepth++;
        return new Batch(this);
    }

    private sealed class Batch(RefreshService service) : IDisposable
    {
        private bool disposed;

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (--service.batchDepth == 0)
            {
                service.Flush();
            }
        }
    }

    private void StorageChanged(bool box, bool party)
    {
        // Let's Go party members point into storage, so either kind of
        // write can affect both grids.
        var linked = appState.SaveFile is SAV7b;
        pendingBox |= box || linked;
        pendingParty |= party || linked;
        if (batchDepth == 0)
        {
            Flush();
        }
    }

    private void Flush()
    {
        var box = pendingBox;
        var party = pendingParty;
        pendingBox = pendingParty = false;
        if (box) OnBoxStateChanged?.Invoke();
        if (party) OnPartyStateChanged?.Invoke();
    }

    /// <inheritdoc />
    public void RequestJumpToPartyBox() => OnRequestJumpToPartyBox?.Invoke();

    /// <inheritdoc />
    public void RequestLoadSaveFile() => OnRequestLoadSaveFile?.Invoke();

    /// <inheritdoc />
    public void LoadSaveFileFromDrop(IBrowserFile file) => OnLoadSaveFileFromDrop?.Invoke(file);

    /// <inheritdoc />
    public void RefreshTheme(bool isDarkMode) => OnThemeChanged?.Invoke(isDarkMode);

    /// <summary>
    /// JavaScript-invokable method called by the service worker when an app update is detected.
    /// </summary>
    // Preserved under TrimMode=full via two mechanisms (belt-and-suspenders):
    // [DynamicDependency] on the ctor above (rooted by DI activation) and
    // PreserveJSInvokable.xml in Pkmds.Web. The linker can't see the JS-side
    // call via DotNet.invokeMethodAsync, and [JSInvokable] alone is not a trim
    // root.
    [JSInvokable(nameof(ShowUpdateMessage))]
    public static void ShowUpdateMessage() => Instance?.OnUpdateAvailable?.Invoke();
}
