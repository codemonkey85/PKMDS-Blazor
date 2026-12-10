using Pkmds.Core.LegalityAssistant;

namespace Pkmds.Rcl.Components.EditForms.Tabs;

public partial class LegalityAssistantPanel
{
    [Inject] private IServiceProvider Services { get; set; } = null!;
    [Inject] private ILegalizationService LegalizationService { get; set; } = null!;

    [Parameter, EditorRequired] public PK9 Pokemon { get; set; } = null!;
    [Parameter] public EventCallback<PKM> OnApply { get; set; }

    private ILegalityAssistantService? Assistant { get; set; }
    private bool enabled;
    private bool keepShiny = true;
    private bool keepLocation = true;
    private string? prompt;
    private string? explanation;
    private string? notice;
    private Severity noticeSeverity;
    private LegalityAssistantDraft? draft;
    private LegalityAssistantPreview? preview;
    private CancellationTokenSource? operation;
    private bool IsBusy => operation is not null;

    protected override void OnInitialized() =>
        Assistant = Services.GetService(typeof(ILegalityAssistantService)) as ILegalityAssistantService;

    protected override void OnParametersSet()
    {
        if (draft is not null && !IsCurrent())
        {
            operation?.Cancel();
            ClearResult();
            Notice("The editor draft changed. Ask again to check the current Pokémon.", Severity.Info);
        }
    }

    private (SelectedPokemonType Type, int Party, int Box, int Slot) SelectedSlot()
    {
        var type = AppService.GetSelectedPokemonSlot(out var party, out var box, out var slot);
        return (type, party, box, slot);
    }

    private bool IsCurrent() => ReferenceEquals(Pokemon, AppService.EditFormPokemon) &&
                                draft?.IsCurrent(Pokemon, AppState.SaveFile, SelectedSlot()) is true;

    private async Task AskAsync()
    {
        if (!enabled || IsBusy || Assistant is null || string.IsNullOrWhiteSpace(prompt) ||
            AppState.SaveFile is not SAV9SV save || !AppState.SelectedSlotsAreValid ||
            !ReferenceEquals(AppService.EditFormPokemon, Pokemon))
        {
            return;
        }

        ClearResult();
        var target = new LegalityAssistantDraft(Pokemon, save, SelectedSlot());
        draft = target;
        using var currentOperation = new CancellationTokenSource();
        operation = currentOperation;

        try
        {
            var analysis = AppService.GetLegalityAnalysis(target.Original, target.IsParty);
            if (!analysis.Parsed)
            {
                Notice("PKHeX could not read this draft.", Severity.Warning);
                return;
            }

            var request = LegalityAssistantPreview.BuildRequest(prompt.Trim(), save.Version, target.Original, analysis);
            if (!request.IsValid())
            {
                Notice("Enter a request of up to 600 characters and try again.", Severity.Warning);
                return;
            }

            var plan = await Assistant.PlanAsync(request, currentOperation.Token);
            if (!CanUseResult(target, currentOperation.Token))
            {
                return;
            }

            if (plan is null || !plan.IsValid())
            {
                Notice("The assistant didn’t return a usable answer. Try again or use the existing legality tools.", Severity.Warning);
                return;
            }

            explanation = plan.Explanation;
            if (plan.Action != LegalityAssistantPlan.Preview)
            {
                return;
            }

            if (analysis.Valid)
            {
                Notice("This draft already passes PKHeX’s legality checks. There’s no repair to preview.", Severity.Info);
                return;
            }

            var outcome = await LegalizationService.LegalizeAsync(target.Original.Clone(), save, ct: currentOperation.Token);
            if (CanUseResult(target, currentOperation.Token))
            {
                ShowOutcome(target, outcome);
            }
        }
        catch (OperationCanceledException) when (currentOperation.IsCancellationRequested)
        {
            // The user turned the assistant off or moved to another draft.
        }
        finally
        {
            operation = null;
        }
    }

    private bool CanUseResult(LegalityAssistantDraft target, CancellationToken token) =>
        !token.IsCancellationRequested && ReferenceEquals(draft, target) && IsCurrent();

    private void ShowOutcome(LegalityAssistantDraft target, LegalizationOutcome outcome)
    {
        if (outcome is not LegalizationSuccess success)
        {
            Notice(outcome switch
            {
                LegalizationTimeout => "PKHeX ran out of time. No draft changes were made.",
                LegalizationHaX => "The best available result is still illegal. No draft changes were made.",
                _ => "PKHeX didn’t find a legal fix in this attempt. No draft changes were made."
            }, Severity.Warning);
            return;
        }

        var verified = AppService.GetLegalityAnalysis(success.Pokemon, target.IsParty);
        if (success.Pokemon is not PK9 || !verified.Parsed || !verified.Valid)
        {
            Notice("The candidate didn’t pass a fresh legality check. No draft changes were made.", Severity.Warning);
            return;
        }

        preview = LegalityAssistantPreview.Compare(target.Original, success.Pokemon, keepShiny, keepLocation);
        if (preview.Conflicts.Count > 0)
        {
            Notice($"This fix would change {string.Join(", ", preview.Conflicts)}. It can’t be applied with these constraints.", Severity.Warning);
        }
        else if (preview.Changes.IsEmpty)
        {
            Notice("PKHeX didn’t report any field changes to apply.", Severity.Info);
        }
    }

    private async Task ApplyAsync()
    {
        if (!IsBusy && preview is { CanApply: true } result && IsCurrent())
        {
            ClearResult();
            await OnApply.InvokeAsync(result.Candidate);
            Notice("Applied to your editor draft. Use Save to keep the changes.", Severity.Success);
        }
        else
        {
            ClearResult();
            Notice("That preview is no longer current. Ask again to review a new fix.", Severity.Info);
        }
    }

    private void Notice(string message, Severity severity)
    {
        notice = message;
        noticeSeverity = severity;
    }

    private void ClearResult()
    {
        draft = null;
        explanation = null;
        notice = null;
        preview = null;
    }

    private void TurnOff()
    {
        enabled = false;
        operation?.Cancel();
        prompt = null;
        ClearResult();
    }

    public void Dispose() => operation?.Cancel();
}
