namespace Pkmds.Tests;

[Collection("Sequential")]
public class LegalizationOutcomeTests
{
    [Theory]
    [InlineData("success")]
    [InlineData("success-with-changes")]
    [InlineData("failure")]
    [InlineData("cancelled")]
    [InlineData("timeout")]
    [InlineData("hax")]
    public async Task EditorPreservesReplacementWarningAndChangeSummaryBehavior(string kind)
    {
        var (save, state, refresh, appService) = BunitTestHelpers.LoadSave("Black - Full Completion.sav");
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, appService);
        var replacement = save.GetPartySlotAtIndex(0);
        var input = replacement.Clone();
        input.Ability = 0;
        var changes = new LegalizationChanges([new(LegalizationChangeCategory.Stats, "HP IV", "0", "31")]);
        var outcome = Outcome(kind, replacement, changes);
        ctx.Services.AddSingleton<ILegalizationService>(new FixedLegalizationService(outcome));
        ctx.Render<MudPopoverProvider>();
        var replacements = new List<PKM>();
        var cut = ctx.Render<LegalityTab>(p => p
            .Add(c => c.Pokemon, input)
            .Add(c => c.Analysis, appService.GetLegalityAnalysis(input))
            .Add(c => c.OnPokemonLegalized, (PKM pokemon) => replacements.Add(pokemon)));

        await cut.FindAll("button").Single(b => b.TextContent.Trim() == "Legalize")
            .ClickAsync(new MouseEventArgs());

        if (kind is "success" or "success-with-changes" or "hax")
        {
            replacements.Should().ContainSingle().Which.Should().BeSameAs(replacement);
        }
        else
        {
            replacements.Should().BeEmpty();
        }

        var snackbar = ctx.Services.GetRequiredService<ISnackbar>().ShownSnackbars.Should().ContainSingle().Subject;
        snackbar.Severity.Should().Be(kind.StartsWith("success", StringComparison.Ordinal)
            ? MudBlazor.Severity.Success
            : MudBlazor.Severity.Warning);
        snackbar.Message.Should().Contain(kind switch
        {
            "success" => "Legalized successfully. Click Save",
            "success-with-changes" => "1 change. Click Save",
            "hax" => "Imported via HaX retry — illegal but populated.",
            "timeout" => "Timed out after 3s.",
            "cancelled" => "Cancelled.",
            _ => "No legal encounter."
        });
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Legalize")
            .HasAttribute("disabled").Should().BeFalse();
    }

    [Theory]
    [InlineData("success")]
    [InlineData("failure")]
    [InlineData("timeout")]
    [InlineData("hax")]
    public void GenerationRetainsPopulatedBestEffortResults(string kind)
    {
        var state = new TestAppState { SaveFile = new SAV9SV() };
        var pokemon = new PK9 { Species = (ushort)Species.Pikachu };
        var app = new AppService(state, new TestRefreshService(), new FixedLegalizationService(Outcome(kind, pokemon)));

        app.ConvertShowdownSetToPkm(new ShowdownSet("Pikachu")).Should().BeSameAs(pokemon);

        var blankApp = new AppService(state, new TestRefreshService(),
            new FixedLegalizationService(Outcome(kind, new PK9())));
        blankApp.ConvertShowdownSetToPkm(new ShowdownSet("Pikachu")).Should().BeNull();
    }

    [Theory]
    [InlineData("success")]
    [InlineData("failure")]
    [InlineData("timeout")]
    [InlineData("hax")]
    public async Task ReportBatchOnlyWritesSuccessResults(string kind)
    {
        var save = new SAV9SV();
        ParseSettings.InitFromSaveFileData(save);
        save.SetBoxSlotAtIndex(new PK9 { Species = (ushort)Species.Pikachu }, 0, 0, EntityImportSettings.None);
        var original = save.Data.ToArray();
        var state = new TestAppState { SaveFile = save };
        var refresh = new TestRefreshService();
        var service = new FixedLegalizationService(Outcome(kind, new PK9 { Species = (ushort)Species.Raichu }));
        var app = new AppService(state, refresh, service);
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        ctx.Services.AddSingleton<ILegalizationService>(service);
        ctx.Render<MudPopoverProvider>();
        var cut = ctx.Render<LegalityReportTab>();
        await cut.FindAll("button").Single(b => b.TextContent.Trim() == "Run Legality Report")
            .ClickAsync(new MouseEventArgs());

        await cut.FindAll("button").Single(b => b.TextContent.Trim() == "Legalize All Illegal")
            .ClickAsync(new MouseEventArgs());

        service.LegalizeCalls.Should().Be(1);
        if (kind == "success")
        {
            save.GetBoxSlotAtIndex(0, 0).Species.Should().Be((ushort)Species.Raichu);
        }
        else
        {
            save.Data.ToArray().Should().Equal(original);
            ctx.Services.GetRequiredService<ISnackbar>().ShownSnackbars.Should()
                .Contain(s => s.Message != null && s.Message.Contains("could not fix: 1", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ShowdownPreviewRetainsTimeoutFallbackUnlessCancelled(bool cancel)
    {
        var (save, state, refresh, app) = BunitTestHelpers.LoadSave("moon.sav");
        var original = save.Data.ToArray();
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FixedLegalizationService(
            new LegalizationTimeout(save.GetPartySlotAtIndex(0), "Timed out after 15s."), resume.Task);
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        ctx.Services.AddSingleton<ILegalizationService>(service);
        ctx.Services.AddSingleton(new HttpClient());
        ctx.Render<MudPopoverProvider>();
        var provider = ctx.Render<MudDialogProvider>();
        await provider.InvokeAsync(() => ctx.Services.GetRequiredService<IDialogService>()
            .ShowAsync<ShowdownImportDialog>("Import"));
        var dialog = provider.WaitForComponent<ShowdownImportDialog>();
        await dialog.Find("textarea").ChangeAsync(new ChangeEventArgs { Value = "Pikachu" });
        var parsing = dialog.FindAll("button").Single(b => b.TextContent.Trim() == "Parse")
            .ClickAsync(new MouseEventArgs());
        try
        {
            var token = await service.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), Xunit.TestContext.Current.CancellationToken);
            var stop = dialog.Find("button[title='Cancel legalization']");
            if (cancel)
            {
                await stop.ClickAsync(new MouseEventArgs());
                token.IsCancellationRequested.Should().BeTrue();
            }
        }
        finally
        {
            resume.SetResult();
        }
        await parsing;
        dialog.Markup.Contains("Timed out after 15s.", StringComparison.Ordinal).Should().Be(!cancel);
        dialog.FindAll("button").Single(b => b.TextContent.Trim() == "Import").HasAttribute("disabled").Should().Be(cancel);
        save.Data.ToArray().Should().Equal(original);
        app.Legalization.Current.Should().BeNull();
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("save")]
    [InlineData("edit")]
    public async Task EditorRejectsAnAbandonedSuccess(string reason)
    {
        var (save, state, refresh, app) = BunitTestHelpers.LoadSave("Black - Full Completion.sav");
        var input = save.GetPartySlotAtIndex(0);
        input.Ability = 0;
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FixedLegalizationService(new LegalizationSuccess(input.Clone()), resume.Task);
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        ctx.Services.AddSingleton<ILegalizationService>(service);
        ctx.Render<MudPopoverProvider>();
        var replacements = new List<PKM>();
        var cut = ctx.Render<LegalityTab>(p => p
            .Add(c => c.Pokemon, input)
            .Add(c => c.Analysis, app.GetLegalityAnalysis(input))
            .Add(c => c.OnPokemonLegalized, (PKM pokemon) => replacements.Add(pokemon)));
        var pending = cut.FindAll("button").Single(b => b.TextContent.Trim() == "Legalize")
            .ClickAsync(new MouseEventArgs());
        try
        {
            var token = await service.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), Xunit.TestContext.Current.CancellationToken);
            await cut.InvokeAsync(() =>
            {
                switch (reason)
                {
                    case "cancel": app.Legalization.Current!.Cancel(); break;
                    case "save": state.SaveFile = new SAV7SM(); break;
                    case "edit": input.EXP++; break;
                }
            });
            token.IsCancellationRequested.Should().Be(reason == "cancel");
        }
        finally
        {
            resume.SetResult();
        }

        await pending;
        replacements.Should().BeEmpty();
        app.Legalization.Current.Should().BeNull();
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    public async Task ReportScanStopsAtTheFirstYieldAfterDisposalOrSaveReplacement(bool dispose, int stopAt)
    {
        var save = new SAV3E();
        ParseSettings.InitFromSaveFileData(save);
        var state = new TestAppState { SaveFile = save };
        var refresh = new TestRefreshService();
        var app = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        ctx.Render<MudPopoverProvider>();
        var cut = ctx.Render<LegalityReportTab>();
        var yields = 0;
        cut.Instance.YieldScanAsync = () =>
        {
            if (++yields == stopAt)
            {
                if (dispose)
                {
                    cut.Instance.Dispose();
                }
                else
                {
                    state.SaveFile = new SAV3E();
                }
            }

            return Task.CompletedTask;
        };

        await cut.FindAll("button").Single(b => b.TextContent.Trim() == "Run Legality Report")
            .ClickAsync(new MouseEventArgs());
        yields.Should().Be(stopAt);
        cut.Markup.Should().NotContain("Re-run Report");
        if (!dispose)
        {
            await cut.FindAll("button").Single(b => b.TextContent.Trim() == "Run Legality Report")
                .ClickAsync(new MouseEventArgs());
            cut.Markup.Should().Contain("Re-run Report");
        }
    }

    [Fact]
    public async Task ReportBatchDisposalCancelsPendingResultWithoutWriting()
    {
        var save = new SAV3E();
        ParseSettings.InitFromSaveFileData(save);
        save.SetBoxSlotAtIndex(new PK3 { Species = (ushort)Species.Pikachu }, 0, 0, EntityImportSettings.None);
        var original = save.Data.ToArray();
        var state = new TestAppState { SaveFile = save };
        var refresh = new TestRefreshService();
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FixedLegalizationService(
            new LegalizationSuccess(new PK3 { Species = (ushort)Species.Raichu }), resume.Task);
        var app = new AppService(state, refresh, service);
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, app);
        ctx.Services.AddSingleton<ILegalizationService>(service);
        ctx.Render<MudPopoverProvider>();
        var cut = ctx.Render<LegalityReportTab>();
        await cut.FindAll("button").Single(button => button.TextContent.Trim() == "Run Legality Report")
            .ClickAsync(new MouseEventArgs());

        var batch = cut.FindAll("button").Single(button => button.TextContent.Trim() == "Legalize All Illegal")
            .ClickAsync(new MouseEventArgs());
        try
        {
            var token = await service.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), Xunit.TestContext.Current.CancellationToken);
            await ctx.DisposeComponentsAsync();
            token.IsCancellationRequested.Should().BeTrue();
        }
        finally
        {
            resume.SetResult();
        }

        await batch;
        save.Data.ToArray().Should().Equal(original);
        ctx.Services.GetRequiredService<ISnackbar>().ShownSnackbars.Should().BeEmpty();
    }

    private static LegalizationOutcome Outcome(string kind, PKM pokemon, LegalizationChanges? changes = null) => kind switch
    {
        "success" => new LegalizationSuccess(pokemon),
        "success-with-changes" => new LegalizationSuccess(pokemon) { Changes = changes! },
        "failure" => new LegalizationFailure(pokemon, "No legal encounter."),
        "cancelled" => new LegalizationFailure(pokemon, "Cancelled."),
        "timeout" => new LegalizationTimeout(pokemon, "Timed out after 3s."),
        "hax" => new LegalizationHaX(pokemon, "Imported via HaX retry — illegal but populated."),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private sealed class FixedLegalizationService(LegalizationOutcome outcome, Task? resume = null) : ILegalizationService
    {
        internal int LegalizeCalls { get; private set; }
        internal TaskCompletionSource<CancellationToken> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<LegalizationOutcome> LegalizeAsync(PKM pk, SaveFile sav, IProgress<string>? progress = null,
            CancellationToken ct = default, int? timeoutSeconds = null)
        {
            LegalizeCalls++;
            Started.TrySetResult(ct);
            if (resume is not null)
            {
                await resume;
            }

            return outcome;
        }

        public async Task<LegalizationOutcome> GenerateFromSetAsync(ShowdownSet set, SaveFile sav,
            IProgress<string>? progress = null, CancellationToken ct = default)
        {
            Started.TrySetResult(ct);
            if (resume is not null) await resume;
            return outcome;
        }

        public LegalizationOutcome GenerateFromSetSync(ShowdownSet set, SaveFile sav) => outcome;
    }
}
