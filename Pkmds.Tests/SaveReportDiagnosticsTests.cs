namespace Pkmds.Tests;

public sealed class SaveReportDiagnosticsTests
{
    [Fact]
    public void Capture_Black2WithValidChecksums_CountsOutOfRangeValuesWithoutEditing()
    {
        var save = BlankSaveFile.Get(GameVersion.B2, "TEST", LanguageID.English);
        save.SetPartySlotAtIndex(new PK5
        {
            Species = (ushort)Species.Lucario,
            Nature = (Nature)255,
            Version = GameVersion.B2,
        }, 0, EntityImportSettings.None);
        save.SetBoxSlotAtIndex(new PK5
        {
            Species = (ushort)Species.Riolu,
            Nature = Nature.Random,
            Move1 = ushort.MaxValue,
            Version = GameVersion.B2,
        }, 0, 0, EntityImportSettings.None);
        save.SetBoxSlotAtIndex(new PK5
        {
            Species = (ushort)Species.Lucario,
            Nature = Nature.Quirky,
            Version = GameVersion.B2,
        }, 0, 1, EntityImportSettings.None);
        var bytes = save.Write().ToArray();
        var original = new SAV5B2W2((byte[])bytes.Clone());

        var diagnostics = SaveReportDiagnostics.Capture(original, fromOriginalUpload: true, bytes.Length);

        diagnostics.Should().Be(new SaveReportDiagnostics(
            FromOriginalUpload: true, OriginalByteCount: bytes.Length, ChecksumsValid: true,
            HasHeader: false, HasFooter: false, PartyCount: 1, InvalidNatureSlots: 2,
            OutOfRangeIdSlots: 1, UnreadableSlots: 0));
        original.Data.ToArray().Should().Equal(bytes);
        original.GetBoxSlotAtIndex(0, 0).ChecksumValid.Should().BeTrue();
    }

    [Fact]
    public void Capture_BlankEmeraldWithOverReportedPartyCount_KeepsCountWithoutChecksums()
    {
        var save = new SAV3E();
        save.LargeBlock.PartyCount = 187;

        var diagnostics = SaveReportDiagnostics.Capture(save, fromOriginalUpload: false, originalByteCount: null);

        diagnostics.PartyCount.Should().Be(187);
        diagnostics.UnreadableSlots.Should().Be(0);
        diagnostics.OriginalByteCount.Should().BeNull();
        diagnostics.ChecksumsValid.Should().BeNull();
    }
}
