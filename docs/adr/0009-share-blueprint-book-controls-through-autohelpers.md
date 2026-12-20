---
status: accepted
---

# Share blueprint book controls through AutoHelpers

BDT owns enhancements to the game's Library that make sense without
terrain designations. ATD owns the Terrain tab and interactions that
require terrain designation patterns. A building blueprint must remain
usable without BDT. A terrain blueprint requires ATD to understand its
contents. The two kinds of blueprint keep separate libraries and sharing
formats even when both mods are installed.

Both mods can compile an opt-in blueprint UI module from AutoHelpers.
Each mod attaches the controls to its own views and interprets player
actions. The shared source has no automatic registration, library files
or knowledge of either mod's records. AFD does not include it. This keeps
both mods independently usable and gives each enhancement one owner
when the mods are installed together.

AutoHelpers owns the complete destination folder picker. It browses
the folder tree supplied by the caller and returns a chosen destination
on confirmation. BDT and ATD each validate and commit moves in their
own library. This lets both tabs share navigation while preserving the
game's folders-first order and Terrain's mixed ordering.

AutoHelpers owns the complete Move, Earlier and Later button row. The
caller supplies the selected item's position and the size of its ordering
group. The row disables impossible directions and requests a destination
position. Each mod translates that request into its own reorder operation.

AutoHelpers also renders the complete Dimensions section, including
the heading, icons, value formatting, spacing and tooltips. Each mod
supplies its own measurements and localized text, and chooses where the
section appears. This keeps scaling fixes in one place while allowing
building geometry and terrain target heights to have different meanings.

The horizontal icon-and-value control is shared by Dimensions and ATD's
designation counts. BDT keeps its existing vertical operational cost
controls. Only the horizontal layout has a shared use today.

ATD owns import routing in both directions. Its integration with the
Library dialog lets players switch tabs when they paste a terrain share
string, even when BDT is absent. Ordinary building imports stay with the
game. BDT and AutoHelpers never need to interpret terrain data.

See the [ownership decisions](../dev/planned/terrain-designation-clipboard-blueprints.md#blueprint-book-ownership)
and [migration checklist](../dev/planned/blueprint-book-migration.md).
