# PKMDS workflow help

The toolbar **Help** dialog is a local guide finder, available even before loading
a save. It ships with the Razor class library. It sends no questions or app state
to a model. Exact titles and aliases take priority. Other searches match
keywords against individual titles and aliases, with accents ignored, a few
common word variants normalized, and a single typo allowed in longer words.
Common topic aliases such as `legal` open the relevant guide directly. Without
a complete literal match, the final keyword can match a prefix of four or more
characters if the preceding keywords match the same title or alias. A prefix
only offers a suggestion. Ambiguous searches show up to four ranked guides. If there is no match, the rest of the catalog stays hidden until
the user selects **Browse all guides**.

The two planned Scarlet/Violet preview guides are maintained in the catalog for
[#1455](https://github.com/codemonkey85/PKMDS-Blazor/issues/1455), but are excluded
from the production guide list and results. Recognizable requests for planned
workflows can suppress misleading suggestions. This slice does not enable the
Legality assistant, its operation pipeline, or an Azure provider. A future
Responses adapter can choose an ID from the shortlist through
`HelpMatch.ResolveCandidate`. Render the local entry, never model-authored steps
or an action supplied by a model.

## Maintaining the catalog

Update `Pkmds.Rcl/Help/help-catalog.json` and affected tests in the same PR as a
documented UI workflow change.

- Keep IDs stable. Add title and question aliases people actually use. Verify the
  path and exact control labels against the rendered app and source.
- Record prerequisites even when the dialog cannot know whether they are met.
  Help can explain a workflow without a loaded save or selected Pokémon.
- Keep source paths relative to `Pkmds.Rcl`. Cite code-behind when a button's
  behavior cannot be inferred from its label.
- Link only to actions that open existing screens. The toolbar rechecks live
  prerequisites after the user clicks. Clicking cannot select a backup, parse a
  set, edit a Pokémon, write to Bank, save, or export anything.
- Bank and Legality guides describe their tab paths. Bank is a standalone
  save-page tab, not an empty-state or embedded-host action. Legality is an
  editor tab under **Party / Box**, not the save-wide **Legality Report**.
  Tab indices vary by game and editor state. Future shortcuts should select
  registered tab panels instead of hardcoding indices.
- Add tests for each new allowlisted destination and its guard. Catalog and bUnit
  tests run in the existing **Build and Test** workflow.
