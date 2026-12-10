using System.Net.Http.Json;
using Pkmds.Core.LegalityAssistant;

namespace Pkmds.Rcl.Services;

public interface ILegalityAssistantService
{
    bool UsesCloud { get; }

    Task<LegalityAssistantPlan?> PlanAsync(LegalityAssistantRequest request, CancellationToken cancellationToken);
}

/// <summary>Local UI harness, not a general natural-language interpreter.</summary>
public sealed class DemoLegalityAssistantService : ILegalityAssistantService
{
    public bool UsesCloud => false;

    public Task<LegalityAssistantPlan?> PlanAsync(LegalityAssistantRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var prompt = request.Prompt.Trim();
        var plan = prompt.StartsWith("Preview", StringComparison.OrdinalIgnoreCase)
            ? new LegalityAssistantPlan(LegalityAssistantPlan.Preview, "PKMDS will look for a verified fix on a copy.")
            : prompt.StartsWith("Explain", StringComparison.OrdinalIgnoreCase)
                ? new LegalityAssistantPlan(LegalityAssistantPlan.Explain, request.Status switch
                {
                    "invalid" => "PKHeX found legality issues. See the findings above, or ask for a fix preview.",
                    "warnings" => "PKHeX found unusual details. These are warnings, not legality failures.",
                    _ => "PKHeX reports no legality issues for this draft."
                })
                : new LegalityAssistantPlan(LegalityAssistantPlan.Clarify, "In demo mode, start with “Explain” or “Preview.”");

        return Task.FromResult<LegalityAssistantPlan?>(plan);
    }
}

public sealed class AzureLegalityAssistantService(HttpClient httpClient, Uri functionEndpoint) : ILegalityAssistantService
{
    public bool UsesCloud => true;

    public async Task<LegalityAssistantPlan?> PlanAsync(
        LegalityAssistantRequest request,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            using var response = await httpClient.PostAsJsonAsync(functionEndpoint, request,
                LegalityAssistantJsonContext.Default.LegalityAssistantRequest, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var plan = await response.Content.ReadFromJsonAsync(
                LegalityAssistantJsonContext.Default.LegalityAssistantPlan, timeout.Token);
            return plan is not null && plan.IsValid() ? plan : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException ||
                                   ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }
}
