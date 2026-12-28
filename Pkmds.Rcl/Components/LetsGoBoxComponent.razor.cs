namespace Pkmds.Rcl.Components;

public partial class LetsGoBoxComponent : RefreshAwareComponent
{
    protected override RefreshEvents SubscribeTo => RefreshEvents.AppState | RefreshEvents.BoxState;
}
