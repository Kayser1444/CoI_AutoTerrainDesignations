# Codex Instructions for ATD

ATD is the workspace entry point, but it is not automatically the target
project. If a request names another maintained mod or shared project, route the
work to that repository before inspecting or editing files. The explicit user
request takes precedence over this repository's current directory.

In particular, route Lighthouse, Beacon, early buildings, research
progression, Hauler, Miner, Lumberjack, Cart Hauler, and other KPIE worker
requests to:

`C:\Users\jonas.adolphson\AppData\Roaming\Captain of Industry\Mods\KaysersPreIndustrialEra`

Route shared logging, translation tooling, common helpers, and other shared
features to:

`C:\Users\jonas.adolphson\AppData\Roaming\Captain of Industry\Mods\CoI_AutoHelpers`

“Lumberjack” refers to the KPIE worker unless the request explicitly concerns
forestry designations. After routing, read the target repository's `AGENTS.md`
and only the relevant shared instructions.

The shared workspace instructions live at:

- `../AGENTS.md`
- `../.github/instructions/coi-maintained-mods.instructions.md`

Read those first. Then read ATD's local Copilot instruction file for the
ATD-specific save-removability and notification constraints:

- `.github/instructions/AutoTerrainDesignations mod instructions.instructions.md`

## In-game inspection handoffs

When handing a Captain of Industry session to the user for inspection, leave
the game window visible and interactive on their desktop. Use `-Visible`
when launching an inspection session with `coi-game.ps1`. If the test
session is already running hidden, show its existing window and verify that
the user can access it before announcing the handoff.

## Agent skills

### ATD release preparation

Before running or reusing the release suite, follow the
[removability review for new additions](docs/test/gameplay-regression.md#removability-review-for-new-additions).
Review only additions since the last public release and update Debug save
scanner coverage for any new dependency signatures.

Follow `coi-release-flow` and require one passing
[full gameplay regression suite](docs/test/gameplay-regression.md) per
ATD release candidate before the preparation commit. Reuse the pass if
`pwsh -File ./tools/test-release.ps1 -Verify` succeeds. Otherwise run
`pwsh -File ./tools/test-release.ps1`.
Report the offline and live results separately. Investigate every FAIL or
REVIEW, record why any changed expectation is intentional, and rerun the
full suite after corrections. Hold packaging and publication until it passes.
After packaging and before handoff or upload, run
`pwsh -File ./tools/test-release.ps1 -Verify -ZipPath "<actual ZIP path>"`
to confirm the candidate and exact archive without another game session.

### Decompile and compatibility

Use `$decompile` for reference refreshes and compatibility comparison reports.
The maintained skill source is `tools/skills/decompile/SKILL.md`; tooling lives
under `tools/compatibility/`. Read that source directly if skill discovery has
not refreshed. The workflow cross-checks the official API Markdown diff,
decompiled private APIs, Debug builds and compiled references. Decompilation
does not by itself authorize verified-version metadata or changelog claims.

### Issue tracker

Issues and PRDs are tracked in this repository's GitHub Issues. See
`docs/agents/issue-tracker.md`.

### Triage labels

Use the five canonical triage labels. See `docs/agents/triage-labels.md`.

### Domain docs

This is a single-context repository. See `docs/agents/domain.md`.
