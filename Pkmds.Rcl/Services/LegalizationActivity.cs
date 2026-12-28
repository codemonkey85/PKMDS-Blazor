using System.Diagnostics;

namespace Pkmds.Rcl.Services;

/// <summary>One running operation per editor, including the time spent winding down after Cancel.</summary>
public sealed class LegalizationActivity(IAppState state, IRefreshService refresh)
{
    public LegalizationRun? Current { get; private set; }
    public event Action? Changed;

    public LegalizationRun? TryBegin(SaveFile save, int count)
    {
        if (Current is not null || count < 1 || !ReferenceEquals(state.SaveFile, save))
        {
            return null;
        }

        var selection = Selection();
        var run = new LegalizationRun(count, () => ReferenceEquals(state.SaveFile, save) && selection == Selection(), End);
        Current = run;
        refresh.OnSelectionChanged += run.Cancel;
        refresh.OnBoxStateChanged += run.Cancel;
        refresh.OnPartyStateChanged += run.Cancel;
        refresh.OnAppStateChanged += CheckSave;
        Changed?.Invoke();
        return run;
    }

    private (int?, int?, int?, int?) Selection() =>
        (state.SelectedBoxNumber, state.SelectedBoxSlotNumber, state.SelectedPartySlotNumber, state.BoxEdit?.CurrentBox);

    private void CheckSave()
    {
        if (Current is { IsCurrent: false } run)
        {
            run.Cancel();
        }
    }

    private void End(LegalizationRun run)
    {
        refresh.OnSelectionChanged -= run.Cancel;
        refresh.OnBoxStateChanged -= run.Cancel;
        refresh.OnPartyStateChanged -= run.Cancel;
        refresh.OnAppStateChanged -= CheckSave;
        Current = null;
        Changed?.Invoke();
    }
}

public sealed class LegalizationRun : IDisposable
{
    private readonly CancellationTokenSource source = new();
    private readonly Stopwatch timer = Stopwatch.StartNew();
    private readonly Func<bool> valid;
    private readonly Action<LegalizationRun> end;
    private bool disposed;

    internal LegalizationRun(int total, Func<bool> valid, Action<LegalizationRun> end)
    {
        Total = total;
        this.valid = valid;
        this.end = end;
        Token = source.Token;
    }

    public CancellationToken Token { get; }
    public event Action? ItemChanged;
    public int Total { get; }
    public int Completed { get; private set; }
    public string Target { get; private set; } = string.Empty;
    public string Status { get; private set; } = string.Empty;
    public TimeSpan Elapsed => timer.Elapsed;
    public bool IsCurrent => !disposed && !Token.IsCancellationRequested && valid();

    public IProgress<string> StartItem(int completed, string target)
    {
        Completed = completed;
        Target = target;
        Status = "Checking encounters…";
        ItemChanged?.Invoke();
        return new Attempt(this, completed);
    }

    // Progress<T> posts via SynchronizationContext and can arrive after the
    // next item. Keep synchronous updates cheap and let the panel sample them.
    private sealed class Attempt(LegalizationRun run, int item) : IProgress<string>
    {
        public void Report(string value)
        {
            if (run.IsCurrent && run.Completed == item)
            {
                run.Status = value;
            }
        }
    }

    // Early-generation names and the Gen 2 egg flag live outside Data.
    internal static bool Unchanged(PKM original, PKM current) =>
        original.GetType() == current.GetType() && original.Data.SequenceEqual(current.Data) &&
        (original is not (PK1 or PK2) || (original.IsEgg == current.IsEgg &&
            original.NicknameTrash.SequenceEqual(current.NicknameTrash) &&
            original.OriginalTrainerTrash.SequenceEqual(current.OriginalTrainerTrash)));

    internal static string SkippedDetails(int timeouts, int warnings) =>
        (timeouts > 0 ? $" Timed out on {timeouts}." : string.Empty) +
        (warnings > 0 ? $" Skipped {warnings} HaX results." : string.Empty);

    public void Cancel()
    {
        if (!disposed) source.Cancel();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        source.Dispose();
        end(this);
    }
}
