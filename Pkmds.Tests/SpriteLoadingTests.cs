namespace Pkmds.Tests;

public class SpriteLoadingTests
{
    [Fact]
    public async Task SlotErrorRestoresFallbackAndRemovesPreviousSuccess()
    {
        var state = new TestAppState { IsHaXEnabled = true };
        var refresh = new TestRefreshService();
        var service = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        var pokemon = new PK9 { Species = (ushort)Species.Pikachu, Gender = 0 };
        var url = ImageHelper.GetPokemonHighResSpriteUrl(pokemon, SpriteStyle.Home, GameVersion.Any, false)!;
        PokemonSlotComponent.MarkHighResLoaded(url);
        try
        {
            var cut = ctx.Render<PokemonSlotComponent>(p => p
                .Add(c => c.SlotNumber, 0)
                .Add(c => c.Pokemon, pokemon)
                .Add(c => c.OnSlotClick, EventCallback.Empty)
                .Add(c => c.GetClassFunction, () => string.Empty));

            cut.Find("object.pkm-sprite").GetAttribute("style").Should().Be("display:none");
            cut.Find("img.pkm-sprite-hires").GetAttribute("crossorigin").Should().Be("anonymous");
            AssertCorsPrecedesSource(cut.Find("img.pkm-sprite-hires").OuterHtml);
            await cut.Find("img.pkm-sprite-hires").TriggerEventAsync("onerror", EventArgs.Empty);

            cut.Find("object.pkm-sprite").GetAttribute("style").Should().NotBe("display:none");
            cut.Find("img.pkm-sprite-hires").ClassList.Should().NotContain("pkm-sprite-hires--loaded");
            PokemonSlotComponent.IsHighResLoaded(url).Should().BeFalse();
        }
        finally
        {
            PokemonSlotComponent.MarkHighResFailed(url);
        }
    }

    [Fact]
    public async Task TradeSlotSwitchingGamesWaitsForTheNewUrlAndHandlesUnavailableVersions()
    {
        var state = new TestAppState { IsHaXEnabled = true, SpriteStyle = SpriteStyle.Game };
        var refresh = new TestRefreshService();
        var service = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        var pokemon = new PK9 { Species = (ushort)Species.Pikachu, Gender = 0 };
        var cut = ctx.Render<TradeSlot>(p => p
            .Add(c => c.Pokemon, pokemon)
            .Add(c => c.OwnerVersion, GameVersion.SL));
        var oldUrl = cut.Find("img.pkm-sprite-hires").GetAttribute("src")!;
        AssertCorsPrecedesSource(cut.Find("img.pkm-sprite-hires").OuterHtml);
        var newUrl = ImageHelper.GetPokemonGameSpriteUrl(pokemon, GameVersion.SW)!;
        PokemonSlotComponent.MarkHighResFailed(newUrl);
        try
        {
            await cut.Find("img.pkm-sprite-hires").TriggerEventAsync("onload", EventArgs.Empty);
            cut.Find("object.pkm-sprite").GetAttribute("style").Should().Be("display:none");

            cut.Render(p => p.Add(c => c.OwnerVersion, GameVersion.SW));
            cut.Find("img.pkm-sprite-hires").GetAttribute("src").Should().Be(newUrl);
            cut.Find("object.pkm-sprite").GetAttribute("style").Should().NotBe("display:none");
            await cut.Find("img.pkm-sprite-hires").TriggerEventAsync("onload", EventArgs.Empty);
            await cut.Find("img.pkm-sprite-hires").TriggerEventAsync("onerror", EventArgs.Empty);
            cut.Find("object.pkm-sprite").GetAttribute("style").Should().NotBe("display:none");

            cut.Render(p => p.Add(c => c.OwnerVersion, GameVersion.GO));
            cut.FindAll("img.pkm-sprite-hires").Should().BeEmpty();
            cut.Find("object.pkm-sprite").GetAttribute("style").Should().NotBe("display:none");
        }
        finally
        {
            PokemonSlotComponent.MarkHighResFailed(oldUrl);
            PokemonSlotComponent.MarkHighResFailed(newUrl);
        }
    }

    [Fact]
    public async Task EmbeddedSlotKeepsBundledSpriteWithoutExternalOverlay()
    {
        var state = new TestAppState { IsHaXEnabled = true };
        var refresh = new TestRefreshService();
        var service = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/?host=test");
        var cut = ctx.Render<PokemonSlotComponent>(p => p
            .Add(c => c.SlotNumber, 0)
            .Add(c => c.Pokemon, new PK9 { Species = (ushort)Species.Pikachu })
            .Add(c => c.OnSlotClick, EventCallback.Empty)
            .Add(c => c.GetClassFunction, () => string.Empty));

        cut.FindAll("img.pkm-sprite-hires").Should().BeEmpty();
        cut.Find("object.pkm-sprite").GetAttribute("data").Should().StartWith("_content/Pkmds.Rcl/sprites/");
    }

    [Theory]
    [InlineData(GameVersion.X, "pkm-sprite-hires--gen6")]
    [InlineData(GameVersion.Y, "pkm-sprite-hires--gen6")]
    [InlineData(GameVersion.XY, "pkm-sprite-hires--gen6")]
    [InlineData(GameVersion.Gen6, "pkm-sprite-hires--gen6")]
    [InlineData(GameVersion.OR, "pkm-sprite-hires--gen6")]
    [InlineData(GameVersion.AS, "pkm-sprite-hires--gen6")]
    [InlineData(GameVersion.ORAS, "pkm-sprite-hires--gen6")]
    [InlineData(GameVersion.ORASDEMO, "pkm-sprite-hires--gen6")]
    [InlineData(GameVersion.SN, "pkm-sprite-hires--md")]
    [InlineData(GameVersion.US, "pkm-sprite-hires--md")]
    [InlineData(GameVersion.USUM, "pkm-sprite-hires--md")]
    [InlineData(GameVersion.GG, "pkm-sprite-hires--md")]
    [InlineData(GameVersion.BU, "pkm-sprite-hires--gen1")]
    [InlineData(GameVersion.RB, "pkm-sprite-hires--gen1")]
    [InlineData(GameVersion.YW, "pkm-sprite-hires--gen1")]
    [InlineData(GameVersion.Gen1, "pkm-sprite-hires--gen1")]
    [InlineData(GameVersion.C, "pkm-sprite-hires--lg")]
    public async Task TradeSpriteScaleFollowsOwningGameAndResetsForHome(GameVersion ownerVersion, string sizeClass)
    {
        // Slot B must use its own game even when Slot A is from another generation.
        var state = new TestAppState
        {
            IsHaXEnabled = true,
            SpriteStyle = SpriteStyle.Game,
            SaveFile = new SAV9SV()
        };
        var refresh = new TestRefreshService();
        var service = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        var cut = ctx.Render<TradeSlot>(p => p
            .Add(c => c.Pokemon, new PK9 { Species = (ushort)Species.Pikachu })
            .Add(c => c.OwnerVersion, ownerVersion));

        cut.Find("img.pkm-sprite-hires").ClassList.Should().Contain(sizeClass);

        state.SpriteStyle = SpriteStyle.Home;
        cut.Render(p => p.Add(c => c.OwnerVersion, ownerVersion));
        cut.Find("img.pkm-sprite-hires").ClassList.Should().NotContain("pkm-sprite-hires--gen1")
            .And.NotContain("pkm-sprite-hires--gen6")
            .And.NotContain("pkm-sprite-hires--md")
            .And.NotContain("pkm-sprite-hires--lg");
    }

    [Theory]
    [InlineData(SpriteStyle.Game)]
    [InlineData(SpriteStyle.Home)]
    public async Task AllBoxesUsesStillSpritesForBothStyles(SpriteStyle style)
    {
        var save = new SAV7USUM { Version = GameVersion.US };
        var pokemon = new PK7 { Species = (ushort)Species.Decidueye };
        save.SetBoxSlotAtIndex(pokemon, 0, 0, EntityImportSettings.None);
        var state = new TestAppState { IsHaXEnabled = true, SpriteStyle = style, SaveFile = save };
        var refresh = new TestRefreshService();
        var service = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        var provider = ctx.Render<MudDialogProvider>();
        var dialogs = ctx.Services.GetRequiredService<IDialogService>();
        await provider.InvokeAsync(() => dialogs.ShowAsync<BoxListDialog>("All Boxes"));
        var overview = provider.FindComponent<BoxListDialog>();
        await overview.InvokeAsync(() => overview.Instance.SetVisibleBoxes([0]));

        provider.WaitForAssertion(() =>
        {
            var bundled = overview.Find("img.pkm-sprite");
            bundled.GetAttribute("src").Should().Be(ImageHelper.GetPokemonSpriteFilename(pokemon));
            overview.FindAll("object.pkm-sprite").Should().BeEmpty();
            if (style == SpriteStyle.Game)
            {
                bundled.GetAttribute("style").Should().NotBe("display:none");
                overview.FindAll("img.pkm-sprite-hires").Should().BeEmpty();
            }
            else
            {
                var homeUrl = ImageHelper.GetPokemonHighResSpriteUrl(pokemon, SpriteStyle.Home, save.Version, false);
                overview.Find("img.pkm-sprite-hires").GetAttribute("src").Should().Be(homeUrl).And.EndWith(".png");
            }

            state.SpriteStyle.Should().Be(style);
        });
    }

    [Fact]
    public async Task OverviewKeepsSpriteAndItemFallbacksWithPlainImages()
    {
        var pokemon = new PK7 { Species = (ushort)Species.Pikachu, HeldItem = 1 };
        var state = new TestAppState { IsHaXEnabled = true, SpriteStyle = SpriteStyle.Game };
        var refresh = new TestRefreshService();
        var service = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        var cut = ctx.Render<PokemonSlotComponent>(p => p
            .Add(slot => slot.SlotNumber, 0)
            .Add(slot => slot.Pokemon, pokemon)
            .Add(slot => slot.IsBoxOverview, true)
            .Add(slot => slot.OnSlotClick, EventCallback.Empty)
            .Add(slot => slot.GetClassFunction, () => string.Empty));

        cut.FindAll("object").Should().BeEmpty();
        cut.Find("img.pkm-sprite").GetAttribute("src").Should().Be(ImageHelper.GetPokemonSpriteFilename(pokemon));
        cut.Find(".held-item-icon img").GetAttribute("src").Should()
            .Be(ImageHelper.GetItemSpriteFilename(pokemon.HeldItem, pokemon.Context));

        await cut.Find("img.pkm-sprite").TriggerEventAsync("onerror", EventArgs.Empty);
        await cut.Find(".held-item-icon img").TriggerEventAsync("onerror", EventArgs.Empty);
        cut.Find("img.pkm-sprite").GetAttribute("src").Should().Be(ImageHelper.PokemonFallbackImageFileName);
        cut.Find(".held-item-icon img").GetAttribute("src").Should().Be(ImageHelper.ItemFallbackImageFileName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Gen7BoxAndPartySlotsScaleOnlyGameSprites(bool isPartySlot)
    {
        var state = new TestAppState
        {
            IsHaXEnabled = true,
            SpriteStyle = SpriteStyle.Game,
            SaveFile = new SAV7USUM { Version = GameVersion.US }
        };
        var refresh = new TestRefreshService();
        var service = new AppService(state, refresh, new LegalizationService(state));
        await using var ctx = BunitTestHelpers.CreateBunitContext(state, refresh, service);
        var pokemon = new PK7 { Species = (ushort)Species.Decidueye };
        var cut = ctx.Render<PokemonSlotComponent>(p => p
            .Add(c => c.SlotNumber, 0)
            .Add(c => c.IsPartySlot, isPartySlot)
            .Add(c => c.Pokemon, pokemon)
            .Add(c => c.OnSlotClick, EventCallback.Empty)
            .Add(c => c.GetClassFunction, () => string.Empty));

        cut.Find("img.pkm-sprite-hires").ClassList.Should().Contain("pkm-sprite-hires--md");
        cut.Find("img.pkm-sprite-hires").GetAttribute("src").Should().EndWith(".gif");
        cut.Find("object.pkm-sprite").ClassList.Should().NotContain("pkm-sprite-hires--md");

        state.SpriteStyle = SpriteStyle.Home;
        cut.Render(p => p.Add(c => c.Pokemon, pokemon));
        cut.Find("img.pkm-sprite-hires").ClassList.Should().NotContain("pkm-sprite-hires--md");
    }

    private static void AssertCorsPrecedesSource(string imageMarkup)
    {
        // Safari can cache a no-CORS request before Blazor sets a later crossorigin attribute.
        imageMarkup.Should().Contain("crossorigin=\"anonymous\"");
        imageMarkup.IndexOf("crossorigin=", StringComparison.Ordinal).Should()
            .BeLessThan(imageMarkup.IndexOf("src=", StringComparison.Ordinal));
    }
}
