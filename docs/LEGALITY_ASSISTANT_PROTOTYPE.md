# Legality assistant prototype

The first slice of [#1455](https://github.com/codemonkey85/PKMDS-Blazor/issues/1455) helps with a single selected Pokémon in a Scarlet or Violet save. It is off by default and only available on loopback. Creation, targeted edits, and production access are out of scope.

## Try without Azure

1. Add the following to the gitignored `Pkmds.Web/wwwroot/appsettings.Development.json`. Merge it into existing settings if the file already exists.

   ```json
   { "LegalityAssistant": { "Mode": "Demo" } }
   ```

2. Run `./watch.ps1` from the repository root. Load a Scarlet/Violet save, select a Pokémon and open its Legality tab.
3. Open the assistant and try `Explain the findings` or `Preview a fix`. The demo routes those two prefixes without contacting a model. The usual PKHeX checks and legalization engine still run locally.
4. Review a candidate’s actual field changes. Applying it only changes the editor draft. Use the usual Save button to write it into the loaded save.

## Try with Azure OpenAI

Use an existing Azure OpenAI deployment that supports Responses API structured outputs. The browser still runs all PKHeX operations. Only the prompt, game, species ID, form, shiny status and bounded check codes go through the Function. The request uses `store: false` for Responses history. That does not disable all service-side monitoring. Use synthetic or non-sensitive data for this pilot. [Azure OpenAI Responses API](https://learn.microsoft.com/en-us/azure/foundry/openai/how-to/responses) · [Microsoft data privacy documentation](https://learn.microsoft.com/en-us/azure/foundry/responsible-ai/openai/data-privacy)

- Set the browser’s development settings to `"Mode": "Azure"` and `"FunctionUrl": "http://localhost:7071/api/LegalityAssistant/plan"` under `LegalityAssistant`. Do not put a key in the browser settings.
- In the Functions host's gitignored local settings `Values` or local process environment, set `LegalityAssistant__Enabled=true`, `LegalityAssistant__AzureEndpoint=https://<resource>.openai.azure.com`, `LegalityAssistant__AzureDeployment=<deployment name>`, and `LegalityAssistant__AzureApiKey=<key>`.
- Start the Functions host locally with Azure Functions Core Tools. Allow the exact dev app origin, for example `http://localhost:5283`, in the local host's CORS settings if needed. Core Tools does not enforce Function keys by default during local execution. The deployed endpoint is disabled unless enabled explicitly and requires a Function key. Do not enable it for public traffic as part of this prototype.

The model returns one allowlisted action, plus a short explanation. It never sees the candidate, runs PKHeX, or decides whether a candidate is legal. The editor's **Keep shiny status** and **Keep met location and origin game** controls are on by default and enforced against the actual candidate. Free text does not enforce other preservation constraints.

## Evaluate the slice

Compare with the regular Legalize button on a draft that can be repaired, a candidate that changes a protected field, and a timeout or failed repair. Check that switching slots or changing the draft makes an old preview unusable, and that an unavailable Function leaves the draft intact. Record whether the explanation and proposed changes make the next action clearer, along with time to preview.
