using Pkmds.Rcl.Help;

namespace Pkmds.Rcl.Components.Layout;

public partial class MainLayout
{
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
}
