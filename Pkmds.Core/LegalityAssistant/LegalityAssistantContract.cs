using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pkmds.Core.LegalityAssistant;

// The wire contract contains no save, PKM, trainer, slot, or candidate data.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LegalityAssistantRequest(
    string Prompt,
    string Game,
    ushort Species,
    byte Form,
    bool IsShiny,
    string Status,
    string[] Findings)
{
    public const int MaxPromptLength = 600;
    public const int MaxFindings = 16;

    public bool IsValid() =>
        !string.IsNullOrWhiteSpace(Prompt) && Prompt.Length <= MaxPromptLength &&
        Game is "Scarlet" or "Violet" && Species > 0 &&
        Status is "valid" or "warnings" or "invalid" &&
        Findings is { Length: <= MaxFindings } &&
        Findings.All(code => code is { Length: > 0 and <= 100 } &&
                             code.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'));
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LegalityAssistantPlan(string Action, string Explanation)
{
    public const string Explain = "explain";
    public const string Preview = "preview_fix";
    public const string Clarify = "clarify";

    public bool IsValid() =>
        Action is Explain or Preview or Clarify &&
        !string.IsNullOrWhiteSpace(Explanation) && Explanation.Length <= 1_200;
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(LegalityAssistantRequest))]
[JsonSerializable(typeof(LegalityAssistantPlan))]
public sealed partial class LegalityAssistantJsonContext : JsonSerializerContext;
