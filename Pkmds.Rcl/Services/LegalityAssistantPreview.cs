using Pkmds.Core.LegalityAssistant;

namespace Pkmds.Rcl.Services;

internal sealed record LegalityAssistantPreview(PKM Candidate, LegalizationChanges Changes, IReadOnlyList<string> Conflicts)
{
    public bool CanApply => Conflicts.Count == 0 && !Changes.IsEmpty;

    internal static LegalityAssistantRequest BuildRequest(string prompt, GameVersion game, PKM pokemon, LegalityAnalysis analysis)
    {
        // Do not use localized reports or diffs here. They can include personal fields.
        var findings = analysis.Results
            .Where(result => result.Judgement is PKHexSeverity.Invalid or PKHexSeverity.Fishy)
            .Select(result => $"{result.Identifier}_{result.Result}")
            .Concat(GetMoveCodes(analysis.Info.Moves, "Move"))
            .Concat(GetMoveCodes(analysis.Info.Relearn, "Relearn"))
            .Distinct()
            .Take(LegalityAssistantRequest.MaxFindings)
            .ToArray();

        return new(prompt, game == GameVersion.SL ? "Scarlet" : "Violet", pokemon.Species, pokemon.Form, pokemon.IsShiny,
            !analysis.Valid
                ? "invalid"
                : findings.Length == 0
                    ? "valid"
                    : "warnings",
            findings);
    }

    internal static LegalityAssistantPreview Compare(PKM original, PKM candidate, bool keepShiny, bool keepLocation)
    {
        var conflicts = new List<string>();
        if (original.Species != candidate.Species || original.Form != candidate.Form)
        {
            conflicts.Add("species or form");
        }

        if (keepShiny && original.IsShiny != candidate.IsShiny)
        {
            conflicts.Add("shininess");
        }

        if (keepLocation && (original.Version != candidate.Version || original.MetLocation != candidate.MetLocation))
        {
            conflicts.Add("met location or origin game");
        }

        return new(candidate, PkmDiffer.Diff(original, candidate), conflicts);
    }

    private static List<string> GetMoveCodes(ReadOnlySpan<MoveResult> moves, string kind)
    {
        var findings = new List<string>();
        for (var i = 0; i < moves.Length; i++)
        {
            if (!moves[i].Valid)
            {
                findings.Add($"{kind}{i + 1}_{moves[i].Info.Method}");
            }
        }

        return findings;
    }
}

internal sealed class LegalityAssistantDraft(PKM source, SaveFile save, (SelectedPokemonType Type, int Party, int Box, int Slot) slot)
{
    public PKM Original { get; } = source.Clone();
    public bool IsParty => slot.Type == SelectedPokemonType.Party;

    public bool IsCurrent(PKM? edit, SaveFile? currentSave, (SelectedPokemonType Type, int Party, int Box, int Slot) currentSlot) =>
        ReferenceEquals(source, edit) && ReferenceEquals(save, currentSave) && slot == currentSlot &&
        Original.Data.SequenceEqual(source.Data);
}
