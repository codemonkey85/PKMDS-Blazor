using Pkmds.Rcl.Components.Layout;
using Pkmds.Rcl.Help;

namespace Pkmds.Tests;

public sealed class WorkflowHelpTests
{
    [Fact]
    public void EveryAllowlistedActionHasARealDialogTestCase()
    {
        var actions = HelpCatalog.Default.ExistingEntries
            .Select(entry => entry.NavigationAction)
            .OfType<HelpNavigationAction>()
            .Distinct();
        actions.Should().BeEquivalentTo(Enum.GetValues<HelpNavigationAction>());
        actions.Should().BeEquivalentTo(new[]
        {
            HelpNavigationAction.OpenLoadSaveDialog,
            HelpNavigationAction.OpenBackupManager,
            HelpNavigationAction.OpenShowdownImport
        });
    }

    [Theory]
    [InlineData("Load a save file", "Open Load Save File", "Choose a save file", "Ok", true, false)]
    [InlineData("Find save backups", "Open Backup Manager", "Backup Manager", "Create Backup", true, false)]
    [InlineData("Find save backups", "Open Backup Manager", "Backup Manager", "Create Backup", false, false)]
    [InlineData("Import a Showdown set or PokePaste", "Open Showdown Import", "Import from Showdown / PokePaste", "Import", true, true)]
    public async Task NavigationRequiresAClickAndOpensTheExistingDialog(
        string title, string action, string destination, string control, bool disabled, bool hasSave)
    {
        // Backup creation is only enabled with a loaded save.
        var state = new TestAppState { SaveFile = hasSave || !disabled ? new SAV3E() : null };
        await using var context = CreateContext(state);
        var provider = context.Render<MudDialogProvider>();
        var layout = context.Render<MainLayout>();

        var openHelp = layout.Find("button[aria-label='Help']").ClickAsync(new MouseEventArgs());
        var help = provider.WaitForComponent<WorkflowHelpDialog>();
        help.Markup.Should().NotContain("Preview an AI-assisted legality fix");
        await Button(help, title).ClickAsync(new MouseEventArgs());
        provider.FindComponents<BackupManagerDialog>().Should().BeEmpty();
        provider.FindComponents<FileUploadDialog>().Should().BeEmpty();
        provider.FindComponents<ShowdownImportDialog>().Should().BeEmpty();

        await Button(help, action).ClickAsync(new MouseEventArgs());
        provider.WaitForAssertion(() => provider.Markup.Should().Contain(destination));
        Button(provider, control).HasAttribute("disabled").Should().Be(disabled);
        var dismiss = control == "Create Backup" ? "Close" : "Cancel";
        await Button(provider, dismiss).ClickAsync(new MouseEventArgs());
        await openHelp;
    }

    [Fact]
    public async Task LegalityQuestionDoesNotTouchDraftOrSave_AndMissingPrerequisiteDoesNotHideGuide()
    {
        var (save, state, refresh, appService) = BunitTestHelpers.LoadSave("Black - Full Completion.sav");
        appService.EditFormPokemon = save.GetPartySlotAtIndex(0).Clone();
        var draft = appService.EditFormPokemon!;
        var beforeDraft = GetDraftBytes(draft);
        var beforeSave = save.Write().ToArray();
        await using var context = CreateContext(state, refresh, appService);
        var provider = context.Render<MudDialogProvider>();
        var layout = context.Render<MainLayout>();
        var openHelp = layout.Find("button[aria-label='Help']").ClickAsync(new MouseEventArgs());
        var help = provider.WaitForComponent<WorkflowHelpDialog>();

        help.Find("input").Input("how do i legalize a pokemon");
        await Button(help, "Find guide").ClickAsync(new MouseEventArgs());
        help.Markup.Should().Contain("Full Legality Report").And.Contain("Legalize")
            .And.NotContain("Which guide did you mean?");
        appService.EditFormPokemon.Should().BeSameAs(draft);
        GetDraftBytes(draft).Should().Equal(beforeDraft);
        save.Write().ToArray().Should().Equal(beforeSave);

        state.SaveFile = null;
        await Button(help, "Browse all guides").ClickAsync(new MouseEventArgs());
        await Button(help, "Import a Showdown set or PokePaste").ClickAsync(new MouseEventArgs());
        help.Markup.Should().Contain("Load a supported game save.").And.NotContain("Open Showdown Import");
        await Button(help, "Close").ClickAsync(new MouseEventArgs());
        await openHelp;
    }

    [Fact]
    public async Task NoMatchLeavesTheGuideListHiddenUntilBrowseIsClicked()
    {
        await using var context = CreateContext(new TestAppState());
        var provider = context.Render<MudDialogProvider>();
        var layout = context.Render<MainLayout>();
        var openHelp = layout.Find("button[aria-label='Help']").ClickAsync(new MouseEventArgs());
        var help = provider.WaitForComponent<WorkflowHelpDialog>();

        help.Find("input").Input("How do I evolve Pikachu?");
        await Button(help, "Find guide").ClickAsync(new MouseEventArgs());
        help.Markup.Should().Contain("No guide matched that question.").And.NotContain("Find save backups");

        await Button(help, "Browse all guides").ClickAsync(new MouseEventArgs());
        help.Markup.Should().Contain("Find save backups").And.NotContain("No guide matched that question.");
        await Button(help, "Close").ClickAsync(new MouseEventArgs());
        await openHelp;
    }

    [Fact]
    public async Task AShortTopicOpensDirectlyButAnIncompleteWordRequiresSelection()
    {
        await using var context = CreateContext(new TestAppState());
        var provider = context.Render<MudDialogProvider>();
        var layout = context.Render<MainLayout>();
        var openHelp = layout.Find("button[aria-label='Help']").ClickAsync(new MouseEventArgs());
        var help = provider.WaitForComponent<WorkflowHelpDialog>();

        help.Find("input").Input("legal");
        await Button(help, "Find guide").ClickAsync(new MouseEventArgs());
        help.Markup.Should().Contain("Full Legality Report");

        help.Find("input").Input("legali");
        await Button(help, "Find guide").ClickAsync(new MouseEventArgs());
        help.Markup.Should().Contain("This guide may help.").And.NotContain("Full Legality Report");

        await Button(help, "Check a Pokémon’s legality").ClickAsync(new MouseEventArgs());
        help.Markup.Should().Contain("Full Legality Report");
        await Button(help, "Close").ClickAsync(new MouseEventArgs());
        await openHelp;
    }

    private static byte[] GetDraftBytes(PKM draft)
    {
        var bytes = new byte[draft.SIZE_PARTY];
        draft.WriteDecryptedDataParty(bytes);
        return bytes;
    }

    private static AngleSharp.Dom.IElement Button<TComponent>(IRenderedComponent<TComponent> cut, string label)
        where TComponent : IComponent =>
        cut.FindAll("button").Single(button => button.TextContent.Trim() == label);

    private static BunitContext CreateContext(
        TestAppState state, TestRefreshService? refresh = null, AppService? appService = null)
    {
        refresh ??= new TestRefreshService();
        appService ??= new AppService(state, refresh, new LegalizationService(state));
        var context = BunitTestHelpers.CreateBunitContext(state, refresh, appService);
        context.Services.AddSingleton<ISettingsService, SettingsService>();
        context.Services.AddSingleton<IBackupService, BackupService>();
        context.Services.AddSingleton(new HttpClient());
        context.JSInterop.SetupModule("./js/backup.js").Setup<string>("getBackupMetadataJson").SetResult("[]");
        context.Render<MudPopoverProvider>();
        return context;
    }
}
