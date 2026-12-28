namespace Pkmds.Rcl.Components.MainTabPages;

public partial class PartyAndBoxTab : RefreshAwareComponent
{
    protected override RefreshEvents SubscribeTo => RefreshEvents.AppState | RefreshEvents.Selection;
    protected override void OnInitialized()
    {
        base.OnInitialized();
        AppService.Legalization.Changed += StateHasChanged;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            AppService.Legalization.Changed -= StateHasChanged;
        }
        base.Dispose(disposing);
    }
}
