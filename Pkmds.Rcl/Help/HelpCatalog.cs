using System.Text.RegularExpressions;

namespace Pkmds.Rcl.Help;

internal sealed record HelpCatalogDocument(int SchemaVersion, IReadOnlyList<HelpEntry> Entries);

internal sealed record HelpEntry(
    string Id,
    string Title,
    IReadOnlyList<string> Aliases,
    HelpAvailability Availability,
    IReadOnlyList<HelpPrerequisite> Prerequisites,
    IReadOnlyList<string> Steps,
    HelpNavigationAction? NavigationAction,
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> Notes);

internal enum HelpAvailability
{
    Existing,
    Planned
}

internal enum HelpPrerequisite
{
    StandaloneHost,
    SaveLoaded,
    PokemonSelected,
    BackupExists,
    BankEntryExists,
    CompatibleDestination,
    EmptyDestinationSlot,
    EditorAvailable,
    ScarletVioletSave,
    AssistantOptIn,
    CurrentVerifiedPreview
}

public enum HelpNavigationAction
{
    OpenLoadSaveDialog,
    OpenBackupManager,
    OpenShowdownImport
}

[JsonSerializable(typeof(HelpCatalogDocument))]
internal sealed partial class HelpCatalogJsonContext : JsonSerializerContext;

internal sealed class HelpCatalog
{
    private static readonly Lazy<HelpCatalog> Bundled = new(() =>
    {
        using var stream = typeof(HelpCatalog).Assembly.GetManifestResourceStream("Pkmds.Rcl.Help.help-catalog.json")
                           ?? throw new InvalidDataException("The bundled help catalog is missing.");
        return Read(stream);
    });

    private readonly IReadOnlyList<HelpEntry> existingEntries;
    private readonly HelpSearch search;

    private HelpCatalog(IReadOnlyList<HelpEntry> entries)
    {
        Entries = entries;
        existingEntries = entries.Where(entry => entry.Availability is HelpAvailability.Existing).ToArray();
        search = new HelpSearch(entries);
    }

    internal static HelpCatalog Default => Bundled.Value;
    internal IReadOnlyList<HelpEntry> Entries { get; }
    internal IReadOnlyList<HelpEntry> ExistingEntries => existingEntries;

    internal static HelpCatalog Read(Stream stream)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            Converters =
            {
                new JsonStringEnumConverter<HelpAvailability>(JsonNamingPolicy.CamelCase, allowIntegerValues: false),
                new JsonStringEnumConverter<HelpPrerequisite>(JsonNamingPolicy.CamelCase, allowIntegerValues: false),
                new JsonStringEnumConverter<HelpNavigationAction>(JsonNamingPolicy.CamelCase, allowIntegerValues: false)
            }
        };
        var document = JsonSerializer.Deserialize(stream, new HelpCatalogJsonContext(options).HelpCatalogDocument);
        if (document is not { SchemaVersion: 1, Entries.Count: > 0 })
        {
            throw new InvalidDataException("Unsupported or empty help catalog.");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in document.Entries)
        {
            if (entry is null || !Regex.IsMatch(entry.Id, "^[a-z]+(?:[.-][a-z]+)+\\z")
                || !ids.Add(entry.Id) || string.IsNullOrWhiteSpace(entry.Title)
                || !HasText(entry.Aliases) || !HasText(entry.Steps) || !HasText(entry.Sources)
                || entry.Notes.Any(string.IsNullOrWhiteSpace)
                || entry.Prerequisites.Distinct().Count() != entry.Prerequisites.Count
                || entry is { Availability: HelpAvailability.Planned, NavigationAction: not null })
            {
                throw new InvalidDataException($"Invalid help entry '{entry?.Id}'.");
            }
        }

        return new HelpCatalog(document.Entries);
    }

    private static bool HasText(IReadOnlyList<string> values) =>
        values.Count > 0 && values.All(value => !string.IsNullOrWhiteSpace(value));

    internal HelpMatch Find(string question) => search.Find(question);
}
