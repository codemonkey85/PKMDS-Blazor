namespace Pkmds.Core.Utilities;

/// <summary>
/// Non-identifying format and storage checks for a bug report, not a ROM hack detector.
/// </summary>
public sealed record SaveReportDiagnostics(
    bool FromOriginalUpload,
    int? OriginalByteCount,
    bool? ChecksumsValid,
    bool HasHeader,
    bool HasFooter,
    int? PartyCount,
    int InvalidNatureSlots,
    int OutOfRangeIdSlots,
    int UnreadableSlots)
{
    public static SaveReportDiagnostics Capture(SaveFile save, bool fromOriginalUpload, int? originalByteCount)
    {
        var partyCount = save.HasParty ? (int?)save.PartyCount : null;
        var hasNaturesAndAbilities = save.Generation >= 3;
        var invalidNatureSlots = 0;
        var outOfRangeIdSlots = 0;
        var unreadableSlots = 0;

        // Let's Go's party references box slots, so the box scan already covers those Pokémon.
        if (save is not SAV7b)
        {
            var readablePartyCount = Math.Clamp(partyCount.GetValueOrDefault(), 0, 6);
            for (var slot = 0; slot < readablePartyCount; slot++)
            {
                InspectSlot(isParty: true, 0, slot);
            }
        }

        if (save.HasBox)
        {
            for (var box = 0; box < save.BoxCount; box++)
            {
                for (var slot = 0; slot < save.BoxSlotCount; slot++)
                {
                    InspectSlot(isParty: false, box, slot);
                }
            }
        }

        return new SaveReportDiagnostics(fromOriginalUpload, originalByteCount, ReadChecksumStatus(save),
            save.Metadata.HasHeader, save.Metadata.HasFooter, partyCount,
            invalidNatureSlots, outOfRangeIdSlots, unreadableSlots);

        void InspectSlot(bool isParty, int box, int slot)
        {
            try
            {
                var pk = isParty ? save.GetPartySlotAtIndex(slot) : save.GetBoxSlotAtIndex(box, slot);
                if (pk.Species == 0)
                {
                    return;
                }

                var invalidNature = hasNaturesAndAbilities &&
                                    (pk.Nature >= Nature.Random || pk.StatAlignment >= Nature.Random);
                // PKHeX returns -1 for the non-existent ability field in Gen 1 and 2.
                var invalidAbility = hasNaturesAndAbilities && (uint)pk.Ability > (uint)save.MaxAbilityID;
                var outOfRangeId = pk.Species > save.MaxSpeciesID || (uint)pk.HeldItem > (uint)save.MaxItemID ||
                                   invalidAbility || pk.Move1 > save.MaxMoveID ||
                                   pk.Move2 > save.MaxMoveID || pk.Move3 > save.MaxMoveID || pk.Move4 > save.MaxMoveID;
                if (invalidNature)
                {
                    invalidNatureSlots++;
                }

                if (outOfRangeId)
                {
                    outOfRangeIdSlots++;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidOperationException)
            {
                unreadableSlots++;
            }
        }
    }

    private static bool? ReadChecksumStatus(SaveFile save)
    {
        try
        {
            return save.ChecksumsValid;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            // PKHeX's checksum readers assume their backing blocks exist. A blank Gen 3 save,
            // for example, has parsed storage but no serialized sectors to checksum.
            return null;
        }
    }
}
