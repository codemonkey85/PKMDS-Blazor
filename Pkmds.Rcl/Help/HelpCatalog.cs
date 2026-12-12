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
    private const int CandidateLimit = 4;
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "are", "can", "do", "does", "for", "how", "i", "is", "my", "of", "the", "this", "to", "what", "where"
    };

    private static readonly Lazy<HelpCatalog> Bundled = new(() =>
    {
        using var stream = typeof(HelpCatalog).Assembly.GetManifestResourceStream("Pkmds.Rcl.Help.help-catalog.json")
                           ?? throw new InvalidDataException("The bundled help catalog is missing.");
        return Read(stream);
    });

    private readonly IReadOnlyList<HelpEntry> existingEntries;
    private readonly Dictionary<string, HelpEntry> exactMatches = new(StringComparer.Ordinal);
    private readonly HashSet<string> plannedPhrases = new(StringComparer.Ordinal);

    private HelpCatalog(IReadOnlyList<HelpEntry> entries)
    {
        Entries = entries;
        existingEntries = entries.Where(entry => entry.Availability is HelpAvailability.Existing).ToArray();

        // Validate planned aliases too, so enabling a guide cannot silently shadow an existing one.
        var allAliases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            foreach (var phrase in entry.Aliases.Prepend(entry.Title))
            {
                var key = Normalize(phrase);
                if (key.Length == 0 || (allAliases.TryGetValue(key, out var id) && id != entry.Id))
                {
                    throw new InvalidDataException($"Invalid or conflicting help phrase in '{entry.Id}'.");
                }

                allAliases[key] = entry.Id;
                if (entry.Availability is HelpAvailability.Existing)
                {
                    exactMatches[key] = entry;
                }
                else
                {
                    plannedPhrases.Add(key);
                }
            }
        }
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

    internal HelpMatch Find(string question)
    {
        var key = Normalize(question);
        if (exactMatches.TryGetValue(key, out var exact))
        {
            return new HelpMatch(exact, []);
        }

        var words = GetKeywords(key);
        // A single shared word is too weak to claim coverage for an unfamiliar question.
        if (words.Count < 2 || plannedPhrases.Contains(key))
        {
            return new HelpMatch(null, []);
        }

        var candidates = existingEntries
            .Select(entry => (Entry: entry, Score: entry.Aliases.Prepend(entry.Title)
                .Max(phrase => GetKeywords(Normalize(phrase)).Count(words.Contains))))
            .Where(candidate => candidate.Score >= 2)
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.Entry.Id, StringComparer.Ordinal)
            .Take(CandidateLimit)
            .Select(candidate => candidate.Entry)
            .ToArray();

        return new HelpMatch(null, candidates);
    }

    private static HashSet<string> GetKeywords(string normalized) =>
        normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !StopWords.Contains(word))
            .ToHashSet(StringComparer.Ordinal);

    private static string Normalize(string value)
    {
        var folded = string.Concat(value.Normalize(NormalizationForm.FormD)
            .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) is not UnicodeCategory.NonSpacingMark));
        return Regex.Replace(folded.ToLowerInvariant(), @"[^\p{L}\p{Nd}]+", " ").Trim();
    }
}

internal sealed record HelpMatch(HelpEntry? Exact, IReadOnlyList<HelpEntry> Candidates)
{
    // A future provider may choose only among these candidates. Never render provider-authored instructions.
    internal HelpEntry? ResolveCandidate(string? id) =>
        Candidates.FirstOrDefault(candidate => string.Equals(candidate.Id, id, StringComparison.Ordinal));
}
