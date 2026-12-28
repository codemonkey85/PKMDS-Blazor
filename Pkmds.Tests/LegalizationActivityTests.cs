namespace Pkmds.Tests;

[Collection("Sequential")]
public class LegalizationActivityTests
{
    [Fact]
    public void CancellationKeepsExclusiveOwnershipUntilReturnAndDiscardsLateProgress()
    {
        var save = new SAV7SM();
        var state = new TestAppState { SaveFile = save };
        var activity = new LegalizationActivity(state, new TestRefreshService());
        using (var run = activity.TryBegin(save, 2)!)
        {
            var first = run.StartItem(0, "Pikachu");
            var second = run.StartItem(1, "Latios");
            second.Report("Checking");
            first.Report("Late first result");
            run.Status.Should().Be("Checking");
            run.Completed.Should().Be(1);
            run.Cancel();
            run.Token.IsCancellationRequested.Should().BeTrue();
            run.IsCurrent.Should().BeFalse();
            second.Report("Late cancellation result");
            run.Status.Should().Be("Checking");
            activity.TryBegin(save, 1).Should().BeNull();
        }
        using var next = activity.TryBegin(save, 1);
        next.Should().NotBeNull();
    }

    [Fact]
    public void StorageSelectionAndSaveChangesInvalidatePendingResults()
    {
        var save = new SAV7SM();
        var state = new TestAppState { SaveFile = save };
        var refresh = new Web.Services.RefreshService(state);
        var activity = new LegalizationActivity(state, refresh);
        foreach (var notify in new Action[] { refresh.RefreshPartyState, refresh.RefreshBoxState, refresh.RefreshSelection })
        {
            using var run = activity.TryBegin(save, 1)!;
            refresh.RefreshSprites();
            run.IsCurrent.Should().BeTrue();
            notify();
            run.IsCurrent.Should().BeFalse();
        }
        using var pending = activity.TryBegin(save, 1)!;
        state.SaveFile = new SAV7SM();
        pending.IsCurrent.Should().BeFalse();
        refresh.Refresh();
        pending.Token.IsCancellationRequested.Should().BeTrue();
    }
}
