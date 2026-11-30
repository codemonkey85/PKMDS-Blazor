namespace Pkmds.Tests;

public class TabErrorBoundaryTests
{
    [Fact]
    public async Task ReportError_OpensReviewDialogWithOriginalExceptionAndTabContext()
    {
        var state = new TestAppState { SaveFile = new SAV9SV() };
        var refresh = new TestRefreshService();
        var service = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        var reports = new RecordingReportService();
        ctx.Services.AddSingleton<IBugReportService>(reports);
        ctx.Render<MudPopoverProvider>();
        var provider = ctx.Render<MudDialogProvider>();
        var exception = new InvalidOperationException("Expected encounter search failure");
        RenderFragment content = _ => throw exception;
        var cut = ctx.Render<TabErrorBoundary>(parameters => parameters
            .Add(component => component.TabName, "Encounter DB")
            .Add(component => component.ChildContent, content));

        var button = cut.FindComponents<MudButton>()
            .Single(component => component.Markup.Contains("Report this error"));
        var reportTask = cut.InvokeAsync(() => button.Instance.OnClick.InvokeAsync());

        provider.WaitForAssertion(() =>
        {
            var dialog = provider.FindComponent<BugReportDialog>();
            dialog.Instance.CapturedException.Should().BeSameAs(exception);
            dialog.Instance.ErrorContext.Should().Be("Encounter DB");
            dialog.Instance.HasSaveFile.Should().BeTrue();
            dialog.Markup.Should().Contain("Expected encounter search failure");
            dialog.Markup.Should().Contain("Was this game a ROM hack or randomized?");
        });
        reports.Submissions.Should().Be(0, "opening a report must allow review before submission");
        cut.Markup.Should().Contain("Your save is still loaded");

        provider.FindAll("button").Single(element => element.TextContent.Trim() == "Cancel").Click();
        await reportTask;
        reports.Submissions.Should().Be(0);
    }

    [Fact]
    public async Task CrashReport_UsesOriginalSaveDiagnosticsWithoutAttachingIt()
    {
        var save = BlankSaveFile.Get(GameVersion.B2, "TEST", LanguageID.English);
        var originalBytes = save.Write().ToArray();
        save.SetBoxSlotAtIndex(new PK5 { Species = (ushort)Species.Riolu, Nature = (Nature)26 }, 0, 0);
        var state = new TestAppState
        {
            SaveFile = save,
            OriginalSaveFileBytes = originalBytes,
            SaveFileName = "black2.sav",
        };
        var refresh = new TestRefreshService();
        var service = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        ctx.JSInterop.Setup<string>("eval", "navigator.userAgent").SetResult("test-browser");
        var reports = new RecordingReportService();
        ctx.Services.AddSingleton<IBugReportService>(reports);
        ctx.Render<MudPopoverProvider>();
        var provider = ctx.Render<MudDialogProvider>();
        RenderFragment content = _ => throw new InvalidOperationException("Expected editor failure");
        var cut = ctx.Render<TabErrorBoundary>(parameters => parameters
            .Add(component => component.TabName, "Party / Box")
            .Add(component => component.ChildContent, content));

        var reportButton = cut.FindComponents<MudButton>().Single(c => c.Markup.Contains("Report this error"));
        var reportTask = cut.InvokeAsync(() => reportButton.Instance.OnClick.InvokeAsync());
        var dialog = provider.WaitForComponent<BugReportDialog>();
        var romSelect = dialog.FindComponent<MudSelect<string>>();
        await dialog.InvokeAsync(() => romSelect.Instance.ValueChanged.InvokeAsync("yes"));
        provider.FindAll("button").Single(element => element.TextContent.Trim() == "Submit Report").Click();
        await reportTask;

        reports.LastRequest.Should().NotBeNull();
        var request = reports.LastRequest!;
        request.ReportedModifiedRom.Should().Be("yes");
        request.SaveDiagnostics.Should().Be(new SaveReportDiagnostics(
            FromOriginalUpload: true, OriginalByteCount: originalBytes.Length, ChecksumsValid: true,
            HasHeader: false, HasFooter: false, PartyCount: 0, InvalidNatureSlots: 0,
            OutOfRangeIdSlots: 0, UnreadableSlots: 0));
        request.SaveFileBytes.Should().BeNull();
        request.SaveFileName.Should().BeNull();
        save.GetBoxSlotAtIndex(0, 0).Nature.Should().Be((Nature)26);
    }

    private sealed class RecordingReportService : IBugReportService
    {
        public int Submissions { get; private set; }
        public BugReportRequest? LastRequest { get; private set; }

        public Task<BugReportResult> SubmitBugReportAsync(BugReportRequest request,
            CancellationToken cancellationToken = default)
        {
            Submissions++;
            LastRequest = request;
            return Task.FromResult(new BugReportResult(true, "https://example.invalid/issues/1"));
        }
    }

    [Fact]
    public void ChildFailure_IsContainedAndCanRecover()
    {
        // Arrange
        var appState = new TestAppState();
        var refreshService = new TestRefreshService();
        var appService = new AppService(appState, refreshService, new LegalizationService(appState));
        using var ctx = BunitTestHelpers.CreateBunitContext(appState, refreshService, appService);
        var shouldThrow = true;
        RenderFragment childContent = builder =>
        {
            if (shouldThrow)
            {
                throw new InvalidOperationException("Expected test failure");
            }

            builder.AddContent(0, "Recovered content");
        };

        // Act
        var cut = ctx.Render<TabErrorBoundary>(parameters => parameters
            .Add(component => component.TabName, "Bag")
            .Add(component => component.ChildContent, childContent));

        // Assert
        cut.Markup.Should().Contain("Bag couldn't be displayed");
        cut.Markup.Should().Contain("Your save is still loaded");

        shouldThrow = false;
        cut.Find("button").Click();
        cut.Markup.Should().Contain("Recovered content");
        cut.Markup.Should().NotContain("couldn't be displayed");
    }
}
