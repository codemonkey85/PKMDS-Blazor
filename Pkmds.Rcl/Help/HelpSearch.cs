using System.Text.RegularExpressions;

namespace Pkmds.Rcl.Help;

/// <summary>Ranks authored guide phrases locally. A match is never an application command.</summary>
internal sealed class HelpSearch
{
    private const int CandidateLimit = 4;
    private const int MinTypoLength = 5;
    private const int MinPrefixLength = 4;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "are", "can", "could", "do", "does", "for", "from", "help", "how", "i",
        "in", "is", "me", "my", "of", "please", "s", "the", "this", "to", "what", "where", "with",
        "would", "you"
    };

    private readonly Dictionary<string, HelpEntry> exactMatches = new(StringComparer.Ordinal);
    private readonly SearchEntry[] entries;

    internal HelpSearch(IReadOnlyList<HelpEntry> entries)
    {
        this.entries = entries.Select(IndexEntry).ToArray();
    }

    private SearchEntry IndexEntry(HelpEntry entry)
    {
        var phrases = entry.Aliases.Prepend(entry.Title).Select(Normalize).ToArray();
        foreach (var phrase in phrases)
        {
            // Validate planned aliases too, so enabling a guide cannot silently shadow an existing one.
            if (phrase.Length == 0 || (exactMatches.TryGetValue(phrase, out var other) && other.Id != entry.Id))
            {
                throw new InvalidDataException($"Invalid or conflicting help phrase in '{entry.Id}'.");
            }

            exactMatches[phrase] = entry;
        }

        return new SearchEntry(entry, phrases.Select(GetKeywords).ToArray());
    }

    internal HelpMatch Find(string question)
    {
        var normalized = Normalize(question);
        if (exactMatches.TryGetValue(normalized, out var exact))
        {
            return exact.Availability is HelpAvailability.Existing ? new HelpMatch(exact, []) : HelpMatch.NoMatch;
        }

        var words = GetKeywords(normalized);
        if (words.Length == 0)
        {
            return HelpMatch.NoMatch;
        }

        var ranked = entries
            .Where(entry => entry.Guide.Availability is HelpAvailability.Existing)
            .Select(entry => (entry.Guide, Score: GetBestScore(entry, words)))
            // For multiword queries require at least two matching keywords and two-thirds coverage.
            .Where(result => result.Score.Matched >= Math.Min(2, words.Length)
                          && result.Score.Matched * 3 >= words.Length * 2)
            .OrderByDescending(result => result.Score)
            .Take(CandidateLimit)
            .ToArray();

        // A fully matched planned phrase can suppress misleading existing results, but can
        // never be returned. Do not suppress broad one-word searches such as "save".
        if (words.Length > 1 && entries.Any(entry => entry.Guide.Availability is HelpAvailability.Planned
            && GetBestScore(entry, words) is var planned && planned.Matched == words.Length
            && (ranked.Length == 0 || planned.CompareTo(ranked[0].Score) >= 0)))
        {
            return HelpMatch.NoMatch;
        }

        // A recognizable unfinished word is a suggestion, even when it is also
        // one edit away from a complete word. Complete literal matches still win.
        if (ranked.Length == 0 || ranked[0].Score.Exact < words.Length)
        {
            var suggestions = SuggestByPrefix(words);
            if (suggestions.Length > 0)
            {
                return new HelpMatch(null, suggestions);
            }
        }

        if (ranked.Length == 0)
        {
            return HelpMatch.NoMatch;
        }

        var best = ranked[0];
        // One typo's worth of difference is not enough to pick between two complete matches.
        if (best.Score.Matched == words.Length && (ranked.Length == 1
            || ranked[1].Score.Matched < words.Length || best.Score.Exact - ranked[1].Score.Exact >= 2))
        {
            return new HelpMatch(best.Guide, []);
        }

        return new HelpMatch(null, ranked.Select(result => result.Guide).ToArray());
    }

    private HelpEntry[] SuggestByPrefix(string[] words)
    {
        var prefix = words[^1];
        if (prefix.Length < MinPrefixLength)
        {
            return [];
        }

        // All preceding keywords must appear literally in the same title or alias.
        // This prevents a fragment from swallowing the rest of an unrelated query.
        var context = words[..^1];
        return entries
            .Where(entry => entry.Guide.Availability is HelpAvailability.Existing)
            .Select(entry => (entry.Guide, CompletionLength: entry.Phrases
                .Where(phrase => context.All(word => phrase.Contains(word, StringComparer.Ordinal)))
                .SelectMany(phrase => phrase)
                .Where(term => term.Length > prefix.Length && term.StartsWith(prefix, StringComparison.Ordinal))
                .Select(term => term.Length - prefix.Length)
                .DefaultIfEmpty(int.MaxValue)
                .Min()))
            .Where(result => result.CompletionLength != int.MaxValue)
            .OrderBy(result => result.CompletionLength)
            .Take(CandidateLimit)
            .Select(result => result.Guide)
            .ToArray();
    }

    private static MatchScore GetBestScore(SearchEntry entry, string[] words) =>
        entry.Phrases.Select(phrase => ScorePhrase(phrase, words)).Max();

    private static MatchScore ScorePhrase(string[] phrase, string[] words)
    {
        // Score against a single title or alias. Don't combine unrelated terms from several aliases.
        var remaining = phrase.ToHashSet(StringComparer.Ordinal);
        var exact = 0;
        foreach (var word in words)
        {
            if (remaining.Remove(word))
            {
                exact++;
            }
        }

        var matched = exact;
        foreach (var word in words)
        {
            if (!phrase.Contains(word, StringComparer.Ordinal)
                && phrase.FirstOrDefault(term => remaining.Contains(term) && IsOneEditAway(word, term)) is { } near)
            {
                remaining.Remove(near);
                matched++;
            }
        }

        return new MatchScore(matched, exact);
    }

    // A single substitution, insertion, deletion or adjacent transposition. Leave short
    // tokens literal so "safe", "bag" and similar unrelated words do not produce matches.
    private static bool IsOneEditAway(string word, string term)
    {
        if (Math.Min(word.Length, term.Length) < MinTypoLength || Math.Abs(word.Length - term.Length) > 1)
        {
            return false;
        }

        if (word.Length > term.Length)
        {
            (word, term) = (term, word);
        }

        var firstDifference = 0;
        while (firstDifference < word.Length && word[firstDifference] == term[firstDifference])
        {
            firstDifference++;
        }

        if (word.Length < term.Length)
        {
            return word.AsSpan(firstDifference).SequenceEqual(term.AsSpan(firstDifference + 1));
        }

        if (firstDifference == word.Length)
        {
            return false;
        }

        return word.AsSpan(firstDifference + 1).SequenceEqual(term.AsSpan(firstDifference + 1))
            || (firstDifference + 1 < word.Length && word[firstDifference] == term[firstDifference + 1]
                && word[firstDifference + 1] == term[firstDifference]
                && word.AsSpan(firstDifference + 2).SequenceEqual(term.AsSpan(firstDifference + 2)));
    }

    private static string[] GetKeywords(string normalized) =>
        normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !StopWords.Contains(word))
            .Select(word => word switch
            {
                "backups" => "backup",
                "saves" => "save",
                "legalization" or "legalizing" or "legalized" or "legalise" or "legalisation" or "legalising" => "legalize",
                _ => word
            })
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static string Normalize(string value)
    {
        var folded = string.Concat(value.Normalize(NormalizationForm.FormD)
            .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) is not UnicodeCategory.NonSpacingMark));
        return Regex.Replace(folded.ToLowerInvariant(), @"[^\p{L}\p{Nd}]+", " ").Trim();
    }

    private sealed record SearchEntry(HelpEntry Guide, string[][] Phrases);

    private readonly record struct MatchScore(int Matched, int Exact) : IComparable<MatchScore>
    {
        public int CompareTo(MatchScore other) =>
            Matched != other.Matched ? Matched.CompareTo(other.Matched) : Exact.CompareTo(other.Exact);
    }
}

internal sealed record HelpMatch(HelpEntry? BestMatch, IReadOnlyList<HelpEntry> Candidates)
{
    internal static HelpMatch NoMatch { get; } = new(null, []);

    // A future provider may choose only among these candidates. Never render provider-authored instructions.
    internal HelpEntry? ResolveCandidate(string? id) =>
        Candidates.FirstOrDefault(candidate => string.Equals(candidate.Id, id, StringComparison.Ordinal));
}
