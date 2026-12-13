using System.Text;
using Pkmds.Rcl.Help;

namespace Pkmds.Tests;

public sealed class HelpCatalogTests
{
    [Fact]
    public void BundledCatalogSeparatesExistingAndPlannedGuides()
    {
        var catalog = HelpCatalog.Default;
        catalog.Entries.Should().HaveCount(15);
        catalog.Entries.Select(entry => entry.Id).Should().OnlyHaveUniqueItems();
        catalog.ExistingEntries.Should().HaveCount(13).And.OnlyContain(entry => entry.Availability == HelpAvailability.Existing);
        catalog.Entries.Where(entry => entry.Availability == HelpAvailability.Planned).Select(entry => entry.Id)
            .Should().BeEquivalentTo(new[] { "legality.preview-fix", "legality.save-fix" });

        foreach (var path in catalog.Entries.SelectMany(entry => entry.Sources).Distinct(StringComparer.Ordinal))
        {
            RepoFileTestHelper.ReadAllText("Pkmds.Rcl", path).Should().NotBeNullOrWhiteSpace();
        }
    }

    [Theory]
    [InlineData("Where are my save backups?", "backup.find")]
    [InlineData("HOW do I legalize this Pokemon?!", "legality.inspect")]
    [InlineData("  Load a save file  ", "save.load")]
    public void MatchesLocalTitlesAndAliases(string question, string id) =>
        HelpCatalog.Default.Find(question).BestMatch?.Id.Should().Be(id);

    [Theory]
    [InlineData("how do i legalize a pokemon", "legality.inspect")]
    [InlineData("legalize", "legality.inspect")]
    [InlineData("leglaize", "legality.inspect")]
    [InlineData("legal", "legality.inspect")]
    [InlineData("illegal", "legality.inspect")]
    [InlineData("legality", "legality.inspect")]
    [InlineData("legality check", "legality.inspect")]
    [InlineData("legalizze", "legality.inspect")]
    [InlineData("legalyze", "legality.inspect")]
    [InlineData("legalization", "legality.inspect")]
    [InlineData("legalizing", "legality.inspect")]
    [InlineData("fix illegal pokemon", "legality.inspect")]
    [InlineData("please fix my illegal pokémon", "legality.inspect")]
    [InlineData("where are my backups", "backup.find")]
    [InlineData("restore backup", "backup.restore")]
    [InlineData("showdwon", "showdown.import")]
    public void HighConfidenceMatchesOpenTheGuideWithoutSuggestions(string question, string id)
    {
        var match = HelpCatalog.Default.Find(question);
        match.BestMatch?.Id.Should().Be(id);
        match.Candidates.Should().BeEmpty();
    }

    [Theory]
    [InlineData("legali", "legality.inspect")]
    [InlineData("legaliz", "legality.inspect")]
    [InlineData("check legali", "legality.inspect")]
    [InlineData("showd", "showdown.import")]
    [InlineData("restore back", "backup.restore")]
    public void ARecognizableFinalPrefixSuggestsAGuideWithoutOpeningIt(string question, string id)
    {
        var match = HelpCatalog.Default.Find(question);
        match.BestMatch.Should().BeNull();
        match.Candidates.Select(entry => entry.Id).Should().Equal(id);
    }

    [Fact]
    public void ASharedSingleWordOffersRankedSuggestions()
    {
        var match = HelpCatalog.Default.Find("backup");
        match.BestMatch.Should().BeNull();
        match.Candidates.Select(entry => entry.Id).Should()
            .Equal("backup.find", "backup.create", "backup.restore", "backup.export");
    }

    [Theory]
    [InlineData("How do I preview a legality fix?")]
    [InlineData("what is the weather")]
    [InlineData("How do I evolve Pikachu?")]
    [InlineData("safe")]
    [InlineData("leg")]
    [InlineData("weather showd")]
    [InlineData("preview legali")]
    [InlineData("shinines")]
    [InlineData("preview a legalty fix")]
    [InlineData("preview fix before legalizing")]
    [InlineData("Preview a fix for this Pokémon")]
    public void DoesNotClaimCoverageForPlannedOrUnrelatedQuestions(string question)
    {
        var match = HelpCatalog.Default.Find(question);
        match.BestMatch.Should().BeNull();
        match.Candidates.Should().BeEmpty();
    }

    [Fact]
    public void AmbiguityCanOnlyBeResolvedToAnOfferedExistingGuide()
    {
        var match = HelpCatalog.Default.Find("backup save and export");
        match.BestMatch.Should().BeNull();
        match.Candidates.Count.Should().BeInRange(2, 4);
        var candidate = match.Candidates[0];
        match.ResolveCandidate(candidate.Id).Should().BeSameAs(candidate);
        match.ResolveCandidate("legality.preview-fix").Should().BeNull();
        match.ResolveCandidate("showdown.import").Should().BeNull();
        match.ResolveCandidate("deleteSave").Should().BeNull();
    }

    [Theory]
    [InlineData("\"openBackupManager\"", "\"restoreBackup\"")]
    [InlineData("\"openBackupManager\"", "1")]
    [InlineData("\"standaloneHost\"", "\"unknownRequirement\"")]
    [InlineData("\"existing\"", "0")]
    public void RejectsUnrecognizedOrNumericEnumValues(string original, string replacement)
    {
        using var data = ModifiedCatalog(original, replacement);
        var read = () => HelpCatalog.Read(data);
        read.Should().Throw<JsonException>();
    }

    [Theory]
    [InlineData("\"schemaVersion\": 1", "\"schemaVersion\": 2")]
    [InlineData("\"backup.restore\"", "\"backup.find\"")]
    [InlineData("How do I recover my old save?", "Where are my save backups?")]
    public void RejectsUnsupportedSchemaDuplicateIdsAndConflictingAliases(string original, string replacement)
    {
        using var data = ModifiedCatalog(original, replacement);
        var read = () => HelpCatalog.Read(data);
        read.Should().Throw<InvalidDataException>();
    }

    private static MemoryStream ModifiedCatalog(string original, string replacement) =>
        new(Encoding.UTF8.GetBytes(RepoFileTestHelper.ReadAllText("Pkmds.Rcl", "Help", "help-catalog.json")
            .Replace(original, replacement, StringComparison.Ordinal)));
}
