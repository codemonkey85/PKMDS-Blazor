using Pkmds.Core.LegalityAssistant;

namespace Pkmds.Functions.Functions;

public sealed class PlanLegalityAssistant(LegalityAssistantModel model, IConfiguration config)
{
    [Function(nameof(PlanLegalityAssistant))]
    public async Task<IActionResult> RunAsync(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "LegalityAssistant/plan")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (config["LegalityAssistant:Enabled"] is not "true")
        {
            return new NotFoundResult();
        }

        if (!request.HasJsonContentType())
        {
            return new StatusCodeResult(StatusCodes.Status415UnsupportedMediaType);
        }

        const int maxBytes = 8_192;
        var buffer = new byte[maxBytes + 1];
        var count = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, false, cancellationToken);
        if (count > maxBytes)
        {
            return new StatusCodeResult(StatusCodes.Status413PayloadTooLarge);
        }

        LegalityAssistantRequest? input;
        try
        {
            input = JsonSerializer.Deserialize(buffer.AsSpan(0, count),
                LegalityAssistantJsonContext.Default.LegalityAssistantRequest);
        }
        catch (JsonException)
        {
            return new BadRequestResult();
        }

        if (input is null || !input.IsValid())
        {
            return new BadRequestResult();
        }

        try
        {
            var plan = await model.PlanAsync(input, cancellationToken);
            return plan is null
                ? new StatusCodeResult(StatusCodes.Status502BadGateway)
                : new ContentResult
                {
                    ContentType = "application/json",
                    Content = JsonSerializer.Serialize(plan, LegalityAssistantJsonContext.Default.LegalityAssistantPlan)
                };
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException ||
                                   ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new StatusCodeResult(StatusCodes.Status502BadGateway);
        }
    }
}
