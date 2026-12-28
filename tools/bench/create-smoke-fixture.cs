#!/usr/bin/env dotnet-run
#:property PublishAot=false
#:project ../../Pkmds.Core/Pkmds.Core.csproj

using System.Text.Json;
using PKHeX.Core;

// Never feed personal save files or storage into hosted smoke tests.
var save = new SAV7SM
{
    OT = "SMOKE",
    Version = GameVersion.SN,
    Language = (int)LanguageID.English,
    Money = 500,
};
var pokemon = new PK7
{
    Species = 25,
    Nickname = "SMOKE",
    Language = save.Language,
    Version = save.Version,
    OriginalTrainerName = save.OT,
};
pokemon.RefreshChecksum();
// Keep the editor empty so it doesn't request a hosted sprite.
// PKHeX.Core's blank Gen 7 constructor omits the footer marker used by
// SaveUtil. Match ApplicationBenchmarkFixtures.CreateSave.
"FEEB"u8.CopyTo(save.Data[^0x1F0..]);
var bytes = new byte[pokemon.SIZE_STORED];
pokemon.WriteDecryptedDataStored(bytes);
var emptySave = save.Write().ToArray();
// Separate populated copy for the offline editor interaction benchmark.
foreach (var (slot, species) in new[] { (0, Species.Latios), (1, Species.Pikachu), (2, Species.Eevee) })
{
    var entry = pokemon.Clone();
    entry.Species = (ushort)species;
    entry.Move1 = (ushort)Move.Tackle;
    entry.EXP = 125000;
    entry.RefreshChecksum();
    save.SetBoxSlotAtIndex(entry, 0, slot);
}
Directory.CreateDirectory("measurements");
File.WriteAllText("measurements/smoke-fixture.json", JsonSerializer.Serialize(new
{
    save = emptySave,
    editor = save.Write().ToArray(),
    pokemon = bytes
}));
