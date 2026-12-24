# ATD wiki data

Use the [game's export guide](https://coigame.com/Modding/Wiki) and the
workspace wiki checklist. Keep the ZIP produced by the game intact.

## Prepare a copy for export

Run `python -B tools/Wiki/stage.py` from the ATD repository with Python 3.10+
and the 0.8.9 game assemblies. The script reads the published tag, the
matching mod ZIP at the repository root and the pinned AutoHelpers commit.
For a new release, update the version and helper revision in `stage.py`
and check the new defaults, translations, settings and feature links.

The script builds a separate Debug mod under
`artifacts/wiki/0.15.5/AutoTerrainDesignations`. Only this copy compiles
the wiki provider and adds wiki translations. During export the game
registers prototypes again for each language. The staged build registers
notification prototypes for each new database and installs Harmony patches
once per process. Ordinary builds continue to support 0.8.8.

## Export and verify

1. Preserve any previous ZIP and log with the same version. Use the staged
   mod in an isolated game setup. Start a fresh US English game on the
   unchanged Captain preset with sandbox disabled and only ATD enabled.
2. Run `export_wiki AutoTerrainDesignations`. Wait for the ZIP and log under
   `%APPDATA%/Captain of Industry/Misc/WikiExport`. Exit the session and
   restore the normal mod setup.
3. Copy the pair to an empty review directory. Run
   `python -B tools/Wiki/verify.py "<path to wiki ZIP>" --preview`.
   The optional preview uses the sibling AFD repository's WikiPreview
   template and the game's translations. The resulting HTML is standalone.
4. Review the export log. Check for 22 features, 66 settings and two
   native shortcuts. The game skips ATD's notification prototypes.
   The verifier checks the IDs, building and setting links, keyboard
   shortcuts, and text in all ten supported languages. The game falls
   back to the base field for identical values such as whole numbers.

The catalog follows the settings tabs. Each of the four ore thresholds
has one row per quality level. The safety and bottom flattening sliders
each represent two underlying preferences. Only factory values belong in
the bundle. The mod checks those values against its factory registry
while exporting. Cloud sync and free excavation have separate defaults
outside that registry.

Uploading the ZIP, applying the import and publishing the wiki are
separate Hub actions.
