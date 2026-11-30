namespace Pkmds.Tests;

public sealed class BugReportReliabilityTests
{
    [Fact]
    public async Task CrashReport_SendsWithoutOptionalData_AndKeepsDraftAfterSubmitThrows()
    {
        var state = new TestAppState { SaveFile = new SAV3E() };
        var refresh = new TestRefreshService();
        var service = new AppService(state, refresh, new LegalizationService(state));
        await using var context = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        var reports = new RetryReportService();
        context.Services.AddSingleton<IBugReportService>(reports);
        context.Render<MudPopoverProvider>();
        var provider = context.Render<MudDialogProvider>();
        var parameters = new DialogParameters<BugReportDialog>
        {
            { dialog => dialog.HasSaveFile, true },
            { dialog => dialog.CapturedException, new BrokenCrashException() },
        };
        await provider.InvokeAsync(async () => await context.Services.GetRequiredService<IDialogService>()
            .ShowAsync<BugReportDialog>("Report this crash", parameters));
        var dialog = provider.WaitForComponent<BugReportDialog>();
        var originalAttachment = dialog.FindComponents<MudSwitch<bool>>()
            .Single(component => component.Instance.Label == "Attach original uploaded save file");
        originalAttachment.Instance.Disabled.Should().BeTrue();

        await SubmitAsync(provider);

        reports.Requests.Should().ContainSingle();
        var request = reports.Requests[0];
        request.Actual.Should().Contain("BrokenCrashException").And.Contain("(Unavailable)");
        request.UserAgent.Should().BeEmpty();
        request.SaveDiagnostics.Should().NotBeNull();
        request.SaveDiagnostics!.ChecksumsValid.Should().BeNull();
        request.SaveFileBytes.Should().BeNull();
        provider.WaitForAssertion(() => provider.Markup.Should().Contain("Your report is still here"));

        await SubmitAsync(provider);

        reports.Requests.Should().HaveCount(2);
        reports.Requests[1].Actual.Should().Be(request.Actual);
        provider.WaitForAssertion(() => provider.FindComponents<BugReportDialog>().Should().BeEmpty());
    }

    private static Task SubmitAsync(IRenderedComponent<MudDialogProvider> provider) =>
        provider.FindAll("button").Single(button => button.TextContent.Trim() == "Submit Report")
            .ClickAsync(new MouseEventArgs());

    private sealed class BrokenCrashException : Exception
    {
        public override string Message => throw new InvalidOperationException();
        public override string? StackTrace => throw new InvalidOperationException();
    }

    private sealed class RetryReportService : IBugReportService
    {
        public List<BugReportRequest> Requests { get; } = [];

        public Task<BugReportResult> SubmitBugReportAsync(BugReportRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Requests.Count == 1
                ? Task.FromException<BugReportResult>(new TaskCanceledException())
                : Task.FromResult(new BugReportResult(true, "https://github.com/codemonkey85/PKMDS-Blazor/issues/1"));
        }
    }
}
