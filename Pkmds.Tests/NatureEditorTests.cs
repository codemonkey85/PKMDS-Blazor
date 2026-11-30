namespace Pkmds.Tests;

[Collection("Sequential")]
public sealed class NatureEditorTests
{
    [Fact]
    public async Task MainTab_InvalidBlack2Nature_RendersWithoutChangingThePokemon()
    {
        var save = BlankSaveFile.Get(GameVersion.B2, "TEST", LanguageID.English);
        LocalizeUtil.InitializeStrings(GameLanguage.DefaultLanguage, save);
        var state = new TestAppState { SaveFile = save };
        var refresh = new TestRefreshService();
        var service = new AppService(state, refresh, new LegalizationService(state));
        await using var context = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        context.Render<MudPopoverProvider>();
        var pokemon = new PK5
        {
            Species = (ushort)Species.Lucario,
            Nature = (Nature)26,
            Version = GameVersion.B2,
        };

        var editor = context.Render<MainTab>(parameters => parameters.Add(component => component.Pokemon, pokemon));

        var nature = editor.FindComponent<AutocompleteSelect<Nature>>();
        nature.WaitForAssertion(() => nature.Find("input").GetAttribute("value").Should().Be("Unknown nature (26)"));
        pokemon.Nature.Should().Be((Nature)26);
    }
}
