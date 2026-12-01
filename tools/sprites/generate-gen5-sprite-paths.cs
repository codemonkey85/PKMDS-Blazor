#!/usr/bin/env dotnet-run
#:property PublishAot=false
#:project ../../Pkmds.Core/Pkmds.Core.csproj
#:include ../shared/ToolPaths.cs

using PKHeX.Core;
using Pkmds.Core.Utilities;
using Pkmds.Tools;

if (args.Length > 1 || (args.Length == 1 && args[0] != "--verify"))
{
    Console.Error.WriteLine("Usage: dotnet run tools/sprites/generate-gen5-sprite-paths.cs -- [--verify]");
    return 1;
}

var root = ToolPaths.FindRepositoryRoot() ?? throw new DirectoryNotFoundException("PKMDS repository root not found.");
var output = Path.Combine(root, "tools", "data", "gen5-sprite-paths.txt");
const string Prefix = SpriteSource.VersionsBaseUrl + "generation-v/black-white/";
var paths = new SortedSet<string>(StringComparer.Ordinal);
var genders = new[] { Gender.Male, Gender.Female };

// Both game families share the CDN directory. Enumerate their union through the same
// URL resolver as the app, including forms that PKHeX tracks without a personal-table row.
foreach (var version in new[] { GameVersion.BW, GameVersion.B2W2 })
{
    for (ushort species = 1; species <= PersonalTable.B2W2.MaxSpeciesID; species++)
    {
        for (var form = 0; form <= byte.MaxValue; form++)
        {
            foreach (var gender in genders)
            {
                AddSprite(species, (byte)form, gender, version, isShiny: false);
                AddSprite(species, (byte)form, gender, version, isShiny: true);
            }
        }
    }
}

var generated = string.Join('\n', paths) + '\n';
if (args.Length == 0)
{
    File.WriteAllText(output, generated);
    Console.WriteLine($"Wrote {paths.Count} Gen V sprite paths to {output}.");
    return 0;
}

if (File.Exists(output) && File.ReadAllText(output).ReplaceLineEndings("\n") == generated)
{
    return 0;
}

Console.Error.WriteLine("Gen V sprite paths are stale. Run dotnet run tools/sprites/generate-gen5-sprite-paths.cs.");
return 1;

void AddSprite(ushort species, byte form, Gender gender, GameVersion version, bool isShiny)
{
    var url = PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(species, form, isShiny: isShiny, gender: (byte)gender,
        version: version);
    if (url is null)
    {
        return;
    }

    if (!url.StartsWith(Prefix, StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"Unexpected Gen V sprite URL: {url}");
    }

    paths.Add(url[Prefix.Length..]);
}
