namespace Pkmds.Tests;

public class PokeApiSpriteUrlsTests
{
    private const string VersionsBaseUrl =
        "https://sprites.pkmds.app/collections/a7a3d62bb80a654ab5e01b488659929af0077c31/pokemon/versions/";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VivillonMeadow_UsesBaseHomeFilename(bool isShiny)
    {
        var shinyPath = isShiny ? "shiny/" : string.Empty;
        PokeApiSpriteUrls.GetPokeApiHomeSpriteUrl((ushort)Species.Vivillon, 6, isShiny: isShiny)
            .Should().Be(SpriteSource.HomeBaseUrl + shinyPath + "666.png");
    }

    [Theory]
    [InlineData(GameVersion.X, "generation-vi/x-y", "png")]
    [InlineData(GameVersion.OR, "generation-vi/omega-ruby-alpha-sapphire", "png")]
    [InlineData(GameVersion.US, "generation-vii/ultra-sun-ultra-moon", "gif")]
    [InlineData(GameVersion.VL, "generation-ix/scarlet-violet", "webp")]
    [InlineData(GameVersion.ZA, "generation-ix/legends-za", "webp")]
    public void VivillonMeadow_UsesBaseGameFilename(GameVersion version, string directory, string extension)
    {
        foreach (var isShiny in new[] { false, true })
        {
            var shinyPath = isShiny ? "shiny/" : string.Empty;
            PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Vivillon, 6,
                    isShiny: isShiny, version: version)
                .Should().Be(VersionsBaseUrl + directory + "/" + shinyPath + "666." + extension);
        }
    }

    [Theory]
    [InlineData(GameVersion.XY, "generation-vi/x-y", "png", "-red", "-red")]
    [InlineData(GameVersion.ORAS, "generation-vi/omega-ruby-alpha-sapphire", "png", "-red", "")]
    [InlineData(GameVersion.SN, "generation-vii/ultra-sun-ultra-moon", "gif", "", "")]
    [InlineData(GameVersion.USUM, "generation-vii/ultra-sun-ultra-moon", "gif", "", "")]
    [InlineData(GameVersion.SL, "generation-ix/scarlet-violet", "webp", "", "")]
    [InlineData(GameVersion.VL, "generation-ix/scarlet-violet", "webp", "", "")]
    [InlineData(GameVersion.SV, "generation-ix/scarlet-violet", "webp", "", "")]
    [InlineData(GameVersion.ZA, "generation-ix/legends-za", "webp", "", "")]
    public void FlowerForms_UseTheSelectedGameSetsFilenames(
        GameVersion version, string directory, string extension, string normalSuffix, string shinySuffix)
    {
        foreach (var species in new[] { Species.Flabébé, Species.Floette, Species.Florges })
        {
            foreach (var isShiny in new[] { false, true })
            {
                var shinyPath = isShiny ? "shiny/" : string.Empty;
                var gameBase = $"{VersionsBaseUrl}{directory}/{shinyPath}{(ushort)species}";
                var redSuffix = isShiny ? shinySuffix : normalSuffix;
                PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)species, 0, isShiny: isShiny, version: version)
                    .Should().Be($"{gameBase}{redSuffix}.{extension}");
                PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)species, 1, isShiny: isShiny, version: version)
                    .Should().Be($"{gameBase}-yellow.{extension}");
                PokeApiSpriteUrls.GetPokeApiHomeSpriteUrl((ushort)species, 0, isShiny: isShiny)
                    .Should().Be($"{SpriteSource.HomeBaseUrl}{shinyPath}{(ushort)species}-red.png");
            }
        }
    }

    [Theory]
    [InlineData(GameVersion.SW)]
    [InlineData(GameVersion.SH)]
    [InlineData(GameVersion.SWSH)]
    public void SwordShieldZygarde50PowerConstruct_UsesShared50PercentArtwork(GameVersion version)
    {
        const ushort species = (ushort)Species.Zygarde;
        foreach (var isShiny in new[] { false, true })
        {
            var shinyPath = isShiny ? "shiny/" : string.Empty;
            var gameBase = $"{VersionsBaseUrl}generation-viii/sword-shield/{shinyPath}";
            PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(species, 3, isShiny: isShiny, version: version)
                .Should().Be(gameBase + "718.webp");
            PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(species, 2, isShiny: isShiny, version: version)
                .Should().Be(gameBase + "10118.webp");
            PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(species, 4, isShiny: isShiny, version: version)
                .Should().Be(gameBase + "10120.webp");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Zygarde50PowerConstruct_KeepsDedicatedArtworkInOtherSets(bool isShiny)
    {
        const ushort species = (ushort)Species.Zygarde;
        var shinyPath = isShiny ? "shiny/" : string.Empty;
        PokeApiSpriteUrls.GetPokeApiHomeSpriteUrl(species, 3, isShiny: isShiny)
            .Should().Be($"{SpriteSource.HomeBaseUrl}{shinyPath}10119.png");
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(species, 3, isShiny: isShiny, version: GameVersion.ZA)
            .Should().Be($"{VersionsBaseUrl}generation-ix/legends-za/{shinyPath}10119.webp");
    }

    [Theory]
    [InlineData(GameVersion.SH, "generation-viii/sword-shield")]
    [InlineData(GameVersion.SV, "generation-ix/scarlet-violet")]
    public void Alcremie_UsesBaseGameFilenameForDefaultCreamAndSweet(GameVersion version, string directory)
    {
        const ushort species = (ushort)Species.Alcremie;
        foreach (var isShiny in new[] { false, true })
        {
            var shinyPath = isShiny ? "shiny/" : string.Empty;
            var gameBase = $"{VersionsBaseUrl}{directory}/{shinyPath}";
            PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(species, 0, 0, isShiny, version: version)
                .Should().Be(gameBase + "869.webp");
            PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(species, 0, 1, isShiny, version: version)
                .Should().Be(gameBase + "869-vanilla-cream-berry-sweet.webp");
            PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(species, 1, 0, isShiny, version: version)
                .Should().Be(gameBase + "869-ruby-cream-strawberry-sweet.webp");
            PokeApiSpriteUrls.GetPokeApiHomeSpriteUrl(species, 0, 0, isShiny)
                .Should().Be($"{SpriteSource.HomeBaseUrl}{shinyPath}869-vanilla-cream-strawberry-sweet.png");
        }
    }

    [Theory]
    [InlineData(GameVersion.SH, "generation-viii/sword-shield", "webp")]
    [InlineData(GameVersion.SV, "generation-ix/scarlet-violet", "webp")]
    public void TeaPokemon_ResolvePhonyAndAntiqueGameSprites(GameVersion version, string directory, string extension)
    {
        foreach (var species in new[] { (ushort)Species.Sinistea, (ushort)Species.Polteageist })
        {
            foreach (var isShiny in new[] { false, true })
            {
                var shinyPath = isShiny ? "shiny/" : string.Empty;
                var gameBase = $"{VersionsBaseUrl}{directory}/{shinyPath}{species}";
                PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(species, 0, isShiny: isShiny, version: version)
                    .Should().Be($"{gameBase}.{extension}");
                PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(species, 1, isShiny: isShiny, version: version)
                    .Should().Be($"{gameBase}-antique.{extension}");
                PokeApiSpriteUrls.GetPokeApiHomeSpriteUrl(species, 1, isShiny: isShiny).Should().BeNull();
            }
        }
    }

    [Fact]
    public void AlcremieAndAntiqueTea_ReturnNoUrlWhenTheSelectedGameHasNoArtwork()
    {
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Alcremie, version: GameVersion.ZA).Should().BeNull();
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Sinistea, 1, version: GameVersion.ZA)
            .Should().BeNull();
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Polteageist, 1, version: GameVersion.ZA)
            .Should().BeNull();
    }

    [Theory]
    [InlineData(GameVersion.B)]
    [InlineData(GameVersion.W)]
    [InlineData(GameVersion.BW)]
    [InlineData(GameVersion.B2)]
    [InlineData(GameVersion.W2)]
    [InlineData(GameVersion.B2W2)]
    [InlineData(GameVersion.Gen5)]
    public void Gen5RejectsLaterSpeciesAndLaterForms(GameVersion version)
    {
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Alcremie, 1, 1, version: version).Should().BeNull();
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Sinistea, version: version).Should().BeNull();
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Polteageist, 1, version: version).Should().BeNull();
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Zygarde, 5, isShiny: true, version: version)
            .Should().BeNull();
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Charizard, 1, version: version).Should().BeNull();
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Basculin, 2, version: version).Should().BeNull();
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Arceus, 17, version: version).Should().BeNull();
    }

    [Theory]
    [InlineData(GameVersion.B, false)]
    [InlineData(GameVersion.W, false)]
    [InlineData(GameVersion.BW, false)]
    [InlineData(GameVersion.B2, true)]
    [InlineData(GameVersion.W2, true)]
    [InlineData(GameVersion.B2W2, true)]
    [InlineData(GameVersion.Gen5, true)]
    public void Gen5KeepsAuthenticFormsInTheGamesTheyAppearedIn(GameVersion version, bool hasSequelForms)
    {
        const string gen5 = VersionsBaseUrl + "generation-v/black-white/";
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Basculin, 1, version: version)
            .Should().Be(gen5 + "10016.png");
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Unown, 27, isShiny: true, version: version)
            .Should().Be(gen5 + "shiny/201-question.png");
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Tornadus, 1, isShiny: true, version: version)
            .Should().Be(hasSequelForms ? gen5 + "shiny/10019.png" : null);
    }

    [Theory]
    [InlineData(Species.Poipole)]
    [InlineData(Species.Naganadel)]
    [InlineData(Species.Stakataka)]
    [InlineData(Species.Blacephalon)]
    [InlineData(Species.Zeraora)]
    public void UsumSpecies_KeepTheirGameSpriteUrls(Species species)
    {
        foreach (var isShiny in new[] { false, true })
        {
            var shinyPath = isShiny ? "shiny/" : string.Empty;
            PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)species, isShiny: isShiny, version: GameVersion.US)
                .Should().Be($"{VersionsBaseUrl}generation-vii/ultra-sun-ultra-moon/{shinyPath}{(ushort)species}.gif");
            PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)species, isShiny: isShiny, version: GameVersion.SH)
                .Should().Be($"{VersionsBaseUrl}generation-viii/sword-shield/{shinyPath}{(ushort)species}.webp");
            PokeApiSpriteUrls.GetPokeApiHomeSpriteUrl((ushort)species, isShiny: isShiny)
                .Should().Be($"{SpriteSource.HomeBaseUrl}{shinyPath}{(ushort)species}.png");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegendArceus_UsesNormalArtworkInSelectedSet(bool isShiny)
    {
        var pokemon = new PA8 { Species = (ushort)Species.Arceus, Form = 18 };
        pokemon.SetIsShiny(isShiny);
        var shinyPath = isShiny ? "shiny/" : string.Empty;

        PokeApiSpriteUrls.GetPokeApiHomeSpriteUrl(pokemon.Species, pokemon.Form, isShiny: isShiny)
            .Should().Be(SpriteSource.HomeBaseUrl + shinyPath + "493.png");
        ImageHelper.GetPokemonGameSpriteUrl(pokemon, GameVersion.PLA)
            .Should().Be(VersionsBaseUrl + "generation-viii/legends-arceus/" + shinyPath + "493.webp");
        pokemon.Form.Should().Be(18);
    }

    [Theory]
    [InlineData((byte)9, "fire")]
    [InlineData((byte)17, "fairy")]
    public void TypedArceus_KeepsItsOwnArtwork(byte form, string suffix)
    {
        foreach (var isShiny in new[] { false, true })
        {
            var shinyPath = isShiny ? "shiny/" : string.Empty;
            PokeApiSpriteUrls.GetPokeApiHomeSpriteUrl((ushort)Species.Arceus, form, isShiny: isShiny)
                .Should().Be(SpriteSource.HomeBaseUrl + shinyPath + $"493-{suffix}.png");
            PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Arceus, form,
                    isShiny: isShiny, version: GameVersion.PLA)
                .Should().Be(VersionsBaseUrl + "generation-viii/legends-arceus/" + shinyPath + $"493-{suffix}.webp");
        }
    }

    [Fact]
    public void UnsupportedArceusForm_StillReturnsNull()
    {
        PokeApiSpriteUrls.GetPokeApiHomeSpriteUrl((ushort)Species.Arceus, 19).Should().BeNull();
        PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl((ushort)Species.Arceus, 19, version: GameVersion.PLA)
            .Should().BeNull();
    }

    [Theory]
    [InlineData(GameVersion.OR, "generation-vi/omega-ruby-alpha-sapphire/25.png")]
    [InlineData(GameVersion.US, "generation-vii/ultra-sun-ultra-moon/25.gif")]
    [InlineData(GameVersion.GP, "generation-vii/lets-go-pikachu-lets-go-eevee/25.gif")]
    [InlineData(GameVersion.SW, "generation-viii/sword-shield/25.webp")]
    [InlineData(GameVersion.PLA, "generation-viii/legends-arceus/25.webp")]
    [InlineData(GameVersion.BD, "generation-viii/brilliant-diamond-shining-pearl/25.webp")]
    [InlineData(GameVersion.SL, "generation-ix/scarlet-violet/25.webp")]
    [InlineData(GameVersion.ZA, "generation-ix/legends-za/25.webp")]
    public void GetPokeApiVersionSpriteUrl_UsesCurrentSetPathAndFormat(
        GameVersion version, string expectedPath)
    {
        // Act
        var result = PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(
            (ushort)Species.Pikachu, version: version);

        // Assert
        result.Should().Be(VersionsBaseUrl + expectedPath);
    }

    [Theory]
    [InlineData(GameVersion.USUM, "generation-vii/ultra-sun-ultra-moon/25.gif")]
    [InlineData(GameVersion.GG, "generation-vii/lets-go-pikachu-lets-go-eevee/25.gif")]
    [InlineData(GameVersion.SWSH, "generation-viii/sword-shield/25.webp")]
    [InlineData(GameVersion.BDSP, "generation-viii/brilliant-diamond-shining-pearl/25.webp")]
    [InlineData(GameVersion.SV, "generation-ix/scarlet-violet/25.webp")]
    public void GetPokeApiVersionSpriteUrl_SupportsGroupedVersions(
        GameVersion version, string expectedPath)
    {
        // Act
        var result = PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(
            (ushort)Species.Pikachu, version: version);

        // Assert
        result.Should().Be(VersionsBaseUrl + expectedPath);
    }

    [Theory]
    [InlineData(GameVersion.Gen1, "generation-i/red-blue/transparent/25.png")]
    [InlineData(GameVersion.Gen2, "generation-ii/gold/transparent/25.png")]
    [InlineData(GameVersion.GSC, "generation-ii/gold/transparent/25.png")]
    public void GetPokeApiVersionSpriteUrl_UsesTransparentVariantForEarlyGenerationGroups(
        GameVersion version, string expectedPath)
    {
        // Act
        var result = PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(
            (ushort)Species.Pikachu, version: version);

        // Assert
        result.Should().Be(VersionsBaseUrl + expectedPath);
    }

    [Theory]
    [InlineData(GameVersion.Gen4, "generation-iv/diamond-pearl/female/25.png")]
    [InlineData(GameVersion.Gen5, "generation-v/black-white/female/25.png")]
    [InlineData(GameVersion.Gen6, "generation-vi/x-y/female/25.png")]
    [InlineData(GameVersion.Gen7, "generation-vii/ultra-sun-ultra-moon/female/25.gif")]
    public void GetPokeApiVersionSpriteUrl_UsesFemaleVariantForLaterGenerationGroups(
        GameVersion version, string expectedPath)
    {
        // Act
        var result = PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(
            (ushort)Species.Pikachu, gender: (byte)Gender.Female, version: version);

        // Assert
        result.Should().Be(VersionsBaseUrl + expectedPath);
    }

    [Theory]
    [InlineData(GameVersion.GP, "generation-vii/lets-go-pikachu-lets-go-eevee/shiny/female/25.gif")]
    [InlineData(GameVersion.BD, "generation-viii/brilliant-diamond-shining-pearl/shiny/female/25.webp")]
    [InlineData(GameVersion.SL, "generation-ix/scarlet-violet/shiny/female/25.webp")]
    [InlineData(GameVersion.ZA, "generation-ix/legends-za/shiny/female/25.webp")]
    public void GetPokeApiVersionSpriteUrl_UsesAvailableShinyFemaleVariant(
        GameVersion version, string expectedPath)
    {
        // Act
        var result = PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(
            (ushort)Species.Pikachu, isShiny: true, gender: (byte)Gender.Female, version: version);

        // Assert
        result.Should().Be(VersionsBaseUrl + expectedPath);
    }

    [Fact]
    public void GetPokeApiVersionSpriteUrl_UnsupportedVersion_ReturnsNull()
    {
        // Act
        var result = PokeApiSpriteUrls.GetPokeApiVersionSpriteUrl(
            (ushort)Species.Pikachu, version: GameVersion.GO);

        // Assert
        result.Should().BeNull();
    }
}
