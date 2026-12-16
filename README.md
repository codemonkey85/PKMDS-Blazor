<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/readme-header-dark.svg">
    <img alt="PKMDS — Pokémon Save Editor for Web" src="assets/readme-header.svg" width="640">
  </picture>
</p>

A web app to edit your Pokémon save files. Check it out at [pkmds.app](https://pkmds.app/)!

<a id="custom-roms-and-rom-hacks"></a>
**PLEASE NOTE: PKMDS does not, and will never, support custom ROMs or ROM hacks.**

**Note: this is a save editor, not a ROM editor.**

A Pokémon save editor modifies the game’s save data, allowing changes to your current game progress, like your Pokémon’s stats, items, or location. A ROM editor, on the other hand, modifies the game’s core code, allowing for more extensive changes like new areas, characters, or even entirely new stories.

**The app should fully work while offline, after initially caching everything it needs.**

Powered by PKHeX.Core: https://github.com/kwsch/PKHeX

NOTE: for a list of supported save files / formats, [see the PKHeX README](https://github.com/codemonkey85/PKHeX?tab=readme-ov-file#readme).

PKMDS needs uncompressed RetroArch saves. If your `.srm` is compressed, back up the original and turn off **Save File: Compression** (also called **SaveRAM Compression**) under **Settings → Saving** in RetroArch. Save again in-game, close the game, and upload the newly written `.srm`.

Sprites from: https://github.com/msikma/pokesprite-spritesheet

HOME and game artwork: https://github.com/codemonkey85/sprites (PokeAPI fork).
See [sprite hosting](SPRITE_HOSTING.md) for the versioned R2 collection, publishing and cache behavior.

The **All Boxes** overview uses still images to avoid running animations across many boxes.
It uses bundled sprites in Game mode and HOME sprites in Home mode. Single-box and party sprites are unchanged.
The overview skips legality badges. Legality checks are still available in the editor and the single-box and party views.
Click a slot to highlight it, then choose **Open in Editor** to select that Pokémon in the main editor.

Some images from: https://github.com/msikma/PokeDings

## Project Structure

- **Pkmds.Core**: Reusable library containing PKHeX-related utilities and extensions (independent of UI)
- **Pkmds.Rcl**: Razor Class Library containing Blazor UI components and services
- **Pkmds.Web**: Blazor WebAssembly application (the main web app)
- **Pkmds.Tests**: Unit tests for the application
- **tools/**: .NET 11 file-based scripts for regenerating static JSON data files (see [AGENTS.md](AGENTS.md#data-generation-tools))

See [developer tooling](docs/DOTNET_11_TOOLING.md) for Gateway/watch observations,
the local PKHeX override and file-based tool build/format commands.

[![Build and Test](https://github.com/codemonkey85/PKMDS-Blazor/actions/workflows/buildandtest.yml/badge.svg)](https://github.com/codemonkey85/PKMDS-Blazor/actions/workflows/buildandtest.yml)

[![Deploy to GitHub Pages](https://github.com/codemonkey85/PKMDS-Blazor/actions/workflows/main.yml/badge.svg)](https://github.com/codemonkey85/PKMDS-Blazor/actions/workflows/main.yml)

[![pages-build-deployment](https://github.com/codemonkey85/PKMDS-Blazor/actions/workflows/pages/pages-build-deployment/badge.svg)](https://github.com/codemonkey85/PKMDS-Blazor/actions/workflows/pages/pages-build-deployment)

[![Dependabot Updates](https://github.com/codemonkey85/PKMDS-Blazor/actions/workflows/dependabot/dependabot-updates/badge.svg)](https://github.com/codemonkey85/PKMDS-Blazor/actions/workflows/dependabot/dependabot-updates)

Special thanks to [Kaphotics](https://github.com/kwsch/), as well as [all the contributors to PKHeX and PKHeX.Core](https://github.com/kwsch/PKHeX/graphs/contributors).

Project Pokémon forums thread: https://projectpokemon.org/home/forums/topic/63302-pkmds-pok%C3%A9mon-save-editor-for-web/

## Roadmap

PKMDS is working toward 100% feature parity with PKHeX. See the [PKHeX Parity Roadmap](PKHEX_PARITY_ROADMAP.md) for a comprehensive breakdown of planned features and implementation status.

## License

PKMDS-Blazor is licensed under the **GNU General Public License v3.0** — see [LICENSE.md](LICENSE.md) for the full text. This matches the licence of [PKHeX / PKHeX.Core](https://github.com/kwsch/PKHeX), which PKMDS depends on directly.

## Credits & third-party attributions

PKMDS-Blazor builds on work from PKHeX, the PKHeX plugin community, PokeAPI, Pokémon Showdown, Bulbapedia, pokemondb.net, and others. See [NOTICE.md](NOTICE.md) for the full list of third-party code, assets, and data sources we depend on or have adapted, along with their licenses.

<details>
  <summary>FAQ</summary>

Q: What is PKMDS?

A: PKMDS is a web app that allows you to edit your Pokémon save files. It is powered by PKHeX.Core, which is a .NET Core library that can read and write Pokémon save files.

Q: What is PKHeX?

A: PKHeX is a Windows application that allows you to edit your Pokémon save files. PKMDS is a web app that is powered by PKHeX.Core, which is a .NET Core library that can read and write Pokémon save files.

Q: What is PKHeX.Core?

A: PKHeX.Core is a .NET Core library that can read and write Pokémon save files. It is used by PKMDS to read and write Pokémon save files.

Q: What is a Pokémon save file?

A: A Pokémon save file is a file that contains the data for a Pokémon game. It contains information about the player's progress in the game, as well as the Pokémon that the player has caught.

Q: What games are supported by PKMDS?

A: PKMDS currently supports save files from the following games and storage titles:

- Pokémon Legends: Z-A
- Pokémon Scarlet and Violet
- Pokémon Legends: Arceus
- Pokémon Brilliant Diamond and Shining Pearl
- Pokémon Sword and Shield
- Pokémon Let's Go Pikachu and Eevee
- Pokémon Ultra Sun and Ultra Moon
- Pokémon Sun and Moon
- Pokémon Omega Ruby and Alpha Sapphire
- Pokémon Omega Ruby and Alpha Sapphire Special Demo Version
- Pokémon X and Y
- Pokémon Black 2 and White 2
- Pokémon Black and White
- Pokémon HeartGold and SoulSilver
- Pokémon Platinum
- Pokémon Diamond and Pearl
- Pokémon Battle Revolution
- My Pokémon Ranch
- Pokémon XD: Gale of Darkness
- Pokémon Emerald
- Pokémon FireRed and LeafGreen
- Pokémon Box: Ruby and Sapphire
- Pokémon Colosseum
- Pokémon Ruby and Sapphire
- Pokémon Crystal
- Pokémon Stadium 2
- Pokémon Gold and Silver
- Pokémon Stadium (including the original Japanese release)
- Pokémon Yellow
- Pokémon Red and Blue
- Pokémon Green

Q: How do I use PKMDS?

A: To use PKMDS, simply upload your Pokémon save file to the web app. You can then edit the save file using the web app's interface. Once you are done editing the save file, you can download the modified save file and use it with your game.

Q: Is PKMDS free to use?

A: Yes, PKMDS is free to use. You can use it to edit your Pokémon save files without any cost.

Q: Can I trust PKMDS with my save files?

A: PKMDS is an open-source project, which means that you can inspect the source code to see how it works. The source code for PKMDS is available on GitHub, so you can see exactly what the web app is doing with your save files.

Q: Can I contribute to PKMDS?

A: Yes, you can contribute to PKMDS by submitting bug reports, feature requests, or code changes. The source code for PKMDS is available on GitHub, so you can fork the repository and make changes to the code.

In-app bug reports can include public technical details about the loaded save, such as its size, checksum status, and counts of out-of-range values. These are clues, not a way to identify a ROM hack. If the game was patched or randomized, say so in the report and include its name if known. The save itself is only shared with designated maintainers if you choose to attach it.

Q: Who created PKMDS?

A: PKMDS was created by codemonkey85, who is a software developer with a passion for Pokémon games. The web app is powered by PKHeX.Core, which is a .NET Core library that can read and write Pokémon save files. PKHeX.Core was created and is maintained by Kaphotics. The sprites used in PKMDS are from the pokesprite-spritesheet repository, which is maintained by msikma.

Q: How can I contact the creator of PKMDS?

A: You can contact the creator of PKMDS by sending an email to [michael@bondcodes.com](mailto:michael@bondcodes.com?subject=PKMDS%20for%20Web). You can also reach out to the creator on GitHub by opening an issue on the PKMDS repository.

Q: How can I support PKMDS?

A: You can support PKMDS by starring the project on GitHub, sharing it with your friends, or contributing to the project by submitting bug reports, feature requests, or code changes.

Q: Are there any known limitations with PKMDS?

A: Yes, there are a few known limitations:
- **Generation I and II Nickname Encoding**: When editing Pokémon from Generation I or II (Red, Blue, Yellow, Gold, Silver, Crystal) games, nicknames and OT names must use characters that are valid for the game's language encoding. For example, Japanese save files require Japanese characters for nicknames – if you enter incompatible characters like English text "TEST", they cannot be encoded and the nickname will fall back to the Pokémon's species name. This is due to the special character encoding used in these early games and is a limitation of the underlying PKHeX.Core library.

Q: What are the system requirements for PKMDS?

A: Use the latest stable Chrome, Edge, Firefox, or Safari. The current runtime requires modern WebAssembly exception handling (introduced in Chrome 137, Firefox 131, and Safari 18.4). On iPhone and iPad, this requires iOS/iPadOS 18.4 or later. See the [browser support policy](docs/BROWSER_SUPPORT.md) for requirements and testing limits.

Q: Can I use PKMDS on my mobile device?

A: Yes, on a mobile device with a supported browser. See the [browser support policy](docs/BROWSER_SUPPORT.md); older iPhones and iPads that cannot update to iOS/iPadOS 18.4 cannot run the current runtime.

Q: Can I use PKMDS on my Nintendo Switch?

A: No, you cannot use PKMDS on your Nintendo Switch. The web app is designed to be used on devices that have a web browser, such as a desktop computer, laptop, tablet, or smartphone.

Q: Can I use PKMDS on my Mac?

A: Yes, with a supported browser, including Safari 18.4 or later. See the [browser support policy](docs/BROWSER_SUPPORT.md).

</details>

## Star History

<a href="https://star-history.com/#codemonkey85/PKMDS-Blazor&Date">
 <picture>
   <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/svg?repos=codemonkey85/PKMDS-Blazor&type=Date&theme=dark" />
   <source media="(prefers-color-scheme: light)" srcset="https://api.star-history.com/svg?repos=codemonkey85/PKMDS-Blazor&type=Date" />
   <img alt="Star History Chart" src="https://api.star-history.com/svg?repos=codemonkey85/PKMDS-Blazor&type=Date" />
 </picture>
</a>
