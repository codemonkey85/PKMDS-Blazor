using Pkmds.Rcl.Help;

namespace Pkmds.Rcl.Components.Dialogs;

public partial class WorkflowHelpDialog
{
    private const int MaxQuestionLength = 240;
    private string? question;
    private HelpMatch? match;
    private HelpEntry? entry;

    [CascadingParameter]
    private IMudDialogInstance MudDialog { get; set; } = null!;

    [Parameter]
    [EditorRequired]
    public Func<HelpNavigationAction, bool> CanNavigate { get; set; } = _ => false;

    private IReadOnlyList<HelpEntry> BrowseEntries => match is { Candidates.Count: > 0 }
        ? match.Candidates
        : HelpCatalog.Default.ExistingEntries;

    private void Search()
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            return;
        }

        match = HelpCatalog.Default.Find(question);
        entry = match.Exact;
    }

    private void OnKeyDown(KeyboardEventArgs args)
    {
        if (args.Key == "Enter")
        {
            Search();
        }
    }

    private void Select(HelpEntry candidate) =>
        entry = match is { Candidates.Count: > 0 } ? match.ResolveCandidate(candidate.Id) : candidate;

    private void Browse()
    {
        match = null;
        entry = null;
    }

    private void Open(HelpNavigationAction action)
    {
        if (entry?.NavigationAction == action && CanNavigate(action))
        {
            MudDialog.Close(DialogResult.Ok(action));
        }
    }

    private void Close() => MudDialog.Cancel();

    private static string NavigationLabel(HelpNavigationAction action) => action switch
    {
        HelpNavigationAction.OpenLoadSaveDialog => "Open Load Save File",
        HelpNavigationAction.OpenBackupManager => "Open Backup Manager",
        HelpNavigationAction.OpenShowdownImport => "Open Showdown Import",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    private static string Describe(HelpPrerequisite prerequisite) => prerequisite switch
    {
        HelpPrerequisite.StandaloneHost => "Use the standalone PKMDS app.",
        HelpPrerequisite.SaveLoaded => "Load a supported game save.",
        HelpPrerequisite.PokemonSelected => "Select a Pokémon in the editor.",
        HelpPrerequisite.BackupExists => "Have a backup in Backup Manager.",
        HelpPrerequisite.BankEntryExists => "Have at least one Pokémon in Pokémon Bank.",
        HelpPrerequisite.CompatibleDestination => "Choose a Pokémon that can be converted to the destination save format.",
        HelpPrerequisite.EmptyDestinationSlot => "Leave an empty slot in the destination save.",
        HelpPrerequisite.EditorAvailable => "Use a valid party or box selection in a supported save. Unpin the pinned box if it is hiding the editor.",
        HelpPrerequisite.ScarletVioletSave => "Load a Scarlet or Violet save.",
        HelpPrerequisite.AssistantOptIn => "Opt in to the assistant.",
        HelpPrerequisite.CurrentVerifiedPreview => "Have a current, verified fix preview.",
        _ => throw new ArgumentOutOfRangeException(nameof(prerequisite))
    };
}
