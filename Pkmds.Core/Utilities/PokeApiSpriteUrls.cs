namespace Pkmds.Core.Utilities;

/// <summary>
/// Builds sprite URLs in the PokeAPI layout — both the high-res HOME artwork and the
/// game-version-specific pixel-art sprites. Handles form variants, gender differences,
/// shiny variants, Alcremie cream/sweet permutations, and Totem-form mapping.
/// </summary>
/// <remarks>
/// Lives in <c>Pkmds.Core</c> so AOT-clean consumers (the macOS / iOS Quick Look extensions,
/// any future native host) can share the form-mapping data without taking a dependency on
/// <c>Pkmds.Rcl</c> (MudBlazor + Blazor + Tailwind, none of which AOT-compile).
/// The transport (which CDN / fork / branch the sprites come from) is centralized in
/// <see cref="SpriteSource"/> — change it there, not here.
/// </remarks>
public static class PokeApiSpriteUrls
{
    // Local shorthands for the centralized transport in SpriteSource — the interpolations
    // below stay readable. To change the CDN / fork / branch, edit SpriteSource, not these.
    private const string PokeApiHomeBaseUrl = SpriteSource.HomeBaseUrl;

    private const string PokeApiVersionsBaseUrl = SpriteSource.VersionsBaseUrl;

    private readonly record struct GameSpriteSet(string Path, string FileExtension);

    // Alcremie (869): 9 cream forms × 7 sweet decorations = 63 combinations.
    // PKHeX form (0-8) = cream type; GetFormArgument(0) (0-6) = sweet type.
    private static readonly string[] AlcremieCreamNames =
    [
        "vanilla-cream", "ruby-cream", "matcha-cream", "mint-cream",
        "lemon-cream", "salted-cream", "ruby-swirl", "caramel-swirl", "rainbow-swirl"
    ];

    private static readonly string[] AlcremieSweetNames =
    [
        "strawberry-sweet", "berry-sweet", "love-sweet", "star-sweet",
        "clover-sweet", "flower-sweet", "ribbon-sweet"
    ];

    // Maps (species, form) → PokeAPI form-name suffix (kebab-case, no leading dash).
    // Only includes forms whose home sprite is a named file (e.g. 201-b.png, 666-icy-snow.png).
    // Regional variants and other forms using 10xxx PokeAPI IDs are in PokeApiFormIds below.
    private static readonly Dictionary<(ushort Species, byte Form), string> PokeApiFormSuffixes = new()
    {
        // Unown (201) — forms 0-25 = a-z, 26 = exclamation, 27 = question.
        // Form 0 (A) uses 201.png for HOME (both 201.png and 201-a.png exist); game sprite dirs only have 201-a.png.
        { (201, 0), "a" },
        { (201, 1), "b" },
        { (201, 2), "c" },
        { (201, 3), "d" },
        { (201, 4), "e" },
        { (201, 5), "f" },
        { (201, 6), "g" },
        { (201, 7), "h" },
        { (201, 8), "i" },
        { (201, 9), "j" },
        { (201, 10), "k" },
        { (201, 11), "l" },
        { (201, 12), "m" },
        { (201, 13), "n" },
        { (201, 14), "o" },
        { (201, 15), "p" },
        { (201, 16), "q" },
        { (201, 17), "r" },
        { (201, 18), "s" },
        { (201, 19), "t" },
        { (201, 20), "u" },
        { (201, 21), "v" },
        { (201, 22), "w" },
        { (201, 23), "x" },
        { (201, 24), "y" },
        { (201, 25), "z" },
        { (201, 26), "exclamation" },
        { (201, 27), "question" },
        // Burmy (412) — sandy, trash; form 0 (plant) uses base URL (412.png)
        { (412, 1), "sandy" },
        { (412, 2), "trash" },
        // NOTE: Wormadam (413) home sprites are 10xxx IDs, not named-suffix files — see PokeApiFormIds.
        // Cherrim (421) — form 1 = sunshine; form 0 (overcast) uses base URL
        { (421, 1), "sunshine" },
        // Shellos (422) / Gastrodon (423) — form 1 = east; form 0 (west) uses base URL
        { (422, 1), "east" },
        { (423, 1), "east" },
        // Arceus (493) — all non-Normal types; form 0 (Normal) uses base URL
        { (493, 1), "fighting" },
        { (493, 2), "flying" },
        { (493, 3), "poison" },
        { (493, 4), "ground" },
        { (493, 5), "rock" },
        { (493, 6), "bug" },
        { (493, 7), "ghost" },
        { (493, 8), "steel" },
        { (493, 9), "fire" },
        { (493, 10), "water" },
        { (493, 11), "grass" },
        { (493, 12), "electric" },
        { (493, 13), "psychic" },
        { (493, 14), "ice" },
        { (493, 15), "dragon" },
        { (493, 16), "dark" },
        { (493, 17), "fairy" },
        // Deerling (585) / Sawsbuck (586) — summer, autumn, winter; form 0 (spring) uses base URL
        { (585, 1), "summer" },
        { (585, 2), "autumn" },
        { (585, 3), "winter" },
        { (586, 1), "summer" },
        { (586, 2), "autumn" },
        { (586, 3), "winter" },
        // Genesect (649) — burn, chill, douse, shock; form 0 (no drive) uses base URL
        { (649, 1), "burn" },
        { (649, 2), "chill" },
        { (649, 3), "douse" },
        { (649, 4), "shock" },
        // Vivillon (666) — Meadow (form 6) uses the base numeric filename; see PokeApiFormIds.
        { (666, 0), "icy-snow" },
        { (666, 1), "polar" },
        { (666, 2), "tundra" },
        { (666, 3), "continental" },
        { (666, 4), "garden" },
        { (666, 5), "elegant" },
        { (666, 7), "modern" },
        { (666, 8), "marine" },
        { (666, 9), "archipelago" },
        { (666, 10), "high-plains" },
        { (666, 11), "sandstorm" },
        { (666, 12), "river" },
        { (666, 13), "monsoon" },
        { (666, 14), "savanna" },
        { (666, 15), "sun" },
        { (666, 16), "ocean" },
        { (666, 17), "jungle" },
        { (666, 18), "fancy" },
        { (666, 19), "poke-ball" },
        // Flabébé (669) / Floette (670) / Florges (671) — all 5 flower colors are named
        // PKHeX form order: 0=Red, 1=Yellow, 2=Orange, 3=Blue, 4=White
        { (669, 0), "red" },
        { (669, 1), "yellow" },
        { (669, 2), "orange" },
        { (669, 3), "blue" },
        { (669, 4), "white" },
        { (670, 0), "red" },
        { (670, 1), "yellow" },
        { (670, 2), "orange" },
        { (670, 3), "blue" },
        { (670, 4), "white" },
        { (671, 0), "red" },
        { (671, 1), "yellow" },
        { (671, 2), "orange" },
        { (671, 3), "blue" },
        { (671, 4), "white" },
        // Furfrou (676) — 9 trim styles; form 0 (natural) uses base URL
        { (676, 1), "heart" },
        { (676, 2), "star" },
        { (676, 3), "diamond" },
        { (676, 4), "debutante" },
        { (676, 5), "matron" },
        { (676, 6), "dandy" },
        { (676, 7), "la-reine" },
        { (676, 8), "kabuki" },
        { (676, 9), "pharaoh" },
        // Xerneas (716) — form 1 = neutral; form 0 (active) uses base URL
        { (716, 1), "neutral" },
        // Silvally (773) — all non-Normal types; form 0 (Normal) uses base URL
        { (773, 1), "fighting" },
        { (773, 2), "flying" },
        { (773, 3), "poison" },
        { (773, 4), "ground" },
        { (773, 5), "rock" },
        { (773, 6), "bug" },
        { (773, 7), "ghost" },
        { (773, 8), "steel" },
        { (773, 9), "fire" },
        { (773, 10), "water" },
        { (773, 11), "grass" },
        { (773, 12), "electric" },
        { (773, 13), "psychic" },
        { (773, 14), "ice" },
        { (773, 15), "dragon" },
        { (773, 16), "dark" },
        { (773, 17), "fairy" }
    };

    // Maps PKHeX (species, form) → PokeAPI pokemon ID for forms stored as numeric-ID sprite files.
    // Covers Mega/Primal, regional variants (Alolan/Galarian/Hisuian/Paldean), battle-only forms,
    // Wormadam (uses 10xxx IDs, not named suffixes), gender-as-form species, and Gen 6-9 alternates.
    // IDs verified against ~/Code/sprites/sprites/pokemon/other/home/ and PokeAPI CSV data.
    private static readonly Dictionary<(ushort Species, byte Form), uint> PokeApiFormIds = new()
    {
        // ── Mega / Primal forms (Gen 6-7) ──────────────────────────────────────
        { (3, 1), 10033 }, // Venusaur-Mega
        { (6, 1), 10034 },
        { (6, 2), 10035 }, // Charizard-Mega-X / -Y
        { (9, 1), 10036 }, // Blastoise-Mega
        { (15, 1), 10090 }, // Beedrill-Mega
        { (18, 1), 10073 }, // Pidgeot-Mega
        { (65, 1), 10037 }, // Alakazam-Mega
        { (80, 1), 10071 }, // Slowbro-Mega         (PKHeX: 0=base, 1=Mega, 2=Galar)
        { (94, 1), 10038 }, // Gengar-Mega
        { (115, 1), 10039 }, // Kangaskhan-Mega
        { (127, 1), 10040 }, // Pinsir-Mega
        { (130, 1), 10041 }, // Gyarados-Mega
        { (142, 1), 10042 }, // Aerodactyl-Mega
        { (150, 1), 10043 },
        { (150, 2), 10044 }, // Mewtwo-Mega-X / -Y
        { (181, 1), 10045 }, // Ampharos-Mega
        { (208, 1), 10072 }, // Steelix-Mega
        { (212, 1), 10046 }, // Scizor-Mega
        { (214, 1), 10047 }, // Heracross-Mega
        { (229, 1), 10048 }, // Houndoom-Mega
        { (248, 1), 10049 }, // Tyranitar-Mega
        { (254, 1), 10065 }, // Sceptile-Mega
        { (257, 1), 10050 }, // Blaziken-Mega
        { (260, 1), 10064 }, // Swampert-Mega
        { (282, 1), 10051 }, // Gardevoir-Mega
        { (302, 1), 10066 }, // Sableye-Mega
        { (303, 1), 10052 }, // Mawile-Mega
        { (306, 1), 10053 }, // Aggron-Mega
        { (308, 1), 10054 }, // Medicham-Mega
        { (310, 1), 10055 }, // Manectric-Mega
        { (319, 1), 10070 }, // Sharpedo-Mega
        { (323, 1), 10087 }, // Camerupt-Mega
        { (334, 1), 10067 }, // Altaria-Mega
        { (354, 1), 10056 }, // Banette-Mega
        { (359, 1), 10057 }, // Absol-Mega
        { (362, 1), 10074 }, // Glalie-Mega
        { (373, 1), 10089 }, // Salamence-Mega
        { (376, 1), 10076 }, // Metagross-Mega
        { (380, 1), 10062 }, // Latias-Mega
        { (381, 1), 10063 }, // Latios-Mega
        { (382, 1), 10077 }, // Kyogre-Primal
        { (383, 1), 10078 }, // Groudon-Primal
        { (384, 1), 10079 }, // Rayquaza-Mega
        { (428, 1), 10088 }, // Lopunny-Mega
        { (445, 1), 10058 }, // Garchomp-Mega
        { (448, 1), 10059 }, // Lucario-Mega
        { (460, 1), 10060 }, // Abomasnow-Mega
        { (475, 1), 10068 }, // Gallade-Mega
        { (531, 1), 10069 }, // Audino-Mega
        { (719, 1), 10075 }, // Diancie-Mega
        { (720, 1), 10086 }, // Hoopa-Unbound

        // ── Gen 3 alternate forms ─────────────────────────────────────────────
        { (386, 1), 10001 },
        { (386, 2), 10002 },
        { (386, 3), 10003 }, // Deoxys Attack/Defense/Speed

        // ── Gen 4 alternate forms ─────────────────────────────────────────────
        { (413, 1), 10004 },
        { (413, 2), 10005 }, // Wormadam-Sandy / -Trash (plant = base 413.png)
        { (479, 1), 10008 },
        { (479, 2), 10009 },
        { (479, 3), 10010 }, // Rotom-Heat / -Wash / -Frost
        { (479, 4), 10011 },
        { (479, 5), 10012 }, //                     -Fan / -Mow
        { (483, 1), 10245 }, // Dialga-Origin
        { (484, 1), 10246 }, // Palkia-Origin
        { (487, 1), 10007 }, // Giratina-Origin     (PKHeX: 0=Altered, 1=Origin)
        { (492, 1), 10006 }, // Shaymin-Sky         (PKHeX: 0=Land, 1=Sky)
        { (493, 18), 493 }, // Arceus-Legend has Normal's appearance; preserve the selected sprite set/shininess.

        // ── Gen 5 alternate forms ─────────────────────────────────────────────
        { (351, 1), 10013 },
        { (351, 2), 10014 },
        { (351, 3), 10015 }, // Castform Sunny/Rainy/Snowy
        { (550, 1), 10016 },
        { (550, 2), 10247 }, // Basculin Blue-Striped / White-Striped
        { (555, 1), 10017 }, // Darmanitan-Zen (Unova)  (PKHeX: 0=Std, 1=Zen, 2=Galar-Std, 3=Galar-Zen)
        { (641, 1), 10019 }, // Tornadus-Therian
        { (642, 1), 10020 }, // Thundurus-Therian
        { (645, 1), 10021 }, // Landorus-Therian
        { (646, 1), 10023 },
        { (646, 2), 10022 }, // Kyurem-White / -Black
        { (647, 1), 10024 }, // Keldeo-Resolute
        { (648, 1), 10018 }, // Meloetta-Pirouette

        // ── Gen 6 alternate forms ─────────────────────────────────────────────
        { (658, 1), 10116 },
        { (658, 2), 10117 }, // Greninja-Battle-Bond / -Ash
        { (666, 6), 666 }, // Vivillon-Meadow uses 666, not 666-meadow, including shiny sprites.
        { (670, 5), 10061 }, // Floette-Eternal
        { (681, 1), 10026 }, // Aegislash-Blade      (PKHeX: 0=Shield, 1=Blade)
        { (710, 1), 10027 },
        { (710, 2), 10028 },
        { (710, 3), 10029 }, // Pumpkaboo Small/Large/Super
        { (711, 1), 10030 },
        { (711, 2), 10031 },
        { (711, 3), 10032 }, // Gourgeist Small/Large/Super
        { (718, 1), 10181 },
        { (718, 2), 10118 },
        { (718, 3), 10119 },
        { (718, 4), 10120 }, // Zygarde 10%/10%-PC/50%-PC/Complete

        // ── Gen 7 alternate forms ─────────────────────────────────────────────
        { (25, 1), 10094 },
        { (25, 2), 10095 },
        { (25, 3), 10096 }, // Pikachu Original/Hoenn/Sinnoh cap
        { (25, 4), 10097 },
        { (25, 5), 10098 },
        { (25, 6), 10099 }, // Pikachu Unova/Kalos/Alola cap
        { (25, 7), 10148 },
        { (25, 9), 10160 }, // Pikachu Partner cap / World cap
        { (741, 1), 10123 },
        { (741, 2), 10124 },
        { (741, 3), 10125 }, // Oricorio Pom-Pom/Pa'u/Sensu
        { (746, 1), 10127 }, // Wishiwashi-School
        { (774, 1), 10130 },
        { (774, 2), 10131 },
        { (774, 3), 10132 }, // Minior meteor Orange/Yellow/Green
        { (774, 4), 10133 },
        { (774, 5), 10134 },
        { (774, 6), 10135 }, // Minior meteor Blue/Indigo/Violet
        { (774, 7), 10136 },
        { (774, 8), 10137 },
        { (774, 9), 10138 }, // Minior core Red/Orange/Yellow
        { (774, 10), 10139 },
        { (774, 11), 10140 },
        { (774, 12), 10141 },
        { (774, 13), 10142 }, // Minior core Green/Blue/Indigo/Violet
        { (778, 1), 10143 }, // Mimikyu-Busted
        { (801, 1), 10147 }, // Magearna-Original

        // ── Gen 8 alternate forms ─────────────────────────────────────────────
        { (845, 1), 10182 },
        { (845, 2), 10183 }, // Cramorant-Gulping / -Gorging
        { (890, 1), 10190 }, // Eternatus-Eternamax (battle-only form, but sprite exists on CDN)
        { (875, 1), 10185 }, // Eiscue-Noice
        { (877, 1), 10187 }, // Morpeko-Hangry
        { (888, 1), 10188 }, // Zacian-Crowned
        { (889, 1), 10189 }, // Zamazenta-Crowned
        { (892, 1), 10191 }, // Urshifu-Rapid-Strike (PKHeX: 0=Single-Strike, 1=Rapid-Strike)
        { (893, 1), 10192 }, // Zarude-Dada
        { (898, 1), 10193 },
        { (898, 2), 10194 }, // Calyrex-Ice-Rider / -Shadow-Rider

        // ── Alolan forms ──────────────────────────────────────────────────────
        { (19, 1), 10091 }, // Rattata-Alola
        { (20, 1), 10092 }, // Raticate-Alola
        { (26, 1), 10100 }, // Raichu-Alola
        { (27, 1), 10101 }, // Sandshrew-Alola
        { (28, 1), 10102 }, // Sandslash-Alola
        { (37, 1), 10103 }, // Vulpix-Alola
        { (38, 1), 10104 }, // Ninetales-Alola
        { (50, 1), 10105 }, // Diglett-Alola
        { (51, 1), 10106 }, // Dugtrio-Alola
        { (52, 1), 10107 }, // Meowth-Alola         (PKHeX: 0=Kanto, 1=Alolan, 2=Galarian)
        { (53, 1), 10108 }, // Persian-Alola
        { (74, 1), 10109 }, // Geodude-Alola
        { (75, 1), 10110 }, // Graveler-Alola
        { (76, 1), 10111 }, // Golem-Alola
        { (88, 1), 10112 }, // Grimer-Alola
        { (89, 1), 10113 }, // Muk-Alola
        { (103, 1), 10114 }, // Exeggutor-Alola
        { (105, 1), 10115 }, // Marowak-Alola

        // ── Galarian forms ────────────────────────────────────────────────────
        { (52, 2), 10161 }, // Meowth-Galar
        { (77, 1), 10162 }, // Ponyta-Galar
        { (78, 1), 10163 }, // Rapidash-Galar
        { (79, 1), 10164 }, // Slowpoke-Galar
        { (80, 2), 10165 }, // Slowbro-Galar         (PKHeX: 0=base, 1=Mega, 2=Galar)
        { (83, 1), 10166 }, // Farfetchd-Galar
        { (110, 1), 10167 }, // Weezing-Galar
        { (122, 1), 10168 }, // MrMime-Galar
        { (144, 1), 10169 }, // Articuno-Galar
        { (145, 1), 10170 }, // Zapdos-Galar
        { (146, 1), 10171 }, // Moltres-Galar
        { (199, 1), 10172 }, // Slowking-Galar
        { (222, 1), 10173 }, // Corsola-Galar
        { (263, 1), 10174 }, // Zigzagoon-Galar
        { (264, 1), 10175 }, // Linoone-Galar
        { (554, 1), 10176 }, // Darumaka-Galar
        { (555, 2), 10177 }, // Darmanitan-Galar-Standard
        { (555, 3), 10178 }, // Darmanitan-Galar-Zen
        { (562, 1), 10179 }, // Yamask-Galar
        { (618, 1), 10180 }, // Stunfisk-Galar

        // ── Hisuian forms ─────────────────────────────────────────────────────
        { (58, 1), 10229 }, // Growlithe-Hisui
        { (59, 1), 10230 }, // Arcanine-Hisui
        { (100, 1), 10231 }, // Voltorb-Hisui
        { (101, 1), 10232 }, // Electrode-Hisui
        { (157, 1), 10233 }, // Typhlosion-Hisui
        { (211, 1), 10234 }, // Qwilfish-Hisui
        { (215, 1), 10235 }, // Sneasel-Hisui
        { (503, 1), 10236 }, // Samurott-Hisui
        { (549, 1), 10237 }, // Lilligant-Hisui
        { (570, 1), 10238 }, // Zorua-Hisui
        { (571, 1), 10239 }, // Zoroark-Hisui
        { (628, 1), 10240 }, // Braviary-Hisui
        { (705, 1), 10241 }, // Sliggoo-Hisui
        { (706, 1), 10242 }, // Goodra-Hisui
        { (713, 1), 10243 }, // Avalugg-Hisui
        { (724, 1), 10244 }, // Decidueye-Hisui

        // ── Paldean forms ─────────────────────────────────────────────────────
        { (128, 1), 10250 }, // Tauros-Paldea-Combat (PKHeX: 0=base, 1=Combat, 2=Blaze, 3=Aqua)
        { (128, 2), 10251 }, // Tauros-Paldea-Blaze
        { (128, 3), 10252 }, // Tauros-Paldea-Aqua
        { (194, 1), 10253 }, // Wooper-Paldea

        // ── Other Gen 7–8 alternates ──────────────────────────────────────────
        { (745, 1), 10126 }, // Lycanroc-Midnight    (PKHeX: 0=Midday, 1=Midnight, 2=Dusk)
        { (745, 2), 10152 }, // Lycanroc-Dusk
        { (800, 1), 10155 }, // Necrozma-Dusk-Mane   (PKHeX: 0=base, 1=Dusk-Mane, 2=Dawn-Wings, 3=Ultra)
        { (800, 2), 10156 }, // Necrozma-Dawn-Wings
        { (800, 3), 10157 }, // Necrozma-Ultra
        { (849, 1), 10184 }, // Toxtricity-Low-Key   (PKHeX: 0=Amped, 1=Low-Key)

        // ── Gender-as-form species (female form → female/{id}.png) ────────────
        { (678, 1), 10025 }, // Meowstic-Female
        { (876, 1), 10186 }, // Indeedee-Female
        { (902, 1), 10248 }, // Basculegion-Female
        { (916, 1), 10254 }, // Oinkologne-Female

        // ── Gen 9 alternate forms ─────────────────────────────────────────────
        // Maushold: PKHeX form 0=Family-of-Three (PokeAPI 10257), form 1=Family-of-Four (base 925.png).
        // Handled as a special case below because form 0 ≠ PokeAPI default.
        { (931, 1), 10260 },
        { (931, 2), 10261 },
        { (931, 3), 10262 }, // Squawkabilly Blue/Yellow/White
        { (964, 1), 10256 }, // Palafin-Hero
        { (978, 1), 10258 },
        { (978, 2), 10259 }, // Tatsugiri-Droopy / -Stretchy
        { (982, 1), 10255 }, // Dudunsparce-Three-Segment

        // ── Paradox / late Gen 9 ──────────────────────────────────────────────
        { (901, 1), 10272 }, // Ursaluna-Bloodmoon
        { (905, 1), 10249 }, // Enamorus-Therian
        { (999, 1), 10263 }, // Gimmighoul-Roaming
        { (1017, 1), 10273 }, // Ogerpon-Wellspring-Mask
        { (1017, 2), 10274 }, // Ogerpon-Hearthflame-Mask
        { (1017, 3), 10275 }, // Ogerpon-Cornerstone-Mask
        { (1024, 1), 10276 }, // Terapagos-Terastal
        { (1024, 2), 10277 }, // Terapagos-Stellar

        // ── Rockruff-Own-Tempo ────────────────────────────────────────────────
        // PKHeX form 1 of Rockruff is the Own-Tempo variant that evolves into Dusk Lycanroc.
        { (744, 1), 10151 }, // Rockruff-Own-Tempo

        // ── Z-A / Mega Dimension megas (Gen 9) ────────────────────────────────
        // Pre-existing megas with a new Mega-Z form added in Gen 9 mega context.
        { (359, 2), 10307 }, // Absol-Mega-Z
        { (445, 2), 10309 }, // Garchomp-Mega-Z
        { (448, 2), 10310 }, // Lucario-Mega-Z

        // Pre-existing multi-form species with a new Mega form added in Gen 9 mega context.
        // Form orderings derived from PKHeX FormConverter (GetFormsAlolan / GetFormsGreninja /
        // GetFormsFloette / GetFormsZygarde / Meowstic / Magearna / Tatsugiri branches).

        // Raichu (26) Gen 9 mega context: 0=Normal, 1=Alolan, 2=Mega-X, 3=Mega-Y
        { (26, 2), 10304 }, // Raichu-Mega-X
        { (26, 3), 10305 }, // Raichu-Mega-Y
        // Greninja (658) Gen 9 mega context: 0=Normal, 1=Battle-Bond, 2=Ash, 3=Mega
        { (658, 3), 10294 }, // Greninja-Mega
        // Floette (670) Gen 9 mega context: 0-4=colors, 5=Eternal, 6=Mega
        { (670, 6), 10296 }, // Floette-Mega
        // Meowstic (678) Gen 9 mega context: 0=Male, 1=Female, 2=Mega-Male, 3=Mega-Female.
        // Both Mega genders share 10314 — no separate female/ sprite exists.
        { (678, 2), 10314 }, // Meowstic-Mega (Male)
        { (678, 3), 10314 }, // Meowstic-Mega (Female)
        // Zygarde (718) Gen 9 mega context: 0-4=existing, 5=Mega
        { (718, 5), 10301 }, // Zygarde-Mega
        // Magearna (801) Gen 9 mega context: 0=Default, 1=Original, 2=Mega, 3=Mega-Original
        { (801, 2), 10317 }, // Magearna-Mega
        { (801, 3), 10318 }, // Magearna-Original-Mega
        // Tatsugiri (978) Gen 9 mega context: 0=Curly, 1=Droopy, 2=Stretchy, 3-5=their megas
        { (978, 3), 10322 }, // Tatsugiri-Curly-Mega
        { (978, 4), 10323 }, // Tatsugiri-Droopy-Mega
        { (978, 5), 10324 }, // Tatsugiri-Stretchy-Mega

        // New single-mega species (form 1 = Mega). Z-A roster.
        { (36, 1), 10278 }, // Clefable-Mega
        { (71, 1), 10279 }, // Victreebel-Mega
        { (121, 1), 10280 }, // Starmie-Mega
        { (149, 1), 10281 }, // Dragonite-Mega
        { (154, 1), 10282 }, // Meganium-Mega
        { (160, 1), 10283 }, // Feraligatr-Mega
        { (227, 1), 10284 }, // Skarmory-Mega
        { (478, 1), 10285 }, // Froslass-Mega
        { (500, 1), 10286 }, // Emboar-Mega
        { (530, 1), 10287 }, // Excadrill-Mega
        { (545, 1), 10288 }, // Scolipede-Mega
        { (560, 1), 10289 }, // Scrafty-Mega
        { (604, 1), 10290 }, // Eelektross-Mega
        { (609, 1), 10291 }, // Chandelure-Mega
        { (652, 1), 10292 }, // Chesnaught-Mega
        { (655, 1), 10293 }, // Delphox-Mega
        { (668, 1), 10295 }, // Pyroar-Mega
        { (687, 1), 10297 }, // Malamar-Mega
        { (689, 1), 10298 }, // Barbaracle-Mega
        { (691, 1), 10299 }, // Dragalge-Mega
        { (701, 1), 10300 }, // Hawlucha-Mega
        { (780, 1), 10302 }, // Drampa-Mega
        { (870, 1), 10303 }, // Falinks-Mega

        // New single-mega species (form 1 = Mega). "Mega Dimension" roster.
        { (358, 1), 10306 }, // Chimecho-Mega
        { (398, 1), 10308 }, // Staraptor-Mega
        { (485, 1), 10311 }, // Heatran-Mega
        { (491, 1), 10312 }, // Darkrai-Mega
        { (623, 1), 10313 }, // Golurk-Mega
        { (740, 1), 10315 }, // Crabominable-Mega
        { (768, 1), 10316 }, // Golisopod-Mega
        { (807, 1), 10319 }, // Zeraora-Mega
        { (952, 1), 10320 }, // Scovillain-Mega
        { (970, 1), 10321 }, // Glimmora-Mega
        { (998, 1), 10325 } // Baxcalibur-Mega
    };

    // Species where ALL forms share a single home sprite (the base {species}.png).
    // Confirmed by checking the actual files at sprites/pokemon/other/home/.
    private static readonly HashSet<ushort> PokeApiFormIndifferentSpecies =
    [
        (ushort)Species.Scatterbug, // 664 — 20 Vivillon patterns, only 664.png exists
        (ushort)Species.Spewpa // 665 — 20 Vivillon patterns, only 665.png exists
    ];

    // 10xxx PokeAPI IDs that also have a female/ subdirectory sprite (female/{id}.png).
    // Currently only Sneasel-Hisui female (10235) is known to exist.
    private static readonly HashSet<uint> FemaleFormIds = [10235];

    // Species with gender-specific home sprites in PokeAPI's female/ subdirectory.
    // Derived from the actual files at sprites/pokemon/other/home/female/.
    // Includes gender-as-form species (Meowstic 678, Indeedee 876, Basculegion 902, Oinkologne 916)
    // whose female form is accessed via female/{species}.png even though PKHeX encodes gender as form.
    private static readonly HashSet<ushort> FemaleFormSpecies =
    [
        3, 12, 19, 20, 25, 26, 41, 42, 44, 45, 64, 65, 84, 85, 97, 111, 112,
        118, 119, 123, 129, 130, 133, 154, 165, 166, 178, 185, 186, 190, 194, 195,
        198, 202, 203, 207, 208, 212, 214, 215, 217, 221, 224, 229, 232,
        255, 256, 257, 267, 269, 272, 274, 275, 307, 308, 315, 316, 317,
        322, 323, 332, 350, 369, 396, 397, 398, 399, 400, 401, 402, 403, 404, 405, 407,
        415, 417, 418, 419, 424, 443, 444, 445, 449, 450, 453, 454, 456, 457, 459, 460,
        461, 464, 465, 473, 521, 592, 593, 668, 678, 876, 902, 916
    ];

    /// <summary>
    /// Returns <see langword="true" /> if PokeAPI hosts a gender-specific home sprite for this species
    /// in the <c>female/</c> subdirectory.
    /// </summary>
    public static bool HasFemaleHomeSprite(ushort species, byte gender) =>
        gender == (byte)Gender.Female && FemaleFormSpecies.Contains(species);

    /// <summary>
    /// Returns <see langword="true" /> if the given game version's sprite directory on PokeAPI
    /// includes a <c>shiny/</c> subdirectory. Every mapped set except Generation I has one.
    /// </summary>
    private static bool HasShinyCdnSprite(GameVersion version) => version switch
    {
        // Gen I: shiny mechanic didn't exist
        GameVersion.RD or GameVersion.GN or GameVersion.BU
            or GameVersion.RB or GameVersion.RBY
            or GameVersion.YW or GameVersion.Gen1 => false,
        _ => true
    };

    /// <summary>
    /// Returns <see langword="true" /> if the given game version's sprite directory on PokeAPI
    /// includes a <c>transparent/</c> subdirectory with background-transparent sprites.
    /// Gen I and Gen II CDN directories have transparent/ variants.
    /// </summary>
    private static bool HasTransparentCdnSprite(GameVersion version) => version switch
    {
        GameVersion.RD or GameVersion.GN or GameVersion.BU
            or GameVersion.RB or GameVersion.RBY
            or GameVersion.YW or GameVersion.Gen1 => true,
        GameVersion.GD or GameVersion.GS
            or GameVersion.SI
            or GameVersion.C or GameVersion.GSC or GameVersion.Gen2 => true,
        _ => false
    };

    /// <summary>
    /// Returns <see langword="true" /> if the given game version's sprite directory on PokeAPI
    /// includes a <c>female/</c> subdirectory for gender-specific sprites.
    /// Generation IV and later game-specific sets include one.
    /// </summary>
    private static bool HasFemaleGameSprite(GameVersion version) => version switch
    {
        // Gen IV — SAV4DP/HGSS report combined GameVersion.DP / GameVersion.HGSS
        GameVersion.D or GameVersion.P or GameVersion.DP
            or GameVersion.Pt or GameVersion.DPPt
            or GameVersion.HG or GameVersion.SS or GameVersion.HGSS
            or GameVersion.Gen4 => true,
        GameVersion.B or GameVersion.W or GameVersion.BW
            or GameVersion.B2 or GameVersion.W2 or GameVersion.B2W2
            or GameVersion.Gen5 => true,
        GameVersion.X or GameVersion.Y or GameVersion.XY
            or GameVersion.OR or GameVersion.AS or GameVersion.ORAS or GameVersion.ORASDEMO
            or GameVersion.Gen6 => true,
        GameVersion.SN or GameVersion.MN or GameVersion.SM
            or GameVersion.US or GameVersion.UM or GameVersion.USUM
            or GameVersion.GP or GameVersion.GE or GameVersion.GG
            or GameVersion.Gen7 => true,
        GameVersion.SW or GameVersion.SH or GameVersion.SWSH
            or GameVersion.PLA
            or GameVersion.BD or GameVersion.SP or GameVersion.BDSP
            or GameVersion.SL or GameVersion.VL or GameVersion.SV
            or GameVersion.ZA => true,
        _ => false
    };

    /// <summary>
    /// Maps a <see cref="GameVersion" /> to its PokeAPI versions/ subdirectory and file format,
    /// or <see langword="null" /> if no game-specific sprite directory exists.
    /// </summary>
    private static GameSpriteSet? GetPokeApiVersionSpriteSet(GameVersion version) => version switch
    {
        // Gen I — SAV1 reports GameVersion.RB for Red/Blue (after game detection) or RBY as fallback
        GameVersion.RD or GameVersion.GN or GameVersion.BU
            or GameVersion.RB or GameVersion.RBY or GameVersion.Gen1 =>
            new("generation-i/red-blue", "png"),
        GameVersion.YW => new("generation-i/yellow", "png"),
        // Gen II — SAV2 reports GameVersion.GS for Gold/Silver (combined); use gold as the target dir
        GameVersion.GD or GameVersion.GS or GameVersion.GSC or GameVersion.Gen2 =>
            new("generation-ii/gold", "png"),
        GameVersion.SI => new("generation-ii/silver", "png"),
        GameVersion.C => new("generation-ii/crystal", "png"),
        // Gen III — SAV3RS reports GameVersion.RS for Ruby/Sapphire (combined)
        GameVersion.R or GameVersion.S or GameVersion.RS or GameVersion.RSE or GameVersion.Gen3 =>
            new("generation-iii/ruby-sapphire", "png"),
        GameVersion.E => new("generation-iii/emerald", "png"),
        GameVersion.FR or GameVersion.LG or GameVersion.FRLG =>
            new("generation-iii/firered-leafgreen", "png"),
        // Gen IV — SAV4DP reports GameVersion.DP, SAV4HGSS reports GameVersion.HGSS (both combined)
        GameVersion.D or GameVersion.P or GameVersion.DP or GameVersion.DPPt or GameVersion.Gen4 =>
            new("generation-iv/diamond-pearl", "png"),
        GameVersion.Pt => new("generation-iv/platinum", "png"),
        GameVersion.HG or GameVersion.SS or GameVersion.HGSS =>
            new("generation-iv/heartgold-soulsilver", "png"),
        // Gen V — PokeAPI has no separate B2W2 dir; BW is used for both
        GameVersion.B or GameVersion.W or GameVersion.BW
            or GameVersion.B2 or GameVersion.W2 or GameVersion.B2W2 or GameVersion.Gen5 =>
            new("generation-v/black-white", "png"),
        // Gen VI
        GameVersion.X or GameVersion.Y or GameVersion.XY or GameVersion.Gen6 =>
            new("generation-vi/x-y", "png"),
        GameVersion.OR or GameVersion.AS or GameVersion.ORAS or GameVersion.ORASDEMO =>
            new("generation-vi/omega-ruby-alpha-sapphire", "png"),
        // Gen VII — SM uses the USUM set; Let's Go has a separate animated set.
        GameVersion.SN or GameVersion.MN or GameVersion.SM
            or GameVersion.US or GameVersion.UM or GameVersion.USUM or GameVersion.Gen7 =>
            new("generation-vii/ultra-sun-ultra-moon", "gif"),
        GameVersion.GP or GameVersion.GE or GameVersion.GG =>
            new("generation-vii/lets-go-pikachu-lets-go-eevee", "gif"),
        // Gen VIII
        GameVersion.SW or GameVersion.SH or GameVersion.SWSH =>
            new("generation-viii/sword-shield", "webp"),
        GameVersion.PLA => new("generation-viii/legends-arceus", "webp"),
        GameVersion.BD or GameVersion.SP or GameVersion.BDSP =>
            new("generation-viii/brilliant-diamond-shining-pearl", "webp"),
        // Gen IX
        GameVersion.SL or GameVersion.VL or GameVersion.SV =>
            new("generation-ix/scarlet-violet", "webp"),
        GameVersion.ZA => new("generation-ix/legends-za", "webp"),
        _ => null
    };

    /// <summary>
    /// Gets the game-version-appropriate PokeAPI sprite URL for a Pokémon.
    /// Uses the sprite from the save file's specific game directory on the PokeAPI CDN.
    /// Returns null when the version has no PokeAPI sprite directory or the
    /// species/form has no sprite in that generation — callers should fall back to the home sprite or
    /// the bundled sprite in those cases.
    /// </summary>
    public static string? GetPokeApiVersionSpriteUrl(ushort species, byte form = 0, uint? formArg = null,
        bool isShiny = false, byte gender = 0, GameVersion version = GameVersion.Any)
    {
        if (!species.IsValidSpecies())
        {
            return null;
        }

        var spriteSet = GetPokeApiVersionSpriteSet(version);
        if (spriteSet is not { } set)
        {
            return null;
        }

        // The upstream Black/White directory also hosts retro-style art of later Pokémon.
        // Check the original form before applying any filename aliases.
        var gen5Table = version switch
        {
            GameVersion.B or GameVersion.W or GameVersion.BW => (IPersonalTable)PersonalTable.BW,
            GameVersion.B2 or GameVersion.W2 or GameVersion.B2W2 or GameVersion.Gen5 => PersonalTable.B2W2,
            _ => null
        };
        if (gen5Table is not null && !gen5Table.IsPresentInGame(species, form))
        {
            return null;
        }

        // Totem forms: map to their base regional/standard form for CDN sprite lookup.
        // e.g. Totem Raticate-Alola (form 2) → Raticate-Alola (form 1).
        if (FormInfo.HasTotemForm(species) && FormInfo.IsTotemForm(species, form))
        {
            form = FormInfo.GetTotemBaseForm(species, form);
        }

        // Sword/Shield shares the 50% Zygarde artwork between Aura Break and Power Construct.
        if (species == (ushort)Species.Zygarde && form == 3
            && version is (GameVersion.SW or GameVersion.SH or GameVersion.SWSH))
        {
            form = 0;
        }

        var baseUrl = $"{PokeApiVersionsBaseUrl}{set.Path}/";
        var fileExtension = set.FileExtension;
        // Determine the sprite subdirectory prefix:
        //   shiny/       — shiny sprites (Gen II+, where CDN has a shiny/ dir)
        //   transparent/ — Gen I and Gen II non-shiny sprites with transparent backgrounds
        //   (empty)      — all other generations
        var spritePrefix = isShiny && HasShinyCdnSprite(version) ? "shiny/"
            : HasTransparentCdnSprite(version) ? "transparent/"
            : string.Empty;
        var canUseFemale = HasFemaleGameSprite(version);
        var isSwordShieldOrScarletViolet = set.Path is "generation-viii/sword-shield" or "generation-ix/scarlet-violet";

        if (species == (ushort)Species.Alcremie)
        {
            if (!isSwordShieldOrScarletViolet)
            {
                return null;
            }

            var creamIdx = form < AlcremieCreamNames.Length
                ? form
                : 0;
            var sweetIdx = formArg is { } arg && arg < AlcremieSweetNames.Length
                ? (int)arg
                : 0;

            // Sword/Shield and Scarlet/Violet store the default cream and sweet as 869.webp.
            if (isSwordShieldOrScarletViolet && creamIdx == 0 && sweetIdx == 0)
            {
                return $"{baseUrl}{spritePrefix}{species}.{fileExtension}";
            }

            return
                $"{baseUrl}{spritePrefix}{species}-{AlcremieCreamNames[creamIdx]}-{AlcremieSweetNames[sweetIdx]}.{fileExtension}";
        }

        // Antique Sinistea and Polteageist use named game sprites, with no HOME equivalent.
        if (form == 1 && species is ((ushort)Species.Sinistea or (ushort)Species.Polteageist))
        {
            return isSwordShieldOrScarletViolet
                ? $"{baseUrl}{spritePrefix}{species}-antique.{fileExtension}"
                : null;
        }

        // The default red flower is unsuffixed in USUM and the Gen IX game sets,
        // and in ORAS only for shinies. HOME and other sets can use the -red suffix.
        var usesBaseRedFlower = form == 0
            && species is ((ushort)Species.Flabébé or (ushort)Species.Floette or (ushort)Species.Florges)
            && (set.Path switch
            {
                "generation-vii/ultra-sun-ultra-moon" or "generation-ix/scarlet-violet"
                    or "generation-ix/legends-za" => true,
                "generation-vi/omega-ruby-alpha-sapphire" => isShiny,
                _ => false
            });

        // Forms stored as named suffix files (e.g. 201-a.png, 201-b.png)
        if (!usesBaseRedFlower && PokeApiFormSuffixes.TryGetValue((species, form), out var s))
        {
            var femaleSuffixPath = canUseFemale && HasFemaleHomeSprite(species, gender)
                ? "female/"
                : string.Empty;
            return $"{baseUrl}{spritePrefix}{femaleSuffixPath}{species}-{s}.{fileExtension}";
        }

        // Forms stored as PokeAPI pokemon IDs (Megas, regionals, gender-as-form, and others)
        if (PokeApiFormIds.TryGetValue((species, form), out var pokeApiId))
        {
            var femaleIdPath = canUseFemale && gender == (byte)Gender.Female && FemaleFormIds.Contains(pokeApiId)
                ? "female/"
                : string.Empty;
            return $"{baseUrl}{spritePrefix}{femaleIdPath}{pokeApiId}.{fileExtension}";
        }

        // Maushold: PKHeX form 0 = Family-of-Three (PokeAPI 10257), form 1 = Family-of-Four (base 925)
        if (species == (ushort)Species.Maushold)
        {
            var mausholdId = form == 0
                ? "10257"
                : "925";
            return $"{baseUrl}{spritePrefix}{mausholdId}.{fileExtension}";
        }

        // Base form (form 0) not in any form dictionary: use species number directly
        if (form == 0)
        {
            var femaleBasePath = canUseFemale && HasFemaleHomeSprite(species, gender)
                ? "female/"
                : string.Empty;
            return $"{baseUrl}{spritePrefix}{femaleBasePath}{species}.{fileExtension}";
        }

        // Species where all forms share a single sprite: use base species URL
        if (!PokeApiFormIndifferentSpecies.Contains(species))
        {
            return null;
        }

        var femaleIndPath = canUseFemale && HasFemaleHomeSprite(species, gender)
            ? "female/"
            : string.Empty;
        return $"{baseUrl}{spritePrefix}{femaleIndPath}{species}.{fileExtension}";

        // form > 0 not in any mapping: no game sprite — fall back to home sprite or bundled
    }

    /// <summary>
    /// Gets the high-resolution PokeAPI home sprite URL for a Pokémon.
    /// Handles form variants, gender differences, shiny variants, and Alcremie decorations.
    /// Returns null for invalid species or forms with no PokeAPI home sprite.
    /// Use as a lazy-load upgrade over the bundled fallback sprite.
    /// </summary>
    public static string? GetPokeApiHomeSpriteUrl(ushort species, byte form = 0, uint? formArg = null,
        bool isShiny = false, byte gender = 0)
    {
        if (!species.IsValidSpecies())
        {
            return null;
        }

        var shinyPath = isShiny
            ? "shiny/"
            : string.Empty;

        // Totem forms: map to their base regional/standard form for CDN sprite lookup.
        if (FormInfo.HasTotemForm(species) && FormInfo.IsTotemForm(species, form))
        {
            form = FormInfo.GetTotemBaseForm(species, form);
        }

        // Alcremie: 9 cream forms (PKHeX form) × 7 sweets (PKHeX formArg)
        if (species == (ushort)Species.Alcremie)
        {
            var creamIdx = form < AlcremieCreamNames.Length
                ? form
                : 0;
            var sweetIdx = formArg is { } arg && arg < AlcremieSweetNames.Length
                ? (int)arg
                : 0;
            return
                $"{PokeApiHomeBaseUrl}{shinyPath}{species}-{AlcremieCreamNames[creamIdx]}-{AlcremieSweetNames[sweetIdx]}.png";
        }

        // Forms stored as named suffix files (e.g. 201-b.png, 666-icy-snow.png)
        if (PokeApiFormSuffixes.TryGetValue((species, form), out var s))
        {
            var femaleSuffixPath = HasFemaleHomeSprite(species, gender)
                ? "female/"
                : string.Empty;
            return $"{PokeApiHomeBaseUrl}{shinyPath}{femaleSuffixPath}{species}-{s}.png";
        }

        // Forms stored as PokeAPI pokemon IDs (Megas, regionals, gender-as-form, and others).
        // Also covers form 0 overrides where PKHeX form 0 ≠ PokeAPI's default (e.g. Maushold).
        if (PokeApiFormIds.TryGetValue((species, form), out var pokeApiId))
        {
            // A small number of IDs also have a female/ subdirectory sprite.
            var femaleIdPath = gender == (byte)Gender.Female && FemaleFormIds.Contains(pokeApiId)
                ? "female/"
                : string.Empty;
            return $"{PokeApiHomeBaseUrl}{shinyPath}{femaleIdPath}{pokeApiId}.png";
        }

        // Maushold: PKHeX form 0 = Family-of-Three (PokeAPI 10257), form 1 = Family-of-Four (base 925).
        // PKHeX indexes the less-common form first, opposite of PokeAPI's default.
        if (species == (ushort)Species.Maushold)
        {
            var mausholdId = form == 0
                ? "10257"
                : "925";
            return $"{PokeApiHomeBaseUrl}{shinyPath}{mausholdId}.png";
        }

        // Base form (form 0) not in any form dictionary: use species number directly.
        // For gender-as-form species (Meowstic, Indeedee, Basculegion, Oinkologne), form 1 (female)
        // is in PokeApiFormIds above; their form 0 (male) falls through to here.
        if (form == 0)
        {
            var femaleBasePath = HasFemaleHomeSprite(species, gender)
                ? "female/"
                : string.Empty;
            return $"{PokeApiHomeBaseUrl}{shinyPath}{femaleBasePath}{species}.png";
        }

        // Species where all forms legitimately share a single home sprite: use base species URL.
        if (!PokeApiFormIndifferentSpecies.Contains(species))
        {
            return null;
        }

        var femaleIndPath = HasFemaleHomeSprite(species, gender)
            ? "female/"
            : string.Empty;
        return $"{PokeApiHomeBaseUrl}{shinyPath}{femaleIndPath}{species}.png";

        // form > 0 not in any mapping: no PokeAPI home sprite exists (Sinistea-Antique,
        // Rockruff-Own-Tempo, Ogerpon Tera forms, GMax, etc.).
        // Return null so the caller falls back to the bundled low-res sprite.
    }
}
