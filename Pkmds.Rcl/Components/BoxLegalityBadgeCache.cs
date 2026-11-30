namespace Pkmds.Rcl.Components;

/// <summary>Reuses badge results when the overview remounts or refreshes an unchanged slot.</summary>
internal sealed class BoxLegalityBadgeCache
{
    private readonly Dictionary<(int Box, int Slot), Entry> entries = [];
    private TrainerContext context;

    public LegalityStatus GetStatus(SaveFile save, int box, int slot, PKM pokemon, Func<PKM, LegalityStatus> analyze)
    {
        // GB entities keep trainer/nickname bytes outside Data. GameCube saves
        // adapt entities using additional game-specific region flags.
        if (save.Generation <= 2 || save is SAV3Colosseum or SAV3XD)
        {
            return analyze(pokemon);
        }

        var current = new TrainerContext(save, save.Version, save.ID32, save.OT, save.Gender, save.Language,
            (save as IRegionOriginReadOnly)?.GetRegionOrigin(), ParseSettings.Settings, SaveFile.SetUpdateSettings);
        if (context != current)
        {
            entries.Clear();
            context = current;
        }

        var key = (box, slot);
        if (entries.TryGetValue(key, out var previous) && pokemon.Data.SequenceEqual(previous.Data))
        {
            return previous.Status;
        }

        var status = analyze(pokemon);
        entries[key] = new Entry(pokemon.Data.ToArray(), status);
        return status;
    }

    private readonly record struct TrainerContext(SaveFile Save, GameVersion Version, uint Id, string Name,
        byte Gender, int Language, GeoRegion3DS? Region, LegalitySettings Settings, EntityImportSettings ImportSettings);

    private readonly record struct Entry(byte[] Data, LegalityStatus Status);
}
