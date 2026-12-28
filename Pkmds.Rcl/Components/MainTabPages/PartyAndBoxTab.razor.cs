namespace Pkmds.Rcl.Components.MainTabPages;

public partial class PartyAndBoxTab : RefreshAwareComponent
{
    protected override RefreshEvents SubscribeTo => RefreshEvents.AppState | RefreshEvents.Selection;
}
